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
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Server.Internal;
using Gurux.DLMS.AMI.Server.Services.KeyManagement;
using Gurux.DLMS.AMI.Shared.DIs;
using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.DLMS.AMI.Shared.DTOs.Device;
using Microsoft.AspNetCore.Authorization;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Releases temporary clock connection settings only to the active allocated Agent.</summary>
/// <param name="services">Authenticated Agent request scope with host repositories.</param>
public sealed class GXClockTaskConnectionService(IServiceProvider services)
{
    /// <summary>Resolves the immutable task's template under the creator's current grants.</summary>
    /// <param name="actor">Authenticated reporting Agent account.</param>
    /// <param name="claim">Exact active task allocation.</param>
    /// <param name="token">Cancels authorization and key acquisition.</param>
    /// <returns>Temporary operational settings for the claimed clock task.</returns>
    /// <exception cref="UnauthorizedAccessException">The claim, creator, Agent or current grants are invalid.</exception>
    public async Task<GXDevice> ReadAsync(ClaimsPrincipal actor, GXAmiTaskClaim claim, CancellationToken token)
    {
        var task = await services.GetRequiredService<ITaskRepository>().ReadAsync(claim.TaskId, null, token);
        ValidateTask(task, claim);
        await ValidateAgentAsync(services, actor, claim.AgentId, token);
        GXDevice? result = null;
        if (string.IsNullOrEmpty(task.Creator?.Id) || !await services.GetRequiredService<IGXAmiUserExecutionScope>().RunAsync(task.Creator.Id,
            async (local, principal) =>
            {
                var current = await local.GetRequiredService<ITaskRepository>().ReadAsync(claim.TaskId, null, token);
                ValidateTask(current, claim);
                if (current.Creator?.Id != ServerHelpers.GetUserId(principal))
                {
                    throw new UnauthorizedAccessException();
                }
                await ValidateAgentAsync(local, actor, claim.AgentId, token);
                _ = GXAmiTaskResultContract.TryRead(current.Data, out var contract);
                var authorization = local.GetRequiredService<IAuthorizationService>();
                foreach (var policy in new[] { "task.view", "device.view", "device-template.view", "attribute.edit" }.Concat(contract!.RequiredPolicies).Distinct())
                {
                    await authorization.EnsureAnyPolicyAsync(principal, policy);
                }
                var template = await ReadTemplateAsync(local, current, token);
                var device = await local.GetRequiredService<IDeviceRepository>().ReadAsync(current.TargetDevice!.Value, null, token);
                if (device.Removed != null || device.Enabled == false)
                {
                    throw new UnauthorizedAccessException();
                }
                result = await local.GetRequiredService<GXDeviceSettingsService>().ReadForTemplateAsync(principal, device.Id, template, token);
            }, token))
        {
            throw new UnauthorizedAccessException();
        }
        return result ?? throw new UnauthorizedAccessException();
    }

    /// <summary>Revalidates the current creator's selected template before connection or receipt replay.</summary>
    /// <param name="local">Current creator repository scope.</param>
    /// <param name="task">Persisted clock task whose immutable arguments bind the selected template.</param>
    /// <param name="token">Cancels current template authorization and reading.</param>
    /// <returns>The current accessible, unremoved template with clock read/write access.</returns>
    internal static async Task<GXDeviceTemplate> ReadTemplateAsync(IServiceProvider local, GXTask task, CancellationToken token)
    {
        if (!GXAmiTaskResultContract.TryRead(task.Data, out var contract) || contract.Id != GXAmiClockSynchronizationOptions.ContractId)
        {
            throw new UnauthorizedAccessException();
        }
        var options = GXAmiClockSynchronizationOptions.Read(contract.Arguments);
        var template = await local.GetRequiredService<IDeviceTemplateRepository>().ReadAsync(options.TemplateId, null, token);
        var logicalName = task.Attribute?.Object?.Template?.LogicalName;
        var clock = template.Objects?.SingleOrDefault(item => item.Removed == null && item.ObjectType == 8 && item.LogicalName == logicalName);
        var access = clock?.Attributes?.SingleOrDefault(item => item.Removed == null && item.Index == 2)?.AccessLevel;
        var version = template.Objects?.FirstOrDefault(item => item.ObjectType == 15)?.Version ?? 1;
        if (template.Removed != null || access == null || !(version >= 3 ? (access.Value & 3) == 3 : access is 3 or 6))
        {
            throw new UnauthorizedAccessException();
        }
        return template;
    }

    /// <summary>Requires an unfinished clock write with the exact current lease and versioned binding.</summary>
    /// <param name="task">Current persisted task.</param>
    /// <param name="claim">Agent-supplied allocation identity.</param>
    private static void ValidateTask(GXTask task, GXAmiTaskClaim claim)
    {
        GXTaskResultRules.ValidateClaim(task, claim, GXAmiClockSynchronizationOptions.ContractId);
        if (task.Ready != null || !string.IsNullOrEmpty(task.Result) || task.TargetDevice == null
            || task.TaskType != Gurux.DLMS.AMI.Shared.Enums.TaskType.Write || task.Index != 2
            || task.Attribute?.Object?.Template?.ObjectType != 8)
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>Checks registered Agent status and its authenticated account membership.</summary>
    /// <param name="local">Current host repository scope.</param>
    /// <param name="actor">Authenticated Agent account.</param>
    /// <param name="id">Allocated Agent identity.</param>
    /// <param name="token">Cancels Agent lookups.</param>
    /// <returns>Completes once the enabled Agent's account is verified.</returns>
    private static async Task ValidateAgentAsync(IServiceProvider local, ClaimsPrincipal actor, Guid id, CancellationToken token)
    {
        var repository = local.GetRequiredService<IAgentRepository>();
        var agent = await repository.ReadAsync(id, null, token);
        if (actor.Identity?.IsAuthenticated != true || agent.Enabled != true || agent.Removed != null
            || !(await repository.GetUsersAsync(id, token)).Contains(ServerHelpers.GetUserId(actor)))
        {
            throw new UnauthorizedAccessException();
        }
    }
}
