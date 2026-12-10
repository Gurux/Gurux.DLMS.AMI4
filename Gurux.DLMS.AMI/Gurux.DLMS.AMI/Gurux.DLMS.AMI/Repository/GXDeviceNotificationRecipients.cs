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

using Gurux.DLMS.AMI.Shared.DTOs.Device;

namespace Gurux.DLMS.AMI.Server.Repository;

/// <summary>Resolves recipients for newly inserted devices within one unchanged membership snapshot.</summary>
internal static class GXDeviceNotificationRecipients
{
    /// <summary>Looks up recipients without retaining authorization data beyond the current batch.</summary>
    /// <param name="devices">Newly inserted devices with their persisted group assignments.</param>
    /// <param name="resolve">Reads authorized recipients for a representative persisted device.</param>
    /// <returns>Recipient lists indexed by each inserted device identity.</returns>
    internal static async Task<Dictionary<Guid, List<string>>> ResolveCreatedAsync(IEnumerable<GXDevice> devices,
        Func<Guid, Task<List<string>>> resolve)
    {
        var result = new Dictionary<Guid, List<string>>();
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var device in devices)
        {
            // Device recipients depend on active group membership and device.view.
            // Unknown assignments are resolved independently; authorization is never
            // cached across transactions or shared between different membership sets.
            var ids = device.DeviceGroups?.Select(group => group.Id).Distinct().Order().ToArray();
            string? key = device.Removed == null && ids is { Length: > 0 } && !ids.Contains(Guid.Empty) ? string.Join(",", ids) : null;
            if (key == null || !groups.TryGetValue(key, out var recipients))
            {
                recipients = await resolve(device.Id);
                if (key != null)
                {
                    groups.Add(key, recipients);
                }
            }
            result.Add(device.Id, recipients);
        }
        return result;
    }
}
