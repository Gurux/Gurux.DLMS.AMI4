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
namespace Gurux.DLMS.AMI.Services;

/// <summary>Executes durable work with current host-owned user authentication and grants.</summary>
public interface IGXAmiUserExecutionScope
{

    /// <summary>Loads the current principal for an active, unlocked account.</summary>
    /// <param name="owner">Persisted account identifier.</param>
    /// <param name="cancellationToken">Cancels account loading.</param>
    /// <returns>The current principal, or null when the account is unavailable.</returns>
    Task<ClaimsPrincipal?> GetPrincipalAsync(string owner, CancellationToken cancellationToken = default);

    /// <summary>Runs work in an isolated host scope using freshly resolved account grants.</summary>
    /// <param name="owner">Persisted account identifier.</param>
    /// <param name="action">Work receiving isolated services and the current principal.</param>
    /// <param name="cancellationToken">Cancels execution.</param>
    /// <returns>False when the account is unavailable; otherwise true after the work completes.</returns>
    Task<bool> RunAsync(string owner, Func<IServiceProvider, ClaimsPrincipal, Task> action, CancellationToken cancellationToken = default);
}
