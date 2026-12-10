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
using System.Text.Json.Serialization;
namespace Gurux.DLMS.AMI.Update;

/// <summary>Reads standard update-cache dates and repairs the escaped offset sign left by older ORM writes.</summary>
/// <remarks>Only a literal Unicode escape for the plus sign is repaired. The resulting value must still satisfy the standard JSON DateTimeOffset format.</remarks>
internal sealed class GXLegacyUpdateDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{

    /// <inheritdoc/>
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            if (reader.TryGetDateTimeOffset(out var value))
            {
                return value;
            }
            string? text = reader.GetString();
            if (text is { Length: <= 128 } && text.Contains(@"\u002B", StringComparison.OrdinalIgnoreCase))
            {
                string corrected = text.Replace(@"\u002B", "+", StringComparison.OrdinalIgnoreCase);
                using var document = JsonDocument.Parse(JsonSerializer.Serialize(corrected));
                if (document.RootElement.TryGetDateTimeOffset(out value))
                {
                    return value;
                }
            }
        }
        throw new JsonException();
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value);
    }
}
