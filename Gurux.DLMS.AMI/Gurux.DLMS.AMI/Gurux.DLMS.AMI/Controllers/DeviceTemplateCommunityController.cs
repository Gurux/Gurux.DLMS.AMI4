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
using Gurux.DLMS.AMI.Client.Rest;
using Gurux.DLMS.AMI.Client.Shared;
using Gurux.DLMS.AMI.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Gurux.DLMS.AMI.Server.Controllers;

/// <summary>Publishes saved device templates using owner-authorized reads.</summary>
/// <param name="community">Durable community publication service.</param>
/// <param name="clients">Creates an anonymous client for the authoritative FLAG directory.</param>
[ApiController, Route("api/DeviceTemplateCommunity"), Authorize]
public sealed class DeviceTemplateCommunityController(GXScriptCommunityService community, IHttpClientFactory clients) : ControllerBase
{
    /// <summary>Finds registered manufacturers by exact name or FLAG identifier for publication.</summary>
    /// <param name="query">Registered manufacturer name or three-letter FLAG identifier.</param>
    /// <param name="token">Cancels the directory lookup when the request ends.</param>
    /// <returns>Registered public identities, or a service-unavailable result when the directory cannot be verified.</returns>
    [HttpGet("Manufacturers"), Authorize(Policy = GXDeviceTemplatePolicies.Add), Authorize(Policy = GXDeviceTemplatePolicies.View)]
    public async Task<ActionResult<GXCommunityManufacturer[]>> Manufacturers([FromQuery] string query, CancellationToken token)
    {
        try
        {
            using var client = clients.CreateClient("ScriptCommunity");
            return await GXCommunityManufacturerLookup.FindAsync(client, query, token);
        }
        catch (Exception error) when (IsDirectoryFailure(error, token))
        {
            return Problem(statusCode: 503, title: Properties.Resources.ResourceManager.GetString("CommunityManufacturerLookupFailed"));
        }
    }

    /// <summary>Exports one saved device template after explicit CC0 publication consent.</summary>
    /// <param name="request">Saved template, registered manufacturer FLAG identifier and public metadata.</param>
    /// <param name="token">Cancels verification and publication when the request ends.</param>
    /// <returns>The submission receipt, or an authorization, validation or directory availability error.</returns>
    [HttpPost("Publish"), Authorize(Policy = GXDeviceTemplatePolicies.Add), Authorize(Policy = GXDeviceTemplatePolicies.View)]
    public async Task<ActionResult<GXScriptCommunitySubmission>> Publish(GXPublishCommunityDeviceTemplate request, CancellationToken token)
    {
        try
        {
            var owner = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new UnauthorizedAccessException();
            if (string.IsNullOrWhiteSpace(request.Manufacturer) || !GXCommunityManufacturerLookup.IsFlagId(request.Manufacturer))
            {
                return Problem(statusCode: 400, title: Properties.Resources.ResourceManager.GetString("CommunityManufacturerRequired"));
            }
            using var client = clients.CreateClient("ScriptCommunity");
            var matches = await GXCommunityManufacturerLookup.FindAsync(client, request.Manufacturer, token);
            if (!matches.Any(manufacturer => manufacturer.FlagId == request.Manufacturer))
            {
                return Problem(statusCode: 400, title: Properties.Resources.ResourceManager.GetString("CommunityManufacturerRequired"));
            }
            return await community.PublishDeviceTemplateAsync(owner, request, token);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException error)
        {
            return Problem(statusCode: 400, title: Properties.Resources.ResourceManager.GetString("InvalidCommunityDeviceTemplate"), detail: error.Message);
        }
        catch (Exception error) when (IsDirectoryFailure(error, token))
        {
            return Problem(statusCode: 503, title: Properties.Resources.ResourceManager.GetString("CommunityManufacturerLookupFailed"));
        }
    }

    /// <summary>Distinguishes directory transport and data failures from caller-requested cancellation.</summary>
    /// <param name="error">Exception raised while contacting or reading the public directory.</param>
    /// <param name="token">Request cancellation token supplied by the caller.</param>
    /// <returns>True when the failure can be reported as a temporary directory outage.</returns>
    private static bool IsDirectoryFailure(Exception error, CancellationToken token) =>
        error is HttpRequestException or JsonException or InvalidDataException ||
        (error is OperationCanceledException && !token.IsCancellationRequested);
}
