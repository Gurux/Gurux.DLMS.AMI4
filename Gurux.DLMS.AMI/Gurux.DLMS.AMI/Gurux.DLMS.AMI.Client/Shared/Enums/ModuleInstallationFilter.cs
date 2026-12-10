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

namespace Gurux.DLMS.AMI.Client.Shared.Enums;

/// <summary>Restricts catalog modules by installation state or availability of a newer release.</summary>
public enum ModuleInstallationFilter
{
    /// <summary>Includes all modules visible in the selected release channel.</summary>
    All,
    /// <summary>Includes installed catalog modules, including those with an available update.</summary>
    Installed,
    /// <summary>Includes catalog modules that are not installed or supplied as custom builds.</summary>
    Installable,
    /// <summary>Includes modules supplied as custom builds, regardless of other installation flags.</summary>
    CustomBuild,
    /// <summary>Includes installed catalog modules with a strictly newer installable release.</summary>
    UpdateAvailable
}
