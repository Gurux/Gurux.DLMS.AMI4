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
using Gurux.DLMS.AMI.Server.Module;
using Gurux.DLMS.AMI.Shared;
using Gurux.DLMS.AMI.Shared.DIs;
using Gurux.DLMS.AMI.Update;
using Gurux.Updater.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Gurux.DLMS.AMI.Server.Repository;

/// <summary>Starts a forced catalog refresh and one complete update batch for accessible installed modules.</summary>
/// <param name="repository">Module repository scoped to the current authenticated principal.</param>
/// <param name="modules">Live-update service preserving module choices and predecessor recovery.</param>
/// <param name="catalog">Client retrieving fresh public release metadata.</param>
/// <param name="synchronizer">Synchronizes release metadata and host compatibility into local storage.</param>
/// <param name="clients">Creates the configured module archive HTTP client.</param>
/// <param name="logger">Records failures without exposing internal stack traces in the response.</param>
[ApiController]
[Route("api/Module")]
public sealed class ModuleUpdatesController(IModuleRepository repository, IGXModuleService modules,
    GXCatalogClient catalog, GXCatalogSynchronizer synchronizer, IHttpClientFactory clients, ILogger<ModuleUpdatesController> logger) : ControllerBase
{
    /// <summary>Refreshes available versions and requests updates for all accessible installed catalog modules.</summary>
    /// <param name="includePrereleases">Whether the selected page channel permits prerelease updates.</param>
    /// <param name="cancellationToken">Cancels catalog discovery, archive downloads and preparation.</param>
    /// <returns>The number of installed modules selected for update, or a failure response before a complete batch can be prepared.</returns>
    [HttpPost("UpdateInstalled")]
    [Authorize(Policy = GXModulePolicies.Add)]
    [Authorize(Policy = GXModulePolicies.Edit)]
    public async Task<ActionResult<int>> UpdateInstalled([FromQuery] bool includePrereleases = false, CancellationToken cancellationToken = default)
    {
        using var client = clients.CreateClient("ModulePackages");
        var updater = new GXModuleCatalogUpdater(repository, modules, client,
            async token => await synchronizer.SynchronizeAsync(await catalog.GetAsync(token), CatalogProductType.Module, token));
        try
        {
            return await updater.UpdateInstalledAsync(User, includePrereleases, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException
            and not GXAmiForbiddenException and not GXAmiNotFoundException)
        {
            logger.LogError(error, "Updating installed module packages failed");
            return BadRequest(error.Message);
        }
    }
}
