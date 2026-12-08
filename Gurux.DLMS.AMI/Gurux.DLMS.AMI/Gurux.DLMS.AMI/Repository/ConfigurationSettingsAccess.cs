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

namespace Gurux.DLMS.AMI.Server.Repository;

/// <summary>Protects privileged module settings across generic configuration API paths.</summary>
internal static class ConfigurationSettingsAccess
{
    /// <summary>Protects privileged settings and requires module route approvals to use their dedicated validation path.</summary>
    /// <param name="user">Principal attempting to change the persisted settings.</param>
    /// <param name="persistedNames">Stored names resolved from the requested identifiers.</param>
    /// <exception cref="UnauthorizedAccessException">A host-owned approval record is selected, or a nonadministrator selects a privileged setting.</exception>
    internal static void EnsureCanEdit(ClaimsPrincipal user, IEnumerable<string?> persistedNames)
    {
        if (persistedNames.Any(name => string.Equals(name,
            Module.GXModuleAnonymousAccessStore.ConfigurationName, StringComparison.Ordinal)))
        {
            throw new UnauthorizedAccessException(Properties.Resources.ModuleAnonymousAccessUseModuleSettings);
        }
        if (!user.IsInRole("admin") && persistedNames.Any(name => string.Equals(name, "geolocation.ip", StringComparison.OrdinalIgnoreCase)))
        {
            throw new UnauthorizedAccessException("Only administrators can edit IP geolocation settings.");
        }
    }
}
