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

using System.Security.Claims;
using Gurux.DLMS.AMI.Client.Shared.KeyManagement;
using Gurux.DLMS.AMI.Shared.DIs;
using Gurux.DLMS.AMI.Shared.DTOs.Device;
using Gurux.DLMS.AMI.Shared.DTOs.KeyManagement;
using Gurux.DLMS.AMI.Shared.Rest;

namespace Gurux.DLMS.AMI.Server.Services.KeyManagement;

/// <summary>Releases operational settings through Device responses after server-side authorization.</summary>
/// <param name="devices">Current-user device repository.</param>
/// <param name="keys">Current-user key-management repository.</param>
/// <param name="acquisition">Authorizes and acquires current operational key material.</param>
/// <param name="passwordChanges">Optional guard against uncertain meter passwords.</param>
public sealed partial class GXDeviceSettingsService(IDeviceRepository devices, IKeyManagementRepository keys, GXKeyAcquisitionService acquisition, GXPasswordChangeService? passwordChanges = null)
{
    /// <summary>Reads the caller-visible meter and fills secrets needed for its reading association.</summary>
    /// <param name="principal">Current account authorized to use operational keys.</param>
    /// <param name="id">Meter identifier.</param>
    /// <param name="notification">Whether settings are for notification decryption.</param>
    /// <param name="token">Cancels device and key reads.</param>
    /// <param name="systemTitle">Optional notification source system title.</param>
    /// <returns>The authorized meter snapshot with required operational secrets.</returns>
    public async Task<GXDevice> ReadAsync(ClaimsPrincipal principal, Guid id, bool notification, CancellationToken token, byte[]? systemTitle = null)
    {
        if (!notification && passwordChanges != null)
        {
            await passwordChanges.EnsureOrdinaryConnectionAllowedAsync(id, token);
        }
        var device = await devices.ReadAsync(id, null, token);
        return await PopulateAsync(principal, device, notification, token, systemTitle);
    }

    /// <summary>Acquires current operational keys for a response-only device snapshot.</summary>
    /// <param name="principal">Current account authorized to use the device keys.</param>
    /// <param name="device">Response snapshot whose effective authentication is already selected.</param>
    /// <param name="notification">Whether settings are for notification decryption.</param>
    /// <param name="token">Cancels key acquisition.</param>
    /// <param name="systemTitle">Optional notification source system title.</param>
    /// <param name="connectionPassword">Optional password from an authorized task connection template.</param>
    /// <returns>The response snapshot populated with permitted operational secrets.</returns>
    private async Task<GXDevice> PopulateAsync(ClaimsPrincipal principal, GXDevice device, bool notification, CancellationToken token, byte[]? systemTitle = null, byte[]? connectionPassword = null)
    {
        var id = device.Id;
        var managers = GXDeviceSettingsKeys.CanUse(principal, allowLegacyDeviceView: true)
            ? await keys.ListAsync(new ListKeyManagements { Filter = new GXKeyManagement { Device = new GXDevice { Id = id } }, Select = ["KeyManagementKey"] }, null, token)
            : [];
        await GXDeviceSettingsKeys.PopulateAsync(principal, device, managers, notification, async (key, purpose, ct) =>
        {
            var result = await acquisition.AcquireDeviceKeyAsync(principal, new GXAcquireKeyRequest { KeyId = key.Id, Purpose = purpose }, ct);
            if (result.Metadata.Id != key.Id || result.Metadata.KeyType != key.KeyType || result.Metadata.ConcurrencyStamp != key.ConcurrencyStamp)
                {
                throw new InvalidOperationException("Device key changed while preparing settings.");
            }
            // A meter association both sends and receives protected frames.
            if (!notification && purpose == GXKeyPurpose.Encrypt) {
                GXKeyPolicy.ValidateUse(result.Metadata, GXKeyPurpose.Decrypt, DateTimeOffset.UtcNow);
            }
            if (!notification && purpose == GXKeyPurpose.MacGenerate) {
                GXKeyPolicy.ValidateUse(result.Metadata, GXKeyPurpose.MacVerify, DateTimeOffset.UtcNow);
            }
            return result.Material;
        }, token, systemTitle, connectionPassword);
        return device;
    }

    /// <summary>Resolves an exact notification system title, then applies normal device visibility and key authorization.</summary>
    public async Task<GXDevice> ReadBySystemTitleAsync(ClaimsPrincipal principal, string systemTitle, CancellationToken token)
    {
        if (systemTitle.Length != 16 || !systemTitle.All(Uri.IsHexDigit)) {
            throw new ArgumentException("System title must contain eight hexadecimal bytes.");
        }
        byte[] title = Convert.FromHexString(systemTitle);
        var managers = await keys.ListAsync(new ListKeyManagements { Filter = new GXKeyManagement { SystemTitle = title }, Select = ["Device"] }, null, token);
        var ids = managers.Where(m => m.Removed == null && m.SystemTitle != null && m.SystemTitle.SequenceEqual(title))
            .Select(m => m.Device?.Id).Where(id => id.HasValue && id.Value != Guid.Empty).Select(id => id!.Value).Distinct().ToArray();
        if (ids.Length != 1) {
            throw new InvalidOperationException("Exactly one accessible device must match the notification system title.");
        }
        return await ReadAsync(principal, ids[0], true, token, title);
    }
}
