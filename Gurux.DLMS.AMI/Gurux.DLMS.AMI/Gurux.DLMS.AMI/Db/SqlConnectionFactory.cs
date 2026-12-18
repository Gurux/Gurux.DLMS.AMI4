// --------------------------------------------------------------------------
// Gurux Ltd
//
// Copyright (c) Gurux Ltd.
//
// This file is part of Gurux Device Framework.
//
// Commit: $Format:%H$
// Date:   $Format:%cI$
//
// This software is available under either of the following licenses:
//
// 1. GNU General Public License, version 2 only (GPL-2.0-only).
//    See the LICENSE file included with this distribution.
//
// 2. A commercial license granted by Gurux Ltd under a separate written
//    agreement. Use under this option requires a valid commercial license
//    and is governed by the terms of that agreement.
//
// If you have not obtained a commercial license from Gurux Ltd,
// use of this software is governed by GPL-2.0-only.
//
// Commercial licensing: https://www.gurux.fi/
//
// SPDX-License-Identifier: GPL-2.0-only OR LicenseRef-Gurux-Commercial
// --------------------------------------------------------------------------

using Gurux.DLMS.AMI.Server.Internal;
using Gurux.Service.DB;
using Gurux.Service.Orm;
using Gurux.Service.Orm.Common.Enums;
using Gurux.Service.Orm.Enums;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySql.Data.MySqlClient;
using Oracle.ManagedDataAccess.Client;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Gurux.DLMS.AMI.Server.Services;

namespace Gurux.DLMS.AMI.Db
{
    /// <summary>
    /// Provides a factory for creating and managing provider database connections with connection pooling.
    /// </summary>
    /// <remarks>Configures connection pooling parameters such as minimum and maximum pool size, and
    /// connection timeout.</remarks>
    public class SqlConnectionFactory
     : IDbConnectionFactory, Gurux.DLMS.AMI.Server.Repository.IGXHistoryConnectionDiagnostics
    {
        /// <summary>Records successful and failed provider checkouts, including session initialization.</summary>
        private static readonly Histogram<double> _duration = GXIdlePolling._meter.CreateHistogram<double>("ami.connection.acquire", "ms");

        /// <summary>Tracks operations currently waiting for a provider connection.</summary>
        private static readonly UpDownCounter<long> _waiting = GXIdlePolling._meter.CreateUpDownCounter<long>("ami.connection.waiting");

        /// <summary>Tracks checked-out physical provider handles owned by this factory.</summary>
        private static readonly UpDownCounter<long> _active = GXIdlePolling._meter.CreateUpDownCounter<long>("ami.connection.active");

        /// <summary>Counts failed checkout attempts without recording exception details.</summary>
        private static readonly Counter<long> _failures = GXIdlePolling._meter.CreateCounter<long>("ami.connection.failures");

        /// <summary>Connection settings used when opening an independent database session.</summary>
        private string _connectionString;

        /// <summary>Original provider options used when the configured pool limits change.</summary>
        private readonly string _settings;

        /// <summary>Upper limit for pooled sessions when the provider string omits it.</summary>
        private int _maxPoolSize = DefaultMaxPoolSize;

        /// <summary>Connection budget used before a persisted pool size is available.</summary>
        internal const int DefaultMaxPoolSize = 30;

        /// <summary>Number of sessions retained when idle unless explicitly configured.</summary>
        private int _minPoolSize;

        /// <summary>Gets the effective provider settings for matching EF and ORM pools.</summary>
        internal string ConnectionSettings => _connectionString;
        /// <summary>Database provider used to create and initialize connections.</summary>
        private readonly DatabaseType _databaseType;
        /// <summary>Gets the provider used by history transaction coordination.</summary>
        internal DatabaseType ProviderType => _databaseType;
        /// <summary>
        /// Configuration template for an independent SQL query cache on each connection.
        /// </summary>
        public GXQueryCache? QueryCache { get; set; }


        /// <summary>
        /// Gets or sets the maximum number of connections allowed in the connection pool
        /// for this specific connection string.
        /// </summary>
        public int MaxPoolSize
        {
            get => _maxPoolSize;
            set
            {
                _maxPoolSize = value;
                _connectionString = BuildSettings(_settings);
            }
        }


        /// <summary>
        /// Gets or sets the minimum number of connections allowed in the connection pool 
        /// for this specific connection string.
        /// </summary>
        public int MinPoolSize
        {
            get => _minPoolSize;
            set
            {
                _minPoolSize = value;
                _connectionString = BuildSettings(_settings);
            }
        }

        /// <summary>
        /// SQL logging interceptor is used to log executed SQL queries and their execution times. 
        /// It can be set to an instance of GXSqlLoggingInterceptor, 
        /// which will receive notifications of executed SQL statements and their execution times, allowing for performance monitoring and debugging.
        /// </summary>
        public GXSqlLoggingInterceptor? Interceptor { get; set; }

        /// <summary>
        /// Initializes a provider factory using the specified connection string and
        /// configures connection pooling settings.
        /// </summary>
        /// <param name="databaseType">The type of the database.</param>
        /// <param name="connectionString">The connection string used to establish a connection to the database.</param>    
        public SqlConnectionFactory(DatabaseType databaseType, string connectionString)
        {
            _databaseType = databaseType;
            _settings = connectionString;
            _connectionString = BuildSettings(connectionString);
        }

        /// <summary>Applies pool defaults while preserving explicit provider options.</summary>
        /// <param name="connectionString">Original database configuration.</param>
        /// <returns>Provider settings shared by operations using this factory.</returns>
        private string BuildSettings(string connectionString)
        {
            switch (_databaseType)
            {
                case DatabaseType.MySQL:
                    {
                        var builder = new MySqlConnectionStringBuilder(connectionString);
                        // ORM joins require binary(16) GUIDs to compare by value.
                        builder.OldGuids = true;
                        builder.ConnectionReset = true;
                        // MySql.Data preserves aliases in ShouldSerialize. Inspect the supplied
                        // keys independently so explicit values equal to defaults also win.
                        var options = new DbConnectionStringBuilder { ConnectionString = connectionString };
                        var keys = options.Keys.Cast<string>().Select(key => key.Replace(" ", string.Empty))
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);
                        if (!keys.Contains("MinimumPoolSize") && !keys.Contains("MinPoolSize"))
                        {
                            builder.MinimumPoolSize = (uint)MinPoolSize;
                        }
                        if (!keys.Contains("MaximumPoolSize") && !keys.Contains("MaxPoolSize"))
                        {
                            builder.MaximumPoolSize = (uint)MaxPoolSize;
                        }
                        // FIFO reuse can keep every session from a burst busy enough to evade idle pruning.
                        if (!keys.Contains("ConnectionLifetime") && !keys.Contains("LoadBalanceTimeout"))
                        {
                            builder.ConnectionLifeTime = 60;
                        }
                        if (!keys.Contains("ConnectionTimeout") && !keys.Contains("ConnectTimeout"))
                        {
                            builder.ConnectionTimeout = 15;
                        }
                        return builder.ConnectionString;
                    }
                case DatabaseType.MSSQL:
                    {
                        var builder = new SqlConnectionStringBuilder(connectionString);
                        if (!builder.ShouldSerialize("Min Pool Size"))
                        {
                            builder.MinPoolSize = MinPoolSize;
                        }
                        if (!builder.ShouldSerialize("Max Pool Size"))
                        {
                            builder.MaxPoolSize = MaxPoolSize;
                        }
                        if (!builder.ShouldSerialize("Connect Timeout"))
                        {
                            builder.ConnectTimeout = 15;
                        }
                        return builder.ConnectionString;
                    }
                case DatabaseType.SqLite:
                    return new SqliteConnectionStringBuilder(connectionString).ConnectionString;
                case DatabaseType.Oracle:
                    {
                        var builder = new OracleConnectionStringBuilder(connectionString);
                        if (!builder.ShouldSerialize("Min Pool Size"))
                        {
                            builder.MinPoolSize = MinPoolSize;
                        }
                        if (!builder.ShouldSerialize("Max Pool Size"))
                        {
                            builder.MaxPoolSize = MaxPoolSize;
                        }
                        return builder.ConnectionString;
                    }
                case DatabaseType.PostgreSQL:
                    {
                        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
                        if (!builder.ShouldSerialize("MinPoolSize"))
                        {
                            builder.MinPoolSize = MinPoolSize;
                        }
                        if (!builder.ShouldSerialize("MaxPoolSize"))
                        {
                            builder.MaxPoolSize = MaxPoolSize;
                        }
                        return builder.ConnectionString;
                    }
                default:
                    throw new NotSupportedException($"Database type {_databaseType} is not supported by {nameof(SqlConnectionFactory)}.");
            }
        }

        /// <inheritdoc/>
        public async Task<DbConnection> CreateOpenConnectionAsync(
                CancellationToken cancellationToken = default)
        {
            DbConnection con = _databaseType switch
            {
                DatabaseType.MySQL => new MySqlConnection(_connectionString),
                DatabaseType.MSSQL => new SqlConnection(_connectionString),
                DatabaseType.SqLite => new SqliteConnection(_connectionString),
                DatabaseType.Oracle => new OracleConnection(_connectionString),
                DatabaseType.PostgreSQL => new Npgsql.NpgsqlConnection(_connectionString),
                _ => throw new NotSupportedException($"Database type {_databaseType} is not supported by {nameof(SqlConnectionFactory)}."),
            };
            long start = Stopwatch.GetTimestamp();
            _waiting.Add(1);
            try
            {
                await con.OpenAsync(cancellationToken);
                if (_databaseType == DatabaseType.MSSQL)
                {
                    // SQL Server retains the previous transaction isolation level when a
                    // pooled session is reused. Reset only newly checked-out sessions;
                    // explicit transactions and borrowed history leases retain their isolation.
                    await using var command = con.CreateCommand();
                    command.CommandText = "SET TRANSACTION ISOLATION LEVEL READ COMMITTED";
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }
                if (_active.Enabled)
                {
                    con.StateChange += OnSessionClosed;
                    _active.Add(1);
                }
                return con;
            }
            catch (Exception error)
            {
                _failures.Add(1, new KeyValuePair<string, object?>("exception", error.GetType().Name));
                await con.DisposeAsync();
                throw;
            }
            finally
            {
                _waiting.Add(-1);
                _duration.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        /// <summary>Ends a tracked checkout when the session closes or becomes unusable.</summary>
        /// <param name="sender">Provider handle that raised the event.</param>
        /// <param name="change">Previous and current connection states.</param>
        private static void OnSessionClosed(object? sender, System.Data.StateChangeEventArgs change)
        {
            if (sender is DbConnection connection &&
                change.CurrentState is System.Data.ConnectionState.Closed or System.Data.ConnectionState.Broken)
            {
                connection.StateChange -= OnSessionClosed;
                _active.Add(-1);
            }
        }

        /// <inheritdoc/>
        void Gurux.DLMS.AMI.Server.Repository.IGXHistoryConnectionDiagnostics.ConfigureHistoryLease(
            GXDbConnection db, bool notifySqlExcution) => ConfigureConnectionDiagnostics(db, notifySqlExcution);

        /// <summary>Attaches SQL diagnostics when execution notifications are requested.</summary>
        /// <param name="db">Connection whose executed commands are observed.</param>
        /// <param name="notifySqlExcution">Whether SQL execution notifications are enabled.</param>
        private void ConfigureConnectionDiagnostics(GXDbConnection db, bool notifySqlExcution)
        {
            var interceptor = Interceptor;
            if (notifySqlExcution && interceptor != null)
            {
                db.OnSqlExecuted += (_, e) => interceptor.PublishOrmCommand(e.Sql, e.Elapsed.TotalMilliseconds);
            }
        }

        /// <inheritdoc/>        
        public async Task<GXDbConnection> GetConnectionAsync(CancellationToken cancellationToken = default, bool notifySqlExcution = true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var historyLease = Gurux.DLMS.AMI.Server.Repository.GXHistoryScope.TryLease(this, notifySqlExcution);
            if (historyLease != null)
            {
                return historyLease;
            }
            // GXQueryCache must not be shared by concurrent ORM connections: reads can
            // otherwise spuriously return no rows, including active-user authorization checks.
            var profile = QueryCache;
            var cache = profile == null ? null : new GXQueryCache(profile.CacheTime, profile.DatabaseType);
            var connection = await CreateOpenConnectionAsync(cancellationToken);
            try
            {
                var db = new GXDbConnection(connection, null, cache);
                ConfigureConnectionDiagnostics(db, notifySqlExcution);
                return db;
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }
    }
}
