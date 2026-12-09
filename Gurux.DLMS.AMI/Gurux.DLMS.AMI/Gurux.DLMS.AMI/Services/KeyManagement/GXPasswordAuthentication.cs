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

using Gurux.DLMS.Enums;
using Gurux.DLMS.AMI.Shared.DTOs.Enums;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Maps password-based DLMS authentication to the protected device-key category used by connection reads.</summary>
public static class GXPasswordAuthentication
{
    /// <summary>Selects LLS or HLS password storage without treating GMAC or ECDSA as password authentication.</summary>
    /// <param name="authentication">Requested DLMS authentication mechanism.</param>
    /// <returns>The password-key category, or null when the mechanism does not use a password.</returns>
    public static KeyManagementType? GetKeyType(Authentication authentication) => authentication switch
    {
        Authentication.Low => KeyManagementType.LLSPassword,
        Authentication.High or Authentication.HighMD5 or Authentication.HighSHA1 or Authentication.HighSHA256 => KeyManagementType.HLSPassword,
        _ => null
    };
}
