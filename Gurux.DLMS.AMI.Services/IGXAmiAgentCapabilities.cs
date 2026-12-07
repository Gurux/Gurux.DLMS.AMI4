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

namespace Gurux.DLMS.AMI.Services;

/// <summary>Queries currently registered Agent execution contracts using expiring connection-bound leases.</summary>
public interface IGXAmiAgentCapabilities
{

    /// <summary>Checks an exact Agent contract against its active registration.</summary>
    /// <param name="agentId">Target Agent identity.</param>
    /// <param name="contract">Generic execution contract identifier.</param>
    /// <param name="version">Required protocol version.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True only for an active compatible registration.</returns>
    Task<bool> SupportsAsync(Guid agentId, string contract, int version, CancellationToken cancellationToken = default);

    /// <summary>Checks all configured Agent routes for a device before queue submission.</summary>
    /// <param name="deviceId">Device to route.</param>
    /// <param name="contract">Generic execution contract identifier.</param>
    /// <param name="version">Required protocol version.</param>
    /// <param name="cancellationToken">Cancels route loading.</param>
    /// <returns>True when a route exists and every possible target supports the contract.</returns>
    Task<bool> SupportsDeviceAsync(Guid deviceId, string contract, int version, CancellationToken cancellationToken = default);
}
