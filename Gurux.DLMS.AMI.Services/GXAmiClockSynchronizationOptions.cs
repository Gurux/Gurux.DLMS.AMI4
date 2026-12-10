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

using System.Text.Json;

namespace Gurux.DLMS.AMI.Services;

/// <summary>Defines nonsecret connection and verification settings for version two clock tasks.</summary>
public sealed class GXAmiClockSynchronizationOptions
{
    /// <summary>Identifies the task execution and receipt contract understood by compatible Agents.</summary>
    public const string ContractId = "dlms.clock.synchronize.v2";

    /// <summary>Gets or sets the authorized connection template used only for this task.</summary>
    public Guid TemplateId { get; set; }

    /// <summary>Gets or sets the maximum absolute clock drift accepted without writing.</summary>
    public TimeSpan Tolerance { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets the explicit meter time zone used to interpret omitted deviation.</summary>
    public string TimeZoneId { get; set; } = "UTC";

    /// <summary>Gets or sets the owner-scoped batch identifier included in its receipt.</summary>
    public Guid BatchId { get; set; }

    /// <summary>Reads and validates immutable task arguments using the envelope's web JSON conventions.</summary>
    /// <param name="arguments">Persisted nonsecret task arguments.</param>
    /// <returns>The validated connection and clock settings.</returns>
    /// <exception cref="ArgumentException">The arguments are absent or contain invalid settings.</exception>
    public static GXAmiClockSynchronizationOptions Read(JsonElement? arguments)
    {
        try
        {
            var value = arguments?.Deserialize<GXAmiClockSynchronizationOptions>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (value == null || value.TemplateId == Guid.Empty || value.BatchId == Guid.Empty
                || value.Tolerance <= TimeSpan.Zero || string.IsNullOrWhiteSpace(value.TimeZoneId) || value.TimeZoneId.Length > 128)
            {
                throw new ArgumentException();
            }
            _ = TimeZoneInfo.FindSystemTimeZoneById(value.TimeZoneId);
            return value;
        }
        catch (Exception error) when (error is JsonException or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ArgumentException("Invalid clock task settings.", nameof(arguments), error);
        }
    }
}
