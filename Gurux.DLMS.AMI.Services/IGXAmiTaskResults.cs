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

/// <summary>Commits a module result under the task creator's current permissions.</summary>
public interface IGXAmiTaskResults
{
    /// <summary>Validates an Agent claim and atomically persists the module mutation and authoritative receipt.</summary>
    /// <param name="actor">Authenticated Agent account from the module request.</param>
    /// <param name="claim">Exact queue allocation reported by the Agent.</param>
    /// <param name="contractId">Handler identifier expected by this module endpoint.</param>
    /// <param name="action">Validated module mutation returning a nonempty receipt, using the supplied creator-scoped repositories.</param>
    /// <param name="cancellationToken">Cancels authorization or persistence before commit.</param>
    /// <returns>The committed receipt, including the original receipt on acknowledgement retries.</returns>
    /// <exception cref="UnauthorizedAccessException">The claim, Agent membership, contract or original account is no longer valid.</exception>
    Task<string> CommitAsync(ClaimsPrincipal actor, GXAmiTaskClaim claim, string contractId,
        Func<IServiceProvider, CancellationToken, Task<string>> action, CancellationToken cancellationToken = default);
}
