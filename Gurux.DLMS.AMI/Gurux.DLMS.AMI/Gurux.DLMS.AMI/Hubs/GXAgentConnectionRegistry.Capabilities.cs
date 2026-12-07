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

namespace Gurux.DLMS.AMI.Hubs;

/// <summary>Maintains short-lived execution contracts bound to authenticated live connections.</summary>
internal sealed partial class GXAgentConnectionRegistry
{

    /// <summary>Connection-scoped contract versions and expiration timestamps.</summary>
    private readonly Dictionary<string, (DateTimeOffset Expiration, Dictionary<string, int> Contracts)> _leases = [];

    /// <summary>Snapshots live connection identifiers for shared registration heartbeats.</summary>
    /// <param name="cancellationToken">Cancels registry access.</param>
    /// <returns>A detached map of locally registered connections.</returns>
    internal async Task<Dictionary<string, Guid>> SnapshotAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return new Dictionary<string, Guid>(_connections); }
        finally { _gate.Release(); }
    }

    /// <summary>Renews contracts only for the Agent registered on this connection.</summary>
    /// <param name="connectionId">Authenticated SignalR connection.</param>
    /// <param name="agentId">Registered Agent identifier.</param>
    /// <param name="contracts">Supported protocol versions.</param>
    /// <returns>Completes after recording the bounded lease.</returns>
    internal async Task RenewCapabilitiesAsync(string connectionId, Guid agentId, Dictionary<string, int> contracts)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_connections.TryGetValue(connectionId, out var registered) || registered != agentId || contracts.Count > 32)
            {
                throw new InvalidOperationException("Agent capability registration is not authorized.");
            }
            _leases[connectionId] = (DateTimeOffset.UtcNow.AddMinutes(2), new Dictionary<string, int>(contracts, StringComparer.Ordinal));
        }
        finally { _gate.Release(); }
    }

    /// <summary>Queries an unexpired contract for an Agent's currently live connection.</summary>
    /// <param name="agentId">Registered Agent identifier.</param>
    /// <param name="contract">Required protocol identifier.</param>
    /// <param name="version">Exact supported protocol version.</param>
    /// <param name="cancellationToken">Cancels waiting for the registry.</param>
    /// <returns>True for an active matching capability lease.</returns>
    internal async Task<bool> SupportsAsync(Guid agentId, string contract, int version, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _connections.Any(pair => pair.Value == agentId && _leases.TryGetValue(pair.Key, out var lease) &&
                lease.Expiration > DateTimeOffset.UtcNow && lease.Contracts.TryGetValue(contract, out var supported) && supported == version);
        }
        finally { _gate.Release(); }
    }
}
