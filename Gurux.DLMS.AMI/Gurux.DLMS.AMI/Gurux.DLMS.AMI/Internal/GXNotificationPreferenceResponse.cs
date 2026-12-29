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
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Gurux.DLMS.AMI.Server.Internal;

/// <summary>Validates a private notification preference snapshot against the caller's authorized values.</summary>
internal static class GXNotificationPreferenceResponse
{
    /// <summary>Includes the data in the version so deletions and changes with identical timestamps invalidate the cache.</summary>
    /// <typeparam name="T">Compact preference payload returned when the version changes.</typeparam>
    /// <param name="context">HTTP context of the authenticated preference request.</param>
    /// <param name="lastChanged">Most recent creation or update time among the visible settings.</param>
    /// <param name="value">Current settings after applying the user's access policies.</param>
    /// <returns>A 304 response for a matching version or the current preference values.</returns>
    internal static IActionResult Create<T>(HttpContext context, DateTimeOffset? lastChanged, T value)
    {
        var version = JsonSerializer.SerializeToUtf8Bytes(new { LastChanged = lastChanged, Value = value });
        var tag = "\"" + Convert.ToHexString(SHA256.HashData(version)) + "\"";
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.ETag = tag;
        if (context.Request.Headers.IfNoneMatch.Contains(tag))
        {
            return new StatusCodeResult(StatusCodes.Status304NotModified);
        }
        return new OkObjectResult(value);
    }
}