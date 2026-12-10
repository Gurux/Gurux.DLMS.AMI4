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

using DeviceSettings = Gurux.DLMS.AMI.Shared.DTOs.Device.GXDLMSSettings;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gurux.DLMS.AMI.Shared.DTOs.Device;

namespace Gurux.DLMS.AMI.Server.Services.KeyManagement;

/// <summary>Prepares task-specific associations without changing the meter's stored connection.</summary>
public sealed partial class GXDeviceSettingsService
{
    /// <summary>Reads device addressing and keys using an independently authorized connection template.</summary>
    /// <param name="principal">Current task creator whose grants authorize operational key use.</param>
    /// <param name="id">Meter on the validated active task allocation.</param>
    /// <param name="template">Current creator-visible connection template.</param>
    /// <param name="token">Cancels current key and device reads.</param>
    /// <returns>A response-only snapshot containing the selected association's settings.</returns>
    public async Task<GXDevice> ReadForTemplateAsync(ClaimsPrincipal principal, Guid id, GXDeviceTemplate template, CancellationToken token)
    {
        if (passwordChanges != null)
        {
            await passwordChanges.EnsureOrdinaryConnectionAllowedAsync(id, token);
        }
        if (!GXDeviceSettingsKeys.CanUse(principal, allowLegacyDeviceView: true))
        {
            throw new UnauthorizedAccessException();
        }
        var device = CreateConnectionSnapshot(await devices.ReadAsync(id, null, token), template);
        var selected = JsonSerializer.Deserialize<DeviceSettings>(template.Settings ?? "null")
            ?? throw new InvalidOperationException(Properties.Resources.Error);
        return await PopulateAsync(principal, device, false, token, connectionPassword: selected.Password);
    }

    /// <summary>Combines template association settings with the meter's own physical addressing.</summary>
    /// <param name="source">Current meter with its ordinary connection settings.</param>
    /// <param name="template">Authorized template providing the temporary association.</param>
    /// <returns>An independent snapshot; neither input object is modified.</returns>
    /// <exception cref="ArgumentException">The template or device has invalid connection settings.</exception>
    public static GXDevice CreateConnectionSnapshot(GXDevice source, GXDeviceTemplate template)
    {
        var json = new JsonSerializerOptions { ReferenceHandler = ReferenceHandler.IgnoreCycles };
        var device = JsonSerializer.Deserialize<GXDevice>(JsonSerializer.Serialize(source, json), json)!;
        var selected = JsonSerializer.Deserialize<GXDeviceTemplate>(JsonSerializer.Serialize(template, json), json)!;
        var original = JsonSerializer.Deserialize<DeviceSettings>(source.Settings ?? "null")
            ?? throw new ArgumentException(Properties.Resources.Error);
        var settings = JsonSerializer.Deserialize<DeviceSettings>(selected.Settings ?? "null")
            ?? throw new ArgumentException(Properties.Resources.Error);
        settings.PhysicalAddress = original.PhysicalAddress;
        settings.LogicalAddress = original.LogicalAddress;
        settings.HDLCAddressing = original.HDLCAddressing;
        settings.SerialNumberFormula = original.SerialNumberFormula;
        settings.ServerAddressSize = original.ServerAddressSize;
        settings.InterfaceType = original.InterfaceType;
        settings.DeviceSystemTitle = original.DeviceSystemTitle;
        settings.ClientSystemTitle ??= original.ClientSystemTitle;
        settings.InvocationCounter = original.InvocationCounter;
        settings.Password = settings.BlockCipherKey = settings.AuthenticationKey = settings.BroadcastKey = null;
        device.Template = selected;
        device.Settings = JsonSerializer.Serialize(settings);
        return device;
    }
}
