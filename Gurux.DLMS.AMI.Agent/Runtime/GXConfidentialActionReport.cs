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

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Carries only claim identity and safe evidence, never the method parameter.</summary>
internal sealed class GXConfidentialActionReport
{

    /// <summary>AMI task allocation being acknowledged.</summary>
    public GXConfidentialActionClaim Claim { get; set; } = new();

    /// <summary>Whether the compare attribute matched the method parameter in constant time.</summary>
    public bool ParameterMatched { get; set; }

    /// <summary>Non-sensitive attribute values encoded using Gurux DLMS XML.</summary>
    public Dictionary<int, string> Values { get; set; } = [];

    /// <summary>Whether an exception interrupted execution or verification.</summary>
    public bool CommunicationFailed { get; set; }
}
