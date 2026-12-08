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

using Gurux.DLMS.AMI.Shared.DTOs.Menu;

namespace Gurux.DLMS.AMI.Client.Internal;

/// <summary>A menu representation changed or was cleared after an identity change.</summary>
public sealed class GXMenuChangedEventArgs : EventArgs
{
    /// <summary>Stable name identifying the menu being replaced or removed.</summary>
    public required string Name { get; init; }

    /// <summary>Authorized replacement snapshot, or null when the displayed menu must be removed.</summary>
    public GXMenu? Menu { get; init; }
}