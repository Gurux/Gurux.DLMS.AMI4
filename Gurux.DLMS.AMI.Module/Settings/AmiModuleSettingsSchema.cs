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
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gurux.DLMS.AMI.Module;

/// <summary>Opt-in settings schema owned by a single module generation.</summary>
/// <remarks>The host reserves $schemaVersion, $state and $resources. Missing version metadata means legacy version zero.
/// Migrations run from N to N+1 before validation and must not perform external writes.</remarks>
public abstract class AmiModuleSettingsSchema
{
    /// <summary>Reserved JSON property containing the settings schema version.</summary>
    public const string VersionKey = "$schemaVersion";
    /// <summary>Current settings schema version.</summary>
    public abstract int Version { get; }
    /// <summary>Migrates and validates settings without modifying the input or external state.</summary>
    /// <param name="settings">Serialized configuration, including any host metadata.</param>
    /// <returns>Validated configuration with current version metadata.</returns>
    public abstract string Normalize(string? settings);
}
