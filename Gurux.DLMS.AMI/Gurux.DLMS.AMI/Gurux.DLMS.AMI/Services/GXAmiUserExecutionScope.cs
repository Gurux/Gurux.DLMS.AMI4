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
using Gurux.DLMS.AMI.Data;
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Db;
using Gurux.DLMS.AMI.Shared.DTOs.Authentication;
using Gurux.Service.Orm;
using Gurux.DLMS.AMI.Server.Internal;
using Microsoft.AspNetCore.Identity;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Uses the same account manager and claims factory as interactive host authentication.</summary>
/// <param name="services">Host scope factory and authentication services.</param>
internal sealed class GXAmiUserExecutionScope(IServiceProvider services) : IGXAmiUserExecutionScope
{

    /// <inheritdoc/>
    public async Task<ClaimsPrincipal?> GetPrincipalAsync(string owner, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var scope = services.CreateAsyncScope();
        await using var connection = await scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>().GetConnectionAsync(cancellationToken);
        if (await connection.SingleOrDefaultAsync<GXUser>(GXSelectArgs.Select<GXUser>(u => u.Id!,
            u => u.Id == owner && u.Removed == null && u.IsApproved == true), cancellationToken) == null)
        {
            return null;
        }
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var account = await manager.FindByIdAsync(owner);
        if (account == null || !account.IsApproved || account.LockoutEnd > DateTimeOffset.UtcNow)
        {
            return null;
        }
        var principal = await scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>().CreateAsync(account);
        cancellationToken.ThrowIfCancellationRequested();
        return principal.HasClaim("banned", "true") ? null : principal;
    }

    /// <inheritdoc/>
    public async Task<bool> RunAsync(string owner, Func<IServiceProvider, ClaimsPrincipal, Task> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        var principal = await GetPrincipalAsync(owner, cancellationToken);
        if (principal == null)
        {
            return false;
        }
        await services.RunAsUserAsync(principal, local => action(local, principal), cancellationToken);
        return true;
    }
}
