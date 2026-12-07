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

using System.ComponentModel.DataAnnotations;
using Gurux.Service.Orm.Common;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Shares an authenticated Agent connection's expiring contracts across AMI server instances.</summary>
internal sealed class GXAgentCapabilityLease : IUnique<string>
{

    /// <summary>Globally unique authenticated connection identifier.</summary>
    [Key] [StringLength(128)] [IsRequired]
    public string Id { get; set; } = string.Empty;

    /// <summary>Agent authorized on the connection.</summary>
    [Index(false)]
    public Guid AgentId { get; set; }

    /// <summary>UTC expiration of the hosting server's live connection registration.</summary>
    public DateTimeOffset RegistrationExpiration { get; set; }

    /// <summary>UTC expiration bounding disconnected server failures.</summary>
    public DateTimeOffset Expiration { get; set; }

    /// <summary>JSON dictionary of generic contract identifiers and exact versions.</summary>
    public string Contracts { get; set; } = "{}";
}
