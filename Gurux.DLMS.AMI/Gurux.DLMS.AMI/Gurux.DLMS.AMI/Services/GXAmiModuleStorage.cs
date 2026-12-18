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

using Gurux.DLMS.AMI.Db;
using Gurux.DLMS.AMI.Module;
using Gurux.DLMS.AMI.Server.Repository;
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Shared.DTOs.Module;
using Gurux.Service.Orm;
using Gurux.Service.Orm.Model;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Gurux.DLMS.AMI.Server.Services
{
    /// <summary>
    /// Stores shared operations and encrypted properties using the host's atomic transaction.
    /// </summary>
    /// <param name="factory">Host database connection factory.</param>
    /// <param name="atomic">Current repository transaction.</param>
    /// <param name="services">Trusted host services, including credential encryption.</param>
    public sealed class GXAmiModuleStorage(IDbConnectionFactory factory,
        IGXAmiAtomicOperation atomic, IServiceProvider services) : IGXAmiModuleStorage
    {
        /// <summary>Shares successful validation across scopes without retaining retired database factories.</summary>
        private static readonly ConditionalWeakTable<IDbConnectionFactory, Preparation> _preparations = new();

        /// <summary>Coordinates validation and physical expiry cleanup for one database.</summary>
        private sealed class Preparation
        {
            /// <summary>Serializes only maintenance for this factory.</summary>
            internal readonly SemaphoreSlim Gate = new(1, 1);

            /// <summary>Monotonic deadline for detecting external schema changes.</summary>
            internal long ValidateAfter;

            /// <summary>Monotonic deadline for deleting expired rows.</summary>
            internal long CleanAfter;
        }

        /// <summary>
        /// Gets the localized message for a conflicting module storage mutation.
        /// </summary>
        private static string Conflict => Properties.Resources.ResourceManager.GetString("ModuleStorageConflict") ?? Properties.Resources.Error;

        /// <inheritdoc/>
        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            var state = _preparations.GetOrCreateValue(factory);
            await state.Gate.WaitAsync(cancellationToken);
            try
            {
                long tick = Environment.TickCount64;
                if (tick < state.ValidateAfter && tick < Volatile.Read(ref state.CleanAfter))
                {
                    return;
                }
                await using var db = await factory.GetConnectionAsync(cancellationToken);
                if (tick >= state.ValidateAfter)
                {
                    var schema = new GXSchemaManager(db);
                    if (!schema.TableExist<GXModuleOperation>())
                    {
                        schema.CreateTable<GXModuleOperation>(false, false);
                    }
                    await GXModuleStorageSchema.EnsureAsync(db.Connection, db.GetTableName<GXModuleOperation>(),
                        db.GetTableName<GXModuleProperty>(), cancellationToken);
                    state.ValidateAfter = tick + 300_000;
                }
                if (tick >= Volatile.Read(ref state.CleanAfter))
                {
                    var now = DateTimeOffset.UtcNow;
                    await db.DeleteAsync(GXDeleteArgs.Delete<GXModuleOperation>(item =>
                        item.Expires != null && item.Expires <= now), cancellationToken);
                    Volatile.Write(ref state.CleanAfter, tick + 300_000);
                }
            }
            catch
            {
                state.ValidateAfter = 0;
                throw;
            }
            finally
            {
                state.Gate.Release();
            }
        }

        /// <inheritdoc/>
        public async Task<GXModuleOperation?> ReadOperationAsync(string moduleId, string kind,
            string operationId, string ownerId, CancellationToken cancellationToken = default)
        {
            ValidateScope(moduleId, kind, ownerId);
            if (string.IsNullOrWhiteSpace(operationId) || operationId.Length > 128)
            {
                throw new ArgumentException(Conflict, nameof(operationId));
            }
            string id = GXModuleStorage.GetOperationId(moduleId, kind, operationId);
            await using var db = await OpenAsync(cancellationToken);
            var value = await db.SingleOrDefaultAsync<GXModuleOperation>(
                GXSelectArgs.SelectAll<GXModuleOperation>(item => item.Id == id), cancellationToken);
            if (value != null && value.OwnerId != ownerId)
            {
                throw new UnauthorizedAccessException(Conflict);
            }
            return value?.Expires <= DateTimeOffset.UtcNow ? null : value;
        }

        /// <inheritdoc/>
        public async Task<IReadOnlyList<GXModuleOperation>> ListOperationsAsync(string moduleId, string kind,
            string ownerId, int offset, int limit, CancellationToken cancellationToken = default)
        {
            ValidateScope(moduleId, kind, ownerId);
            if (offset < 0 || limit is < 1 or > 200)
            {
                throw new ArgumentOutOfRangeException(nameof(limit));
            }
            var now = DateTimeOffset.UtcNow;
            var query = GXSelectArgs.SelectAll<GXModuleOperation>(item => item.ModuleId == moduleId
                && item.Kind == kind && item.OwnerId == ownerId && (item.Expires == null || item.Expires > now));
            query.Index = (uint)offset;
            query.Count = (uint)limit;
            query.Descending = true;
            query.OrderBy.Add<GXModuleOperation>(item => item.Created);
            query.OrderBy.Add<GXModuleOperation>(item => item.Id);
            await using var db = await OpenAsync(cancellationToken);
            return await db.SelectAsync<GXModuleOperation>(query, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task SaveOperationAsync(GXModuleOperation value, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(value);
            ValidateScope(value.ModuleId, value.Kind, value.OwnerId);
            if (string.IsNullOrWhiteSpace(value.OperationId) || value.OperationId.Length > 128
                || value.Fingerprint.Length > 64 || value.State.Length > 64 || value.SchemaVersion < 1
                || value.Data.Length > 1048576 || value.CorrelationId?.Length > 128
                || value.ParentId?.Length > 128 || value.SearchText?.Length > 32768)
            {
                throw new ArgumentException(Conflict, nameof(value));
            }
            using var json = JsonDocument.Parse(value.Data);
            value.Id = GXModuleStorage.GetOperationId(value.ModuleId, value.Kind, value.OperationId);
            await using var db = new GXDbConnection(atomic.OpenConnection(), null);
            var id = value.Id;
            var previous = await db.SingleOrDefaultAsync<GXModuleOperation>(
                GXSelectArgs.SelectAll<GXModuleOperation>(item => item.Id == id), cancellationToken);
            if (previous == null)
            {
                if (value.ConcurrencyStamp != null)
                {
                    throw new InvalidOperationException(Conflict);
                }
                if (value.Created == default)
                {
                    value.Created = DateTimeOffset.UtcNow;
                }
                value.ConcurrencyStamp = Guid.NewGuid().ToString();
                await db.InsertAsync(GXInsertArgs.Insert(value), cancellationToken);
            }
            else
            {
                if (previous.OwnerId != value.OwnerId || previous.Fingerprint != value.Fingerprint
                    || previous.SchemaVersion > value.SchemaVersion || value.ConcurrencyStamp == null
                    || previous.ConcurrencyStamp != value.ConcurrencyStamp)
                {
                    throw new InvalidOperationException(Conflict);
                }
                value.Created = previous.Created;
                value.Updated = DateTimeOffset.UtcNow;
                var update = GXUpdateArgs.Update(value, item => new
                {
                    item.Data, item.State, item.SchemaVersion, item.Updated, item.Expires,
                    item.CorrelationId, item.ParentId, item.SearchText
                });
                var expected = previous.ConcurrencyStamp;
                update.Where.And<GXModuleOperation>(item => item.ConcurrencyStamp == expected);
                if (await db.UpdateAsync(update, cancellationToken) != 1)
                {
                    throw new InvalidOperationException(Conflict);
                }
                value.ConcurrencyStamp = (await db.SingleOrDefaultAsync<GXModuleOperation>(
                    GXSelectArgs.SelectAll<GXModuleOperation>(item => item.Id == id), cancellationToken))!.ConcurrencyStamp;
            }
            if (value.Expires <= DateTimeOffset.UtcNow)
            {
                Volatile.Write(ref _preparations.GetOrCreateValue(factory).CleanAfter, 0);
            }
        }

        /// <inheritdoc/>
        public async Task<IReadOnlyList<GXModuleProperty>> ReadPropertiesAsync(string moduleId, string prefix,
            CancellationToken cancellationToken = default)
        {
            ValidateProperty(moduleId, prefix);
            await using var db = await OpenAsync(cancellationToken);
            var query = GXSelectArgs.SelectAll<GXModuleProperty>(item => item.Module == new GXModule(moduleId)
                && item.Removed == null && item.Name!.StartsWith(prefix));
            var values = await db.SelectAsync<GXModuleProperty>(query, cancellationToken);
            var crypto = services.GetRequiredService<IGXAmiCryptoService>();
            foreach (var value in values)
            {
                value.Module = new GXModule(moduleId);
                var encrypted = JsonSerializer.Deserialize<string>(value.Value!)!;
                byte[] plain = await crypto.DecryptAsync(encrypted);
                try
                {
                    value.Value = Encoding.UTF8.GetString(plain);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }
            return values;
        }

        /// <inheritdoc/>
        public async Task SavePropertyAsync(GXModuleProperty value, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(value);
            ValidateProperty(value.Module?.Id, value.Name);
            if (value.Value == null || value.Value.Length > 1048576)
            {
                throw new ArgumentException(Conflict, nameof(value));
            }
            using var json = JsonDocument.Parse(value.Value);
            await using var db = new GXDbConnection(atomic.OpenConnection(), null);
            var moduleId = value.Module!.Id;
            var name = value.Name;
            var previous = await db.SingleOrDefaultAsync<GXModuleProperty>(GXSelectArgs.SelectAll<GXModuleProperty>(
                item => item.Module == new GXModule(moduleId) && item.Name == name), cancellationToken);
            if (previous?.ConcurrencyStamp != value.ConcurrencyStamp)
            {
                throw new InvalidOperationException(Conflict);
            }
            var stored = new GXModuleProperty
            {
                Id = previous?.Id ?? Guid.NewGuid(), Module = new GXModule(moduleId), Name = name,
                Value = JsonSerializer.Serialize(Convert.ToBase64String(await services.GetRequiredService<IGXAmiCryptoService>().EncryptAsync(value.Value))),
                CreationTime = previous?.CreationTime ?? DateTimeOffset.UtcNow,
                Updated = previous == null ? null : DateTimeOffset.UtcNow, Removed = value.Removed,
                ConcurrencyStamp = previous?.ConcurrencyStamp ?? Guid.NewGuid().ToString()
            };
            if (previous == null)
            {
                await db.InsertAsync(GXInsertArgs.Insert(stored), cancellationToken);
            }
            else
            {
                var update = GXUpdateArgs.Update(stored, item => new { item.Value, item.Updated, item.Removed });
                var expected = previous.ConcurrencyStamp;
                update.Where.And<GXModuleProperty>(item => item.ConcurrencyStamp == expected);
                if (await db.UpdateAsync(update, cancellationToken) != 1)
                {
                    throw new InvalidOperationException(Conflict);
                }
            }
            value.Id = stored.Id;
            value.CreationTime = stored.CreationTime;
            value.Updated = stored.Updated;
            value.ConcurrencyStamp = (await db.SingleOrDefaultAsync<GXModuleProperty>(
                GXSelectArgs.SelectAll<GXModuleProperty>(item => item.Id == stored.Id), cancellationToken))!.ConcurrencyStamp;
        }

        /// <summary>
        /// Borrows the active transaction when available, otherwise opens an independent read connection.
        /// </summary>
        /// <param name="token">Cancels connection allocation.</param>
        /// <returns>A connection disposed by its caller.</returns>
        private Task<GXDbConnection> OpenAsync(CancellationToken token)
        {
            var lease = GXHistoryScope.TryLease(factory);
            return lease != null ? Task.FromResult(lease) : factory.GetConnectionAsync(token);
        }

        /// <summary>
        /// Validates bounded identifiers before any storage access.
        /// </summary>
        /// <param name="moduleId">Owning module.</param>
        /// <param name="kind">Operation category.</param>
        /// <param name="ownerId">Authenticated owner.</param>
        private static void ValidateScope(string moduleId, string kind, string ownerId)
        {
            if (string.IsNullOrWhiteSpace(moduleId) || moduleId.Length > 64 || string.IsNullOrWhiteSpace(kind)
                || kind.Length > 64 || string.IsNullOrWhiteSpace(ownerId) || ownerId.Length > 512)
            {
                throw new ArgumentException(Conflict);
            }
        }

        /// <summary>
        /// Restricts trusted property writes to the reserved namespace.
        /// </summary>
        /// <param name="moduleId">Owning module.</param>
        /// <param name="name">Reserved property name.</param>
        private static void ValidateProperty(string? moduleId, string? name)
        {
            if (string.IsNullOrWhiteSpace(moduleId) || moduleId.Length > 64
                || !GXModuleSettings.IsDataProperty(name) || name!.Length > 64)
            {
                throw new ArgumentException(Conflict);
            }
        }
    }
}
