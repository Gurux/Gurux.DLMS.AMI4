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

using Gurux.DLMS.AMI.Module.Enums;

using Gurux.DLMS.AMI.Shared.DTOs.Module;
using Gurux.DLMS.AMI.Module;

namespace Gurux.DLMS.AMI.Client;

/// <summary>Serializable runtime metadata, containing no plugin Type or delegate references.</summary>
/// <param name="Id">Stable module identity used for runtime lookup and navigation.</param>
/// <param name="Name">Display name supplied by the module.</param>
/// <param name="Version">Installed package version advertised by the runtime.</param>
/// <param name="ContentId">Content identity used to invalidate cached module assets.</param>
/// <param name="State">Current runtime lifecycle state.</param>
/// <param name="Assemblies">Assembly assets required by the module's client components.</param>
public sealed record AmiModuleManifest(string Id, string Name, string Version, string ContentId,
    AmiModuleState State, IReadOnlyList<string> Assemblies)
{
    /// <summary>The saved deployment choice projected by the runtime host.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Module icon rendered consistently in the extension and module lists.</summary>
    public string? Icon { get; init; }

    /// <summary>Whether the module supports scheduled execution, independently of any settings view.</summary>
    public bool CanSchedule { get; init; }

    /// <summary>Assembly compatibility version used when resolving module dependencies.</summary>
    public string CompatibilityVersion { get; init; } = "";
    /// <summary>Runtime failure description, or null when no failure has been recorded.</summary>
    public string? Error
    {
        get; init;
    }
    /// <summary>Dependency requirements declared by the installed module.</summary>
    public IReadOnlyList<AmiModuleDependency> Dependencies { get; init; } = [];
    /// <summary>Module identities selected by the runtime to satisfy dependencies.</summary>
    public IReadOnlyList<string> ResolvedDependencyModuleIds { get; init; } = [];
    /// <summary>Registered UI views visible to the requesting user.</summary>
    public IReadOnlyList<AmiModuleView> Views { get; init; } = [];
    /// <summary>Registered pages visible to the requesting user.</summary>
    public IReadOnlyList<AmiModulePage> Pages { get; init; } = [];
}

