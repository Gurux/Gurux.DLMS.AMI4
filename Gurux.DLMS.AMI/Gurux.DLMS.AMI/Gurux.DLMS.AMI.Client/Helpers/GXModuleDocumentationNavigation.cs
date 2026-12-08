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

/// <summary>Resolves built-in API documentation views to same-origin server pages opened directly from user navigation.</summary>
public static class GXModuleDocumentationNavigation
{
    /// <summary>Returns the documentation endpoint belonging to a supported module identity.</summary>
    /// <param name="moduleId">Stable identity supplied by an authorized module manifest.</param>
    /// <returns>The same-origin documentation route, or null for a normal module view.</returns>
    public static string? GetModuleUrl(string? moduleId)
    {
        if (string.Equals(moduleId, "Gurux.AMI.Swagger", StringComparison.OrdinalIgnoreCase))
        {
            return "/swagger";
        }
        if (string.Equals(moduleId, "Gurux.AMI.Scalar", StringComparison.OrdinalIgnoreCase))
        {
            return "/scalar";
        }
        return null;
    }

    /// <summary>Resolves saved documentation extension links without changing unrelated or external navigation.</summary>
    /// <param name="url">Saved relative extension URL, optionally containing a read action, query or fragment.</param>
    /// <returns>The direct documentation route, or null when the original URL must be used.</returns>
    public static string? GetNavigationUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }
        string path = url.Split('?', '#')[0];
        if (path.Contains(':'))
        {
            return null;
        }
        var segments = path.Trim('/').Split('/');
        if (!segments[0].Equals("Extension", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (segments.Length == 2)
        {
            return GetModuleUrl(Uri.UnescapeDataString(segments[1]));
        }
        if (segments.Length == 3 && (segments[1].Equals("Read", StringComparison.OrdinalIgnoreCase) || segments[1].Equals("View", StringComparison.OrdinalIgnoreCase)))
        {
            return GetModuleUrl(Uri.UnescapeDataString(segments[2]));
        }
        return null;
    }
}
