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
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Server.Services;
using Gurux.DLMS.AMI.Shared.Rest;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Gurux.DLMS.AMI.Server.Repository;

/// <summary>Provides allocated-Agent-only clock connection settings without persisting an override.</summary>
public partial class TaskController
{
    /// <summary>Loads temporary connection settings from the claimed clock task's immutable template.</summary>
    /// <param name="claim">Task and active Agent allocation identity.</param>
    /// <param name="services">Authenticated host request scope.</param>
    /// <param name="cancellationToken">Cancels authorization and operational key acquisition.</param>
    /// <returns>Device operational settings, or a generic authorization rejection.</returns>
    [HttpPost("ClockConnection")]
    [Authorize(Policy = GXTaskPolicies.Edit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<GetDeviceResponse>> ClockConnection(GXAmiTaskClaim claim,
        [FromServices] IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            return new GetDeviceResponse { Item = await new GXClockTaskConnectionService(services).ReadAsync(User, claim, cancellationToken) };
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException)
        {
            return BadRequest();
        }
    }
}
