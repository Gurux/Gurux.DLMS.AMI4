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

using System.Security.Cryptography;
using System.Text;

namespace Gurux.DLMS.AMI.Services
{
    /// <summary>
    /// Computes deterministic module operation keys and request fingerprints.
    /// </summary>
    public static class GXModuleStorage
    {
        /// <summary>
        /// Derives an unambiguous bounded key without including owner identity in retry scope.
        /// </summary>
        /// <param name="moduleId">Owning module identifier.</param>
        /// <param name="kind">Module-defined operation kind.</param>
        /// <param name="operationId">Caller-supplied retry identifier.</param>
        /// <returns>A SHA-256 storage key scoped to the module and operation kind.</returns>
        public static string GetOperationId(string moduleId, string kind, string operationId)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                System.Text.Json.JsonSerializer.Serialize(new[] { moduleId, kind, operationId }))));
        }

        /// <summary>
        /// Computes a bounded fingerprint from a module's canonical request representation.
        /// </summary>
        /// <param name="request">Canonical nonsecret request.</param>
        /// <returns>The request's SHA-256 fingerprint.</returns>
        public static string Fingerprint(string request)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request)));
        }
    }
}