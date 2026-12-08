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

/// <summary>User-specific menus stored by the client's resource service.</summary>
public interface IAmiMenuStorage
{
    /// <summary>Loads the named menu filtered for the current user's access.</summary>
    /// <param name="name">Stable menu name to retrieve.</param>
    /// <returns>The authorized menu, or null when it is unavailable.</returns>
    Task<GXMenu?> GetMenuAsync(string name);
    /// <summary>Reports a replacement menu snapshot or an immediate identity-related removal.</summary>
    event EventHandler<GXMenuChangedEventArgs>? MenuChanged;

    /// <summary>Defers ordinary menu refreshes while an editor is open, without deferring access checks or identity changes.</summary>
    /// <returns>A scope that refreshes pending menus when the last editor closes, or null when deferral is unsupported.</returns>
    IAsyncDisposable? DeferMenuUpdates() => null;
}
