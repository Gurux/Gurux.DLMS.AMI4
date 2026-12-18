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

using Gurux.DLMS.AMI.Client.Shared;
using Gurux.DLMS.AMI.Module;
using Gurux.DLMS.AMI.Module.Enums;
using Gurux.DLMS.AMI.Server.Cron;
using Gurux.DLMS.AMI.Shared.DIs;
using Gurux.DLMS.AMI.Shared.DTOs.Module;
using Microsoft.AspNetCore.Authorization;

namespace Gurux.DLMS.AMI.Server.Module;

/// <summary>Applies an editor deployment change using fresh services in the task owner's scope.</summary>
/// <param name="services">Background execution scope with the captured user.</param>
/// <param name="requested">Detached editor values including the requested deployment state.</param>
internal sealed class GXModuleLifecycleTask(IServiceProvider services, GXModule requested) : IGXBackgroundTask
{

    /// <inheritdoc />
    public string TaskId => GXModuleSaveResponse.TaskId;

    /// <summary>Determines whether saving requires activation, a startup retry or shutdown.</summary>
    /// <param name="current">Persisted module with a runtime snapshot.</param>
    /// <param name="enabled">Requested deployment choice.</param>
    /// <returns>True when a lifecycle operation is necessary.</returns>
    internal static bool RequiresChange(GXModule current, bool? enabled) =>
        enabled.HasValue && (current.Enabled != enabled ||
            enabled.Value && current.RuntimeState is null or (byte)AmiModuleState.Failed or (byte)AmiModuleState.Stopped);

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var user = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.User
            ?? throw new UnauthorizedAccessException();
        var authorization = services.GetRequiredService<IAuthorizationService>();
        if (!(await authorization.AuthorizeAsync(user, GXModulePolicies.Edit)).Succeeded ||
            (string.Equals(requested.Id, "QRCode", StringComparison.OrdinalIgnoreCase) && !user.IsInRole(GXRoles.Admin)))
        {
            throw new UnauthorizedAccessException();
        }
        var repository = services.GetRequiredService<IModuleRepository>();
        var modules = services.GetRequiredService<IGXModuleService>();
        var current = await repository.ReadAsync(requested.Id, null, cancellationToken);
        requested.Status = current.Status;
        requested.RuntimeState = current.RuntimeState;
        if (RequiresChange(current, requested.Enabled))
        {
            if (requested.Enabled == true)
            {
                current.Properties = requested.Properties;
                await modules.EnableModuleAsync(user, current, cancellationToken);
            }
            else
            {
                var state = await modules.DisableModuleAsync(user, requested, cancellationToken);
                if (state == AmiModuleState.Failed)
                {
                    throw new InvalidOperationException(GXModuleService.LiveUpdateMessage("ModuleUpdateStopIncomplete"));
                }
            }
        }
        await modules.UpdateModuleSettingsAsync(requested, cancellationToken);
        await repository.UpsertAsync(requested, null, cancellationToken);
    }
}
