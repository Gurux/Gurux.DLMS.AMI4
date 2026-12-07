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
using Gurux.DLMS.AMI.Services;
using Gurux.Service.Orm;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Combines current route membership with live execution-contract leases.</summary>
/// <param name="database">Host database connection factory.</param>
internal sealed class GXAmiAgentCapabilities(IDbConnectionFactory database) : IGXAmiAgentCapabilities
{

    /// <inheritdoc/>
    public async Task<bool> SupportsAsync(Guid agentId, string contract, int version, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.GetConnectionAsync(cancellationToken);
        if (await connection.SingleOrDefaultAsync<GXAgentExecutionEligibility>(GXSelectArgs.Select<GXAgentExecutionEligibility>(a => a.Id,
            a => a.Id == agentId && a.Enabled == true && a.Removed == null), cancellationToken) == null)
        {
            return false;
        }
        var now = DateTimeOffset.UtcNow;
        var leases = await connection.SelectAsync<GXAgentCapabilityLease>(GXSelectArgs.SelectAll<GXAgentCapabilityLease>(
            l => l.AgentId == agentId && l.RegistrationExpiration > now), cancellationToken);
        return leases.Count != 0 && leases.All(l => l.Expiration > now && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(l.Contracts)
            ?.TryGetValue(contract, out var supported) == true && supported == version);
    }

    /// <inheritdoc/>
    public async Task<bool> SupportsDeviceAsync(Guid deviceId, string contract, int version, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.GetConnectionAsync(cancellationToken);
        var query = GXSelectArgs.Select<GXAgentExecutionEligibility>(a => a.Id, a => a.Enabled == true && a.Removed == null);
        query.Joins.AddInnerJoin<GXAgentExecutionEligibility, GXAgentExecutionGroupMember>(a => a.Id, a => a.AgentId);
        query.Joins.AddInnerJoin<GXAgentExecutionGroupMember, GXAgentExecutionGroupRoute>(a => a.AgentGroupId, a => a.AgentGroupId);
        query.Joins.AddInnerJoin<GXAgentExecutionGroupRoute, GXAgentExecutionDeviceMember>(a => a.DeviceGroupId, a => a.DeviceGroupId);
        query.Where.And<GXAgentExecutionDeviceMember>(a => a.DeviceId == deviceId);
        var agents = await connection.SelectAsync<GXAgentExecutionEligibility>(query, cancellationToken);
        var direct = GXSelectArgs.Select<GXAgentExecutionGateway>(g => new { g.Id, g.Agent }, g => g.Removed == null);
        direct.Joins.AddInnerJoin<GXAgentExecutionGateway, GXAgentExecutionEligibility>(g => g.Agent!, a => a.Id);
        direct.Joins.AddInnerJoin<GXAgentExecutionGateway, GXAgentExecutionGatewayDevice>(g => g.Id, g => g.GatewayId);
        direct.Where.And<GXAgentExecutionGatewayDevice>(g => g.DeviceId == deviceId);
        direct.Where.And<GXAgentExecutionEligibility>(a => a.Enabled == true && a.Removed == null);
        var gateways = await connection.SelectAsync<GXAgentExecutionGateway>(direct, cancellationToken);
        var groups = GXSelectArgs.Select<GXAgentExecutionGateway>(g => new { g.Id, g.Agent }, g => g.Removed == null);
        groups.Joins.AddInnerJoin<GXAgentExecutionGateway, GXAgentExecutionEligibility>(g => g.Agent!, a => a.Id);
        groups.Joins.AddInnerJoin<GXAgentExecutionGateway, GXAgentExecutionGatewayGroup>(g => g.Id, g => g.GatewayId);
        groups.Joins.AddInnerJoin<GXAgentExecutionGatewayGroup, GXAgentExecutionDeviceMember>(g => g.DeviceGroupId, g => g.DeviceGroupId);
        groups.Where.And<GXAgentExecutionDeviceMember>(g => g.DeviceId == deviceId);
        groups.Where.And<GXAgentExecutionEligibility>(a => a.Enabled == true && a.Removed == null);
        gateways.AddRange(await connection.SelectAsync<GXAgentExecutionGateway>(groups, cancellationToken));
        var ids = agents.Select(a => a.Id).Concat(gateways.Where(g => g.Agent != null).Select(g => g.Agent!.Value)).Distinct().ToArray();
        foreach (var id in ids)
        {
            if (!await SupportsAsync(id, contract, version, cancellationToken))
            {
                return false;
            }
        }
        return ids.Length != 0;
    }
}
