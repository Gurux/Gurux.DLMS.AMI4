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

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gurux.DLMS.AMI.Services;

/// <summary>Binds a queued task to a module result endpoint before Agent execution.</summary>
/// <remarks>Store this envelope in task Data. Completion preserves it; task Result is the host-committed receipt.</remarks>
public sealed class GXAmiTaskResultContract
{
    /// <summary>Shared JSON rules for queue envelopes and Agent reports.</summary>
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>Supported envelope format, distinct from legacy task input.</summary>
    public int TaskResultVersion { get; set; } = 1;

    /// <summary>Owning module's stable result-handler identifier.</summary>
    public string Id { get; set; } = "";

    /// <summary>Module whose authenticated endpoint receives the result.</summary>
    public string ModuleId { get; set; } = "";

    /// <summary>Root-relative result route within the owning module's API.</summary>
    public string Endpoint { get; set; } = "";

    /// <summary>Policies rechecked against the task creator before committing or replaying a receipt.</summary>
    public string[] RequiredPolicies { get; set; } = [];

    /// <summary>Optional nonsecret execution configuration interpreted by the Agent contract.</summary>
    public JsonElement? Arguments { get; set; }

    /// <summary>Validates the callback route and creates a queue envelope.</summary>
    /// <returns>Versioned JSON suitable for task Data.</returns>
    /// <exception cref="ArgumentException">The version, handler identifier or module callback route is invalid.</exception>
    public string Serialize()
    {
        if (!IsValid())
        {
            throw new ArgumentException("Invalid task result contract.");
        }
        return JsonSerializer.Serialize(this, _json);
    }

    /// <summary>Recognizes validated envelopes without interpreting legacy task values as contracts.</summary>
    /// <param name="data">Persisted queue input.</param>
    /// <param name="contract">Receives the validated binding when present.</param>
    /// <returns>Whether a supported, valid binding is present.</returns>
    public static bool TryRead(string? data, [NotNullWhen(true)] out GXAmiTaskResultContract? contract)
    {
        contract = null;
        if (string.IsNullOrWhiteSpace(data) || !data.TrimStart().StartsWith('{'))
        {
            return false;
        }
        try
        {
            var candidate = JsonSerializer.Deserialize<GXAmiTaskResultContract>(data, _json);
            if (candidate?.IsValid() == true)
            {
                contract = candidate;
                return true;
            }
        }
        catch (JsonException)
        {
            // Legacy JSON task input is not a result contract.
        }
        return false;
    }

    /// <summary>Checks exact module route boundaries and excludes encoded or relative path traversal.</summary>
    /// <returns>Whether this envelope can be safely queued and dispatched.</returns>
    private bool IsValid() => RequiredPolicies != null && RequiredPolicies.Length <= 32
        && RequiredPolicies.All(policy => !string.IsNullOrWhiteSpace(policy) && policy.Length <= 128) && TaskResultVersion == 1 && !string.IsNullOrWhiteSpace(Id) && Id.Length <= 200
        && !string.IsNullOrEmpty(ModuleId) && Regex.IsMatch(ModuleId, "^[A-Za-z0-9._-]+$")
        && !string.IsNullOrEmpty(Endpoint) && Endpoint.StartsWith("/api/modules/" + ModuleId + "/", StringComparison.Ordinal)
        && Regex.IsMatch(Endpoint, "^/[A-Za-z0-9._/-]+$") && !Endpoint.Contains("..", StringComparison.Ordinal)
        && !Endpoint.Contains("//", StringComparison.Ordinal);
}
