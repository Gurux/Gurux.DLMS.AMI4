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
using Gurux.DLMS.AMI.Hubs;
using Gurux.Service.Orm;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Keeps all authenticated live registrations visible across nodes, including legacy Agents without advertisements.</summary>
/// <param name="database">Shared AMI database factory.</param>
/// <param name="logger">Records failed heartbeat maintenance.</param>
internal sealed class GXAgentRegistrationHeartbeat(IDbConnectionFactory database, ILogger<GXAgentRegistrationHeartbeat> logger) : BackgroundService
{

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var active = await GuruxAMiHub.AgentConnections.SnapshotAsync(stoppingToken);
                    await using var connection = await database.GetConnectionAsync(stoppingToken);
                    foreach (var pair in active)
                    {
                        var lease = new GXAgentCapabilityLease { Id = pair.Key, RegistrationExpiration = DateTimeOffset.UtcNow.AddMinutes(2) };
                        await connection.UpdateAsync(GXUpdateArgs.Update(lease, l => l.RegistrationExpiration, l => l.Id == pair.Key), stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception error) { logger.LogWarning(error, "Agent registration heartbeat failed."); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
