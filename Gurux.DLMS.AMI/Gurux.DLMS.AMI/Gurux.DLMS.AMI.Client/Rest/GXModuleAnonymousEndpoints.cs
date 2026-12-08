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

namespace Gurux.DLMS.AMI.Client.Rest;

/// <summary>Describes one module generation's public route declarations and administrator approvals.</summary>
public sealed class GXModuleAnonymousEndpoints
{
    /// <summary>Stable module identifier owning every declared and approved route.</summary>
    public string ModuleId { get; set; } = "";
    /// <summary>Runtime generation against which the administrator reviewed the declarations.</summary>
    public string Generation { get; set; } = "";
    /// <summary>Exact HTTP method and absolute route pairs declared anonymous by the current module.</summary>
    public string[] Endpoints { get; set; } = [];
    /// <summary>Declared routes explicitly approved in the host database by an administrator.</summary>
    public string[] ApprovedEndpoints { get; set; } = [];
    /// <summary>Declared routes already allowed by the host configuration and managed outside this dialog.</summary>
    public string[] ConfiguredEndpoints { get; set; } = [];
}