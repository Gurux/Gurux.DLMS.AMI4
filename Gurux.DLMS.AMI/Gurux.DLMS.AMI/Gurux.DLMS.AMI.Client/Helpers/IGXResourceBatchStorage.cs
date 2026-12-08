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

namespace Gurux.DLMS.AMI.Client.Helpers;

/// <summary>Reads and writes related browser resource values in a single persistence operation.</summary>
public interface IGXResourceBatchStorage
{
    /// <summary>Reads the requested keys from one resource group.</summary>
    /// <param name="group">Host-specific resource cache group.</param>
    /// <param name="keys">Distinct resource keys to retrieve.</param>
    /// <returns>Requested keys mapped to their stored values, including null for missing keys.</returns>
    Task<IReadOnlyDictionary<string, string?>> ReadValuesAsync(string group, IEnumerable<string> keys);

    /// <summary>Writes resource values from one group using a single persistence transaction.</summary>
    /// <param name="group">Host-specific resource cache group.</param>
    /// <param name="values">Resource keys and their replacement values; null removes a stored value.</param>
    /// <returns>A task completing after the group update has been attempted.</returns>
    Task WriteValuesAsync(string group, IReadOnlyDictionary<string, string?> values);
}