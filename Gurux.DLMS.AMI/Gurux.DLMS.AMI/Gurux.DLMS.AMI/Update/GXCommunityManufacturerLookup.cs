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

using System.Net;
using System.Net.Http.Json;
using Gurux.DLMS.AMI.Client.Rest;

namespace Gurux.DLMS.AMI.Update;

/// <summary>Resolves manufacturer names and identifiers against the public Gurux FLAG directory.</summary>
public static class GXCommunityManufacturerLookup
{
    /// <summary>Authoritative endpoint for public manufacturer lookups.</summary>
    private const string LookupUrl = "https://ami.gurux.fi/api/modules/Gurux.DLMS.AMI.Flag/manufacturers/lookup";

    /// <summary>Looks up a registered name or FLAG identifier without transmitting local authentication.</summary>
    /// <param name="client">Anonymous HTTP client used to contact the fixed directory endpoint.</param>
    /// <param name="query">Exact registered manufacturer name or three-letter FLAG identifier.</param>
    /// <param name="cancellationToken">Cancels the directory request.</param>
    /// <returns>Matching public identities, or an empty array when the directory has no match.</returns>
    /// <exception cref="HttpRequestException">The directory returns an unsuccessful response other than not found.</exception>
    /// <exception cref="InvalidDataException">The directory response contains an invalid identity.</exception>
    /// <exception cref="OperationCanceledException">The request is cancelled or times out.</exception>
    public static async Task<GXCommunityManufacturer[]> FindAsync(HttpClient client, string query, CancellationToken cancellationToken)
    {
        query = query.Trim();
        if (query.Length == 0 || query.Length > 80)
        {
            return [];
        }
        bool isFlag = IsFlagId(query.ToUpperInvariant());
        string parameter = isFlag ? "flagId=" + query.ToUpperInvariant() : "name=" + Uri.EscapeDataString(query);
        using var response = await client.GetAsync(LookupUrl + "?" + parameter, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            if (isFlag)
            {
                using var byName = await client.GetAsync(LookupUrl + "?name=" + Uri.EscapeDataString(query), cancellationToken);
                return await ReadAsync(byName, query, cancellationToken);
            }
            return [];
        }
        return await ReadAsync(response, query, cancellationToken);
    }

    /// <summary>Checks the public directory's three-uppercase-letter FLAG identifier format.</summary>
    /// <param name="value">Identifier to check.</param>
    /// <returns>True when the identifier contains exactly three ASCII uppercase letters.</returns>
    public static bool IsFlagId(string value) => value.Length == 3 && value.All(character => character is >= 'A' and <= 'Z');

    /// <summary>Validates returned identities before exposing them to a publication request.</summary>
    /// <param name="response">Directory HTTP response.</param>
    /// <param name="query">Name or identifier that must match each returned identity.</param>
    /// <param name="cancellationToken">Cancels reading the response.</param>
    /// <returns>Validated public identities or an empty array for a missing entry.</returns>
    /// <exception cref="HttpRequestException">The response reports a directory failure.</exception>
    /// <exception cref="InvalidDataException">The response does not match the requested manufacturer.</exception>
    private static async Task<GXCommunityManufacturer[]> ReadAsync(HttpResponseMessage response, string query, CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }
        response.EnsureSuccessStatusCode();
        var matches = await response.Content.ReadFromJsonAsync<GXCommunityManufacturer[]>(cancellationToken) ?? [];
        foreach (var manufacturer in matches)
        {
            if (manufacturer == null || string.IsNullOrWhiteSpace(manufacturer.FlagId) || string.IsNullOrWhiteSpace(manufacturer.Name))
            {
                throw new InvalidDataException("Invalid FLAG directory identity.");
            }
            manufacturer.FlagId = manufacturer.FlagId.Trim().ToUpperInvariant();
            if (!IsFlagId(manufacturer.FlagId) ||
                !(string.Equals(query, manufacturer.FlagId, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(query, manufacturer.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException("FLAG directory identity does not match the query.");
            }
        }
        return matches;
    }
}
