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

using Gurux.DLMS.AMI.Client.Shared.Enums;
using Gurux.DLMS.AMI.Shared;
using Gurux.DLMS.AMI.Shared.DTOs.Enums;
using Gurux.DLMS.AMI.Shared.DTOs.Module;

namespace Gurux.DLMS.AMI.Client.Shared;

/// <summary>Shares installation and update classification between catalog filtering and module actions.</summary>
public static class GXModuleInstallation
{
    /// <summary>Determines whether an installed catalog module has a newer eligible release.</summary>
    /// <param name="module">Module whose installed release is checked.</param>
    /// <param name="availableVersion">Installable catalog release in the selected channel.</param>
    /// <returns>True when both versions are valid and the catalog release is strictly newer.</returns>
    public static bool HasNewerRelease(GXModule? module, string? availableVersion) => module != null &&
        (module.Status.GetValueOrDefault() & ModuleStatus.Installed) != 0 &&
        (module.Status.GetValueOrDefault() & ModuleStatus.CustomBuild) == 0 &&
        GXReleaseVersionComparer.TryNormalize(module.ReleaseVersion ?? module.Version, out var installed) &&
        GXReleaseVersionComparer.TryNormalize(availableVersion, out var available) &&
        GXReleaseVersionComparer.Instance.Compare(available, installed) > 0;

    /// <summary>Tests the requested installation choice after catalog release selection.</summary>
    /// <param name="module">Authorized module record to classify.</param>
    /// <param name="availableVersion">Installable catalog release in the selected channel.</param>
    /// <param name="installation">Installation choice requested by the modules page.</param>
    /// <returns>True when the module matches the choice; unknown choices match no modules.</returns>
    public static bool Matches(GXModule module, string? availableVersion, ModuleInstallationFilter installation)
    {
        var status = module.Status.GetValueOrDefault();
        bool customBuild = (status & ModuleStatus.CustomBuild) != 0;
        bool installed = (status & ModuleStatus.Installed) != 0;
        return installation switch
        {
            ModuleInstallationFilter.All => true,
            ModuleInstallationFilter.Installed => installed && !customBuild,
            ModuleInstallationFilter.Installable => module.Status.HasValue && !installed && !customBuild,
            ModuleInstallationFilter.CustomBuild => customBuild,
            ModuleInstallationFilter.UpdateAvailable => HasNewerRelease(module, availableVersion),
            _ => false
        };
    }
}
