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

using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Gurux.DLMS.AMI.Update;

/// <summary>Represents a definite profile submission rejection using only recognized public validation messages.</summary>
internal sealed class GXCommunityProfileRejection : HttpRequestException
{
    /// <summary>Canonical receiver messages that do not contain source, credentials or submitted values.</summary>
    private static readonly HashSet<string> _publicMessages = new(StringComparer.Ordinal)
    {
        "Public distribution under CC0 must be accepted.",
        "Description must be at most 1000 characters.",
        "GXC must contain at most 2 MiB of XML.",
        "GXC XML is too deeply nested or contains too many nodes.",
        "Invalid GXC XML. DTDs and external entities are forbidden.",
        "Submit a GXC containing exactly one device.",
        "Authentication must match the GXC device.",
        "Interface must match the GXC device.",
        "GXC must contain between 1 and 4096 COSEM objects.",
        "Invalid or duplicate COSEM object identity.",
        "Invalid object version, address, scaler or unit.",
        "Invalid or duplicate attribute/method index.",
        "Invalid compact object access rights.",
        "The GXC file cannot be imported and serialized as a GXDeviceTemplate.",
        "Manufacturer must be a safe name of 1–80 characters without path separators.",
        "Model must be a safe name of 1–80 characters without path separators.",
        "Firmware must be a safe name of 1–80 characters without path separators.",
        "Invalid Interface. Use the exact Gurux enum name.",
        "Invalid Authentication. Use the exact Gurux enum name.",
        "Invalid Priority. Use the exact Gurux enum name.",
        "Invalid ServiceClass. Use the exact Gurux enum name.",
        "Invalid attribute/method metadata.",
        "Invalid attribute/method metadata value.",
        "Invalid access or data type value.",
        "Unknown access or data type value.",
        "Use application/json.",
        "A request body is required.",
        "Invalid JSON request."
    };

    /// <summary>Builds a bounded, localized failure message for a rejected submission.</summary>
    /// <param name="reason">A recognized public validation message, or null for a generic rejection.</param>
    private GXCommunityProfileRejection(string? reason)
        : base(FormatMessage(reason), null, HttpStatusCode.BadRequest)
    {
    }

    /// <summary>Reads a bounded receiver error and excludes every unknown response string from persisted notifications.</summary>
    /// <param name="response">Definite HTTP 400 response from the device-profile submission endpoint.</param>
    /// <param name="token">Cancels bounded response reading.</param>
    /// <param name="callerToken">Distinguishes explicit caller cancellation from the optional body's internal timeout.</param>
    /// <returns>A rejection carrying a safe reason or the generic HTTP 400 explanation.</returns>
    internal static async Task<GXCommunityProfileRejection> ReadAsync(HttpResponseMessage response, CancellationToken token, CancellationToken callerToken)
    {
        string? reason = null;
        var contentType = response.Content.Headers.TryGetValues("Content-Type", out var values) ? values.FirstOrDefault()?.Split(';')[0].Trim() : null;
        if (string.Equals(contentType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var stream = await response.Content.ReadAsStreamAsync(token);
                var buffer = new byte[4097];
                int length = 0;
                while (length < buffer.Length)
                {
                    var count = await stream.ReadAsync(buffer.AsMemory(length), token);
                    if (count == 0)
                    {
                        break;
                    }
                    length += count;
                }
                if (length <= 4096)
                {
                    using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
                    if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("error", out var error) &&
                        error.ValueKind == JsonValueKind.String && error.GetString() is string text && _publicMessages.TryGetValue(text, out var canonical))
                    {
                        reason = canonical;
                    }
                }
            }
            catch (Exception error) when (error is JsonException or IOException or HttpRequestException ||
                error is OperationCanceledException && !callerToken.IsCancellationRequested)
            {
                // A definite HTTP rejection remains definite even if its optional reason cannot be read.
            }
        }
        callerToken.ThrowIfCancellationRequested();
        return new GXCommunityProfileRejection(reason);
    }

    /// <summary>Formats the public rejection without including arbitrary receiver text.</summary>
    /// <param name="reason">Canonical public validation message, or null.</param>
    /// <returns>A message shorter than the persistent failure field's 500-character limit.</returns>
    private static string FormatMessage(string? reason)
    {
        var key = reason == null ? "CommunityProfileRejected" : "CommunityProfileRejectedWithReason";
        var format = Properties.Resources.ResourceManager.GetString(key, CultureInfo.CurrentUICulture)!;
        return reason == null ? format : string.Format(CultureInfo.CurrentCulture, format, reason);
    }
}
