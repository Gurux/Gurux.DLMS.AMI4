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

using Gurux.DLMS.AMI.Client.Rest;
using Gurux.DLMS.AMI.Client.Shared;
using Gurux.DLMS.AMI.Server.Module;
using Gurux.DLMS.AMI.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Gurux.DLMS.AMI.Server.Controllers;

/// <summary>Lets authorized administrators review and approve module-declared anonymous routes.</summary>
/// <param name="runtime">Runtime supplying current declarations and generation-checked durable approvals.</param>
[ApiController]
[Route("api/Module/AnonymousEndpoints")]
[Authorize(Roles = GXRoles.Admin, Policy = GXModulePolicies.Edit)]
public sealed class ModuleAnonymousAccessController(GXModuleRuntime runtime) : ControllerBase
{
    /// <summary>Returns the active module's anonymous declarations and saved administrator choices.</summary>
    /// <param name="id">Stable identity of the module being reviewed.</param>
    /// <returns>The current declarations, or a conflict when the module is not active.</returns>
    [HttpGet]
    public ActionResult<GXModuleAnonymousEndpoints> Get(string id)
    {
        try
        {
            return runtime.GetAnonymousEndpoints(id);
        }
        catch (InvalidOperationException error)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Message);
        }
    }

    /// <summary>Persists only approved routes declared by the reviewed module generation.</summary>
    /// <param name="request">Module identity, generation and selected anonymous route pairs.</param>
    /// <param name="token">Cancels the durable write.</param>
    /// <returns>The saved choices, a validation error, or a conflict if the module changed during review.</returns>
    [HttpPost]
    public async Task<ActionResult<GXModuleAnonymousEndpoints>> Post(GXModuleAnonymousEndpoints request, CancellationToken token)
    {
        try
        {
            return await runtime.SetAnonymousEndpointsAsync(request, token);
        }
        catch (ArgumentException error)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: error.Message);
        }
        catch (InvalidOperationException error)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Message);
        }
    }
}