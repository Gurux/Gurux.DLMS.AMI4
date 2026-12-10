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

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Gurux.DLMS.AMI.Db;
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Shared.DIs;
using Gurux.DLMS.AMI.Server.Internal;
using Gurux.DLMS.AMI.Server.Repository;
using Gurux.Service.Orm;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Validates Agent allocations and commits module mutations using current creator permissions.</summary>
/// <param name="services">Authenticated Agent request scope.</param>
public sealed class GXAmiTaskResults(IServiceProvider services) : IGXAmiTaskResults
{
    /// <inheritdoc/>
    public async Task<string> CommitAsync(ClaimsPrincipal actor, GXAmiTaskClaim claim, string contractId,
        Func<IServiceProvider, CancellationToken, Task<string>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(claim);
        var task = await services.GetRequiredService<ITaskRepository>().ReadAsync(claim.TaskId, null, cancellationToken);
        GXTaskResultRules.ValidateClaim(task, claim, contractId);
        await ValidateAgentAsync(services, actor, claim.AgentId, cancellationToken);
        string? receipt = null;
        if (string.IsNullOrEmpty(task.Creator?.Id) || !await services.GetRequiredService<IGXAmiUserExecutionScope>().RunAsync(task.Creator.Id,
            async (local, principal) =>
            {
                receipt = await GXHistoryScope.RunAsync(local.GetRequiredService<IDbConnectionFactory>(), async connection =>
                {
                    var current = await local.GetRequiredService<ITaskRepository>().ReadAsync(claim.TaskId, null, cancellationToken);
                    if (current.Creator?.Id != ServerHelpers.GetUserId(principal))
                    {
                        throw new UnauthorizedAccessException();
                    }
                    GXTaskResultRules.ValidateClaim(current, claim, contractId);
                    await ValidateAgentAsync(local, actor, claim.AgentId, cancellationToken);
                    _ = GXAmiTaskResultContract.TryRead(current.Data, out var binding);
                    foreach (var policy in binding!.RequiredPolicies)
                    {
                        await local.GetRequiredService<IAuthorizationService>().EnsureAnyPolicyAsync(principal, policy);
                    }
                    if (current.TargetDevice is Guid deviceId)
                    {
                        _ = await local.GetRequiredService<IDeviceRepository>().ReadAsync(deviceId, device => device.Id, cancellationToken);
                    }
                    if (contractId == GXAmiClockSynchronizationOptions.ContractId)
                    {
                        _ = await GXClockTaskConnectionService.ReadTemplateAsync(local, current, cancellationToken);
                    }
                    if (!string.IsNullOrEmpty(current.Result))
                    {
                        return current.Result;
                    }
                    if (current.Ready != null)
                    {
                        throw new InvalidOperationException(Properties.Resources.ContentEdited);
                    }
                    var result = await action(local, cancellationToken);
                    if (string.IsNullOrEmpty(result) || result.Length > 8192)
                    {
                        throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("TaskResultMissing") ?? Properties.Resources.Error);
                    }
                    current.Result = result;
                    await connection.UpdateAsync(GXUpdateArgs.Update(current, item => item.Result!), cancellationToken);
                    return result;
                }, cancellationToken);
            }, cancellationToken))
        {
            throw new UnauthorizedAccessException();
        }
        return receipt!;
    }

    /// <summary>Checks that the registered Agent remains enabled and belongs to the authenticated reporting account.</summary>
    /// <param name="local">Repository scope used for the current authorization check.</param>
    /// <param name="actor">Authenticated reporting account.</param>
    /// <param name="agentId">Agent named in the allocation.</param>
    /// <param name="token">Cancels authorization reads.</param>
    /// <returns>Completes when Agent state and account membership have been validated.</returns>
    /// <exception cref="UnauthorizedAccessException">The Agent is disabled, removed or belongs to a different account.</exception>
    private static async Task ValidateAgentAsync(IServiceProvider local, ClaimsPrincipal actor, Guid agentId, CancellationToken token)
    {
        var agents = local.GetRequiredService<IAgentRepository>();
        var agent = await agents.ReadAsync(agentId, null, token);
        if (agent.Enabled != true || agent.Removed != null || !(await agents.GetUsersAsync(agentId, token)).Contains(ServerHelpers.GetUserId(actor)))
        {
            throw new UnauthorizedAccessException();
        }
    }
}
