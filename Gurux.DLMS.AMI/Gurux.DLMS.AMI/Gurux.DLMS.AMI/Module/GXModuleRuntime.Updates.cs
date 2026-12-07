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

using System.Collections.Generic;

namespace Gurux.DLMS.AMI.Server.Module;

/// <summary>Coordinates module generations, dependency availability, event delivery, and lifecycle operations.</summary>
public sealed partial class GXModuleRuntime
{
    /// <summary>Detects whether this execution context holds an invocation lease on a module selected for replacement.</summary>
    /// <param name="ids">Modules that must drain before their packages can be replaced.</param>
    /// <returns>Completion of selected enclosing invocation leases, or null when none are held by this execution context.</returns>
    internal Task? GetCurrentInvocationCompletion(IEnumerable<string> ids)
    {
        var selected = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var completions = new List<Task>();
        for (var invocation = _current.Value; invocation != null; invocation = invocation.Parent)
        {
            if (selected.Contains(invocation.Entry.Manifest.Id))
            {
                completions.Add(invocation.Completed.Task);
            }
        }
        return completions.Count == 0 ? null : Task.WhenAll(completions);
    }
}
