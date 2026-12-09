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

using Microsoft.AspNetCore.SignalR.Client;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Publishes connection-bound runtime execution contracts to the host.</summary>
public partial class GXAgentWorker
{

    /// <summary>Worker-lifetime capability renewal loop.</summary>
    private Task? _capabilityRenewalTask;

    /// <summary>Renews connection contracts periodically until worker shutdown.</summary>
    /// <returns>Completes when worker cancellation ends the renewal lifetime.</returns>
    private async Task RenewCapabilitiesLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(_cancellationToken))
            {
                try { await RenewConfidentialCapabilityAsync(); }
                catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested) { return; }
                catch (Exception) { /* An unacknowledged lease expires and confidential work remains blocked. */ }
            }
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested) { }
    }


    /// <summary>Renews the confidential protocol lease while the worker is registered.</summary>
    /// <returns>Completes after the host acknowledges the active execution contract.</returns>
    private async Task RenewConfidentialCapabilityAsync()
    {
        if (_hubConnection?.State == HubConnectionState.Connected)
        {
            await _hubConnection.InvokeAsync("RegisterCapabilities", RuntimeOptions.Id,
                new Dictionary<string, int> { ["ConfidentialAction"] = 1, ["dlms.association-view.refresh"] = 2, ["dlms.clock.synchronize"] = 1 }, _cancellationToken);
        }
    }
}
