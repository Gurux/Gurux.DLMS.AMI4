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
using Gurux.DLMS.AMI.Module.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Gurux.DLMS.AMI.Server.Module;

/// <summary>Manages generation-checked administrator approvals for module-declared anonymous endpoints.</summary>
public sealed partial class GXModuleRuntime
{
    /// <summary>Lists explicit method declarations without mandatory authorization metadata.</summary>
    /// <param name="endpoint">Original endpoint published by a module data source.</param>
    /// <returns>Reviewable method and route pairs, or an empty sequence for protected or unbounded routes.</returns>
    private static IEnumerable<string> AnonymousSourceRoutes(Endpoint endpoint)
    {
        if (endpoint is not RouteEndpoint route || string.IsNullOrWhiteSpace(route.RoutePattern.RawText) ||
            endpoint.Metadata.GetMetadata<IAllowAnonymous>() == null ||
            endpoint.Metadata.Any(item => item is IAuthorizeData or AuthorizationPolicy or IAuthorizationRequirementData) ||
            endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is not { HttpMethods.Count: > 0 } methods)
        {
            yield break;
        }
        foreach (var method in methods.HttpMethods)
        {
            yield return method.ToUpperInvariant() + " /" + route.RoutePattern.RawText.TrimStart('/');
        }
    }

    /// <summary>Rechecks approval at dispatch so an old routing snapshot cannot retain revoked access.</summary>
    /// <param name="id">Active module identity.</param>
    /// <param name="endpoint">Original declaration from the active data source.</param>
    /// <param name="method">HTTP method being dispatched.</param>
    /// <returns>True when the module and host both allow this method without signing in.</returns>
    private bool SourceAllowsAnonymous(string id, Endpoint endpoint, string method)
    {
        var prefix = method.ToUpperInvariant() + " ";
        return AnonymousSourceRoutes(endpoint).Any(key => key.StartsWith(prefix, StringComparison.Ordinal) &&
            (_anonymousAccess?.IsApproved(id, key) == true || configuration.GetSection("Modules:AnonymousEndpoints")
                .GetChildren().Any(item => string.Equals(item.Value, key, StringComparison.Ordinal))));
    }

    /// <summary>Reads the active generation's anonymous declarations and effective host approval sources.</summary>
    /// <param name="moduleId">Stable identity of the active module to review.</param>
    /// <returns>A detached snapshot suitable for administrator review and generation-checked approval.</returns>
    /// <exception cref="InvalidOperationException">The module has no active generation to review.</exception>
    public GXModuleAnonymousEndpoints GetAnonymousEndpoints(string moduleId)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(moduleId, out var entry) || entry.State != AmiModuleState.Active)
            {
                throw new InvalidOperationException(Properties.Resources.ModuleAnonymousModuleNotActive);
            }
            var endpoints = entry.Endpoints.Where(endpoint => endpoint.IsAnonymous && endpoint.Policies.Count == 0)
                .SelectMany(endpoint => endpoint.Methods.Select(method => method.ToUpperInvariant() + " /api/modules/" + entry.Manifest.Id + "/" + endpoint.Pattern.Trim('/')))
                .Concat(entry.OwnedEndpoints.Values.SelectMany(AnonymousSourceRoutes))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var configured = configuration.GetSection("Modules:AnonymousEndpoints").GetChildren().Select(item => item.Value).ToHashSet(StringComparer.Ordinal);
            return new GXModuleAnonymousEndpoints
            {
                ModuleId = entry.Manifest.Id, Generation = entry.Generation, Endpoints = endpoints,
                ApprovedEndpoints = [.. endpoints.Where(endpoint => _anonymousAccess?.IsApproved(entry.Manifest.Id, endpoint) == true)],
                ConfiguredEndpoints = [.. endpoints.Where(configured.Contains)]
            };
        }
    }

    /// <summary>Approves only reviewed declarations from the same active generation and refreshes route metadata immediately.</summary>
    /// <param name="request">Module identity, reviewed generation and selected exact method/route pairs.</param>
    /// <param name="token">Cancels the synchronization wait or durable write.</param>
    /// <returns>A current snapshot after the administrator's approvals have been saved.</returns>
    /// <exception cref="ArgumentException">The selection contains a route not declared anonymous by this module.</exception>
    /// <exception cref="InvalidOperationException">The module changed since review or approval storage is unavailable.</exception>
    public async Task<GXModuleAnonymousEndpoints> SetAnonymousEndpointsAsync(GXModuleAnonymousEndpoints request, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ModuleId);
        var gate = _gates.GetOrAdd(request.ModuleId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(token);
        GXModuleAnonymousEndpoints result;
        try
        {
            var current = GetAnonymousEndpoints(request.ModuleId);
            if (request.Generation != current.Generation)
            {
                throw new InvalidOperationException(Properties.Resources.ModuleAnonymousEndpointsChanged);
            }
            if (request.ApprovedEndpoints == null || request.ApprovedEndpoints.Any(endpoint => !current.Endpoints.Contains(endpoint, StringComparer.Ordinal)))
            {
                throw new ArgumentException(Properties.Resources.ModuleAnonymousEndpointNotDeclared, nameof(request));
            }
            if (_anonymousAccess == null)
            {
                throw new InvalidOperationException(Properties.Resources.ModuleAnonymousEndpointsChanged);
            }
            var approved = current.Endpoints.Intersect(request.ApprovedEndpoints, StringComparer.Ordinal).ToArray();
            await _anonymousAccess.SetReviewedAsync(current.ModuleId, approved, token);
            result = GetAnonymousEndpoints(request.ModuleId);
        }
        finally
        {
            gate.Release();
        }
        NotifyChanged();
        return result;
    }

    /// <summary>Removes host-owned approvals when the module is uninstalled, including retained catalog entries.</summary>
    /// <param name="moduleId">Stable identity whose durable approvals must be revoked.</param>
    /// <param name="token">Cancels the synchronization wait or durable write.</param>
    /// <returns>A task completing after the module no longer has database-backed route approvals.</returns>
    public async Task RevokeAnonymousEndpointsAsync(string moduleId, CancellationToken token = default)
    {
        if (_anonymousAccess == null)
        {
            return;
        }
        var gate = _gates.GetOrAdd(moduleId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(token);
        try
        {
            await _anonymousAccess.SetAsync(moduleId, [], token);
        }
        finally
        {
            gate.Release();
        }
        NotifyChanged();
    }
}
