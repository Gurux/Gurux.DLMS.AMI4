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

using Gurux.DLMS.AMI.Shared.DTOs.Workflow;
using Gurux.Service.Orm;
using Gurux.Service.Orm.Common.Enums;
using Gurux.Service.Orm.Common.Model;
using Gurux.Service.Orm.Model;
using Oracle.ManagedDataAccess.Client;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Maintains the database-owned publication queue key for both new and existing operations.</summary>
/// <remarks>The generated column stays outside the writable DTO so older writers and partial updates
/// cannot overwrite the key. Each database maintains the index in the transaction changing the row.</remarks>
internal static class GXWorkflowPublication
{
    /// <summary>Physical column excluded from ORM insert and update projections.</summary>
    private const string Pending = "PublicationPending";

    /// <summary>Builds one ordered recovery page from the pending portion of the index.</summary>
    /// <returns>Up to 100 operations in start time and identifier order.</returns>
    internal static GXSelectArgs Query()
    {
        var query = GXSelectArgs.SelectAll<GXWorkflowOperation>();
        var column = new GXColumnSchema { Name = Pending, Type = typeof(int) };
        query.Where.FilterBy([(column, 1)]);
        query.OrderBy.Add<GXWorkflowOperation>(operation => operation.Started);
        query.OrderBy.Add<GXWorkflowOperation>(operation => operation.Id);
        query.Count = 100;
        return query;
    }

    /// <summary>Installs the publication key and ordered indexes for publication, event fan-out and delivery claims.</summary>
    /// <param name="db">Bootstrap or migration connection for the target database.</param>
    /// <exception cref="NotSupportedException">The provider has no supported generated-column syntax.</exception>
    /// <remarks>Each step can resume after an interruption. If another host races this migration,
    /// accept a failed DDL statement only after observing the required object in the catalog.</remarks>
    internal static void Ensure(GXDbConnection db)
    {
        string table = db.GetTableName<GXWorkflowOperation>();
        if (!string.Equals(table, nameof(GXWorkflowOperation), StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException(nameof(GXWorkflowOperation));
        }
        var provider = db.DatabaseType;
        string no = provider == DatabaseType.PostgreSQL ? "FALSE" : "0";
        // Keep SQL three-valued logic. In particular NULL is not an explicit false acknowledgement.
        string expression = $"""
            CASE WHEN Code <> '{GXWorkflowService.EventRecord}' AND Code <> '{GXWorkflowService.DeliveryRecord}'
              AND (StartedPublished = {no} OR (Finished IS NOT NULL AND
                  (OutcomePublished = {no} OR FinishedPublished = {no})))
            THEN 1 ELSE 0 END
            """;
        string definition = provider switch
        {
            DatabaseType.MySQL or DatabaseType.MariaDB => $"TINYINT GENERATED ALWAYS AS ({expression}) VIRTUAL",
            DatabaseType.SqLite => $"INTEGER GENERATED ALWAYS AS ({expression}) VIRTUAL",
            DatabaseType.PostgreSQL => $"integer GENERATED ALWAYS AS ({expression}) STORED",
            DatabaseType.MSSQL => $"AS ({expression})",
            DatabaseType.Oracle => $"GENERATED ALWAYS AS ({expression}) VIRTUAL",
            _ => throw new NotSupportedException(provider.ToString())
        };
        string catalog = provider switch
        {
            DatabaseType.MySQL or DatabaseType.MariaDB => $"information_schema.columns WHERE table_schema = DATABASE() AND table_name = '{table}' AND column_name = '{Pending}' AND generation_expression IS NOT NULL AND generation_expression <> ''",
            DatabaseType.SqLite => $"pragma_table_xinfo('{table}') WHERE name = '{Pending}' COLLATE NOCASE AND hidden IN (2, 3)",
            DatabaseType.PostgreSQL => $"pg_attribute WHERE attrelid = '{table}'::regclass AND attname = lower('{Pending}') AND attgenerated <> '' AND NOT attisdropped",
            DatabaseType.MSSQL => $"sys.computed_columns WHERE object_id = OBJECT_ID('{table}') AND name = '{Pending}'",
            DatabaseType.Oracle => $"user_tab_cols WHERE table_name = UPPER('{table}') AND column_name = UPPER('{Pending}') AND virtual_column = 'YES'",
            _ => throw new NotSupportedException(provider.ToString())
        };
        EnsureObject(db, () => db.ExecuteScalar<int>($"SELECT COUNT(*) FROM {catalog}") == 1,
            $"ALTER TABLE {table} ADD {Pending} {definition}");

        EnsureIndex(db, table, "IX_GXWorkflowPublication", Pending,
            nameof(GXWorkflowOperation.Started), nameof(GXWorkflowOperation.Id));
        EnsureIndex(db, table, "IX_GXWorkflowOperation_Queue", nameof(GXWorkflowOperation.Code),
            nameof(GXWorkflowOperation.State), nameof(GXWorkflowOperation.Started), nameof(GXWorkflowOperation.Id));
    }

    /// <summary>Reuses an equivalent leading key sequence, including an index named by an administrator.</summary>
    /// <param name="db">Connection owning the schema description cache.</param>
    /// <param name="table">Validated workflow table identifier.</param>
    /// <param name="name">Fixed index name used only when an equivalent index is absent.</param>
    /// <param name="columns">Equality keys followed by the deterministic ordering keys.</param>
    private static void EnsureIndex(GXDbConnection db, string table, string name, params string[] columns)
    {
        EnsureObject(db, () => new GXSchemaManager(db).Describe<GXWorkflowOperation>().Indexes.Any(index =>
            index.Columns.OrderBy(column => column.Position).Take(columns.Length).Select(column => column.Name)
                .SequenceEqual(columns, StringComparer.OrdinalIgnoreCase)),
            $"CREATE INDEX {name} ON {table} ({string.Join(", ", columns)})");
    }

    /// <summary>Runs a recoverable DDL step and discards pre-change schema descriptions.</summary>
    /// <param name="db">Connection owning the schema cache.</param>
    /// <param name="exists">Checks the target database for the required object.</param>
    /// <param name="sql">DDL built exclusively from mapped identifiers and fixed expressions.</param>
    private static void EnsureObject(GXDbConnection db, Func<bool> exists, string sql)
    {
        for (int attempt = 0; !exists(); ++attempt)
        {
            try
            {
                db.ExecuteNonQuery(sql);
                db.SchemaCache.Clear();
                return;
            }
            catch (GXDatabaseException error)
            {
                db.SchemaCache.Clear();
                // Concurrent Oracle DDL can deadlock before either host has created the index.
                // Retry only transient schema locks, outside the migration transaction.
                if (attempt < 2 && error.InnerException is OracleException { Number: 54 or 60 or 4020 })
                {
                    Thread.Sleep(Random.Shared.Next(100, 500) * (attempt + 1));
                    continue;
                }
                if (!exists())
                {
                    throw;
                }
                return;
            }
        }
    }
}
