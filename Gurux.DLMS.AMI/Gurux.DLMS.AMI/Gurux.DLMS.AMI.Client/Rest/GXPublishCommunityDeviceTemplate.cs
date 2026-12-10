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

/// <summary>Selects a saved device template and its public profile metadata.</summary>
public sealed class GXPublishCommunityDeviceTemplate
{
    /// <summary>Gets or sets the saved device template to export.</summary>
    public Guid Id { get; set; }
    /// <summary>Gets or sets the directory-confirmed manufacturer FLAG identifier.</summary>
    public string Manufacturer { get; set; } = "";
    /// <summary>Gets or sets the public meter model name.</summary>
    public string Model { get; set; } = "";
    /// <summary>Gets or sets optional public firmware variant information.</summary>
    public string Firmware { get; set; } = "";
    /// <summary>Gets or sets the public description of the reusable device profile.</summary>
    public string Description { get; set; } = "";
    /// <summary>Gets or sets the zero-based saved communication profile to export.</summary>
    public int ProfileIndex { get; set; }
    /// <summary>Gets or sets whether the user explicitly consents to community publication under CC0.</summary>
    public bool AcceptPublication { get; set; }
}
