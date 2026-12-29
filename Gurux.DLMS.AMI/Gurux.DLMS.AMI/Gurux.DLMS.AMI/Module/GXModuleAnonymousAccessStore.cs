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

using System.Text.Json;
using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.Service.Orm;

namespace Gurux.DLMS.AMI.Server.Module;

/// <summary>Stores host-approved anonymous routes independently of module-controlled settings.</summary>
/// <param name="openConnection">Creates the host database connection used to persist approvals.</param>
public sealed class GXModuleAnonymousAccessStore(Func<CancellationToken, Task<GXDbConnection>> openConnection)
{
    /// <summary>Host configuration key reserved for administrator-managed route approvals.</summary>
    internal const string ConfigurationName = "ModuleAnonymousEndpoints";
    /// <summary>Serializes initialization and durable changes without locking request-time authorization.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>Immutable snapshots published only after the corresponding database operation succeeds.</summary>
#if NET11_0_OR_GREATER
    private Dictionary<string, string[]> _approved = [with(StringComparer.OrdinalIgnoreCase)];
#else
    private Dictionary<string, string[]> _approved = new(StringComparer.OrdinalIgnoreCase);
#endif
    /// <summary>Whether the initial durable snapshot has been loaded successfully.</summary>
    private bool _loaded;

    /// <summary>Loads approvals before any module routes are published.</summary>
    /// <param name="token">Cancels the database read.</param>
    /// <returns>A task completing when the approved routes have been loaded.</returns>
    public async Task InitializeAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try
        {
            await LoadCoreAsync(token);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads the approved routes for one module without exposing mutable storage.</summary>
    /// <param name="moduleId">Stable module identity.</param>
    /// <returns>A copy of the exact approved method and route pairs.</returns>
    public string[] GetApprovedEndpoints(string moduleId) => Volatile.Read(ref _approved).TryGetValue(moduleId, out var routes) ? [.. routes] : [];

    /// <summary>Checks an exact module-owned route approval.</summary>
    /// <param name="moduleId">Stable module identity.</param>
    /// <param name="endpoint">Exact method and absolute route pair.</param>
    /// <returns>True when the administrator has approved this exact pair for the module.</returns>
    public bool IsApproved(string moduleId, string endpoint) => Volatile.Read(ref _approved).TryGetValue(moduleId, out var routes) && routes.Contains(endpoint, StringComparer.Ordinal);

    /// <summary>Atomically replaces one module's approvals after durable persistence succeeds.</summary>
    /// <param name="moduleId">Stable module identity.</param>
    /// <param name="endpoints">Exact module-owned routes approved by the administrator; empty revokes all.</param>
    /// <param name="token">Cancels persistence.</param>
    /// <returns>A task completing after the new approvals are durable and visible.</returns>
    /// <exception cref="ArgumentException">A route does not belong to the specified module.</exception>
    public async Task SetAsync(string moduleId, IEnumerable<string> endpoints, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        var routes = endpoints.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (routes.Any(route => string.IsNullOrEmpty(route) || route.IndexOf(' ') < 1 ||
            !route[(route.IndexOf(' ') + 1)..].StartsWith("/api/modules/" + moduleId + "/", StringComparison.Ordinal)))
        {
            throw new ArgumentException(Properties.Resources.ModuleAnonymousEndpointNotDeclared, nameof(endpoints));
        }
        await SetReviewedAsync(moduleId, routes, token);
    }

    /// <summary>Persists routes validated against the active module, including routes outside the module API prefix.</summary>
    /// <param name="moduleId">Identity of the module whose declarations were reviewed.</param>
    /// <param name="routes">Detached, sorted snapshot of approved method and route pairs.</param>
    /// <param name="token">Cancels persistence before the approvals are published.</param>
    /// <returns>A task completing when the updated approvals are available to request handlers.</returns>
    internal async Task SetReviewedAsync(string moduleId, string[] routes, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            await LoadCoreAsync(token);
            var next = new Dictionary<string, string[]>(Volatile.Read(ref _approved), StringComparer.OrdinalIgnoreCase);
            if (routes.Length == 0)
            {
                next.Remove(moduleId);
            }
            else
            {
                next[moduleId] = routes;
            }
            await using var connection = await openConnection(token);
            var record = await connection.SingleOrDefaultAsync<GXConfiguration>(
                GXSelectArgs.SelectAll<GXConfiguration>(row => row.Name == ConfigurationName), token);
            if (record == null)
            {
                record = new GXConfiguration { Id = Guid.NewGuid(), Name = ConfigurationName, Settings = JsonSerializer.Serialize(next) };
                await connection.InsertAsync(GXInsertArgs.Insert(record), token);
            }
            else
            {
                record.Settings = JsonSerializer.Serialize(next);
                await connection.UpdateAsync(GXUpdateArgs.Update(record, row => row.Settings!), token);
            }
            Volatile.Write(ref _approved, next);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads the initial snapshot while the operation semaphore is held.</summary>
    /// <param name="token">Cancels connection creation or the configuration read.</param>
    /// <returns>A task completing after a successful load; later calls reuse the immutable snapshot.</returns>
    private async Task LoadCoreAsync(CancellationToken token)
    {
        if (_loaded)
        {
            return;
        }
        await using var connection = await openConnection(token);
        var record = await connection.SingleOrDefaultAsync<GXConfiguration>(
            GXSelectArgs.SelectAll<GXConfiguration>(row => row.Name == ConfigurationName), token);
        var saved = record?.Settings == null ? [] : JsonSerializer.Deserialize<Dictionary<string, string[]>>(record.Settings) ?? [];
        Volatile.Write(ref _approved, new Dictionary<string, string[]>(saved, StringComparer.OrdinalIgnoreCase));
        _loaded = true;
    }
}
