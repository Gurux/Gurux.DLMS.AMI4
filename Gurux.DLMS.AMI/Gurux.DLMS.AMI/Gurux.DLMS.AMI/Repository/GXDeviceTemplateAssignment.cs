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

using System.Linq.Expressions;
using Gurux.DLMS.AMI.Shared.DTOs.Device;
using Gurux.DLMS.AMI.Server.Internal;
using Gurux.Service.Orm;
namespace Gurux.DLMS.AMI.Server.Repository;

/// <summary>Builds device updates while restricting explicit template replacement to empty commissioning devices.</summary>
public static class GXDeviceTemplateAssignment
{
    /// <summary>Preserves ordinary edit exclusions and permits an explicitly selected template with its derived device type.</summary>
    /// <param name="device">Authorized device edit.</param>
    /// <param name="columns">Explicit edit columns, or null for the established full-edit behavior.</param>
    /// <param name="template">Target template resolved through the authorized template repository.</param>
    /// <param name="hasObjects">Whether any existing object, including a removed object, belongs to this device.</param>
    /// <returns>Update arguments that retain the applicable template restrictions.</returns>
    /// <exception cref="ArgumentException">The explicit assignment has no accessible matching template or omits its derived type column.</exception>
    /// <exception cref="InvalidOperationException">Existing object records prevent safe template replacement.</exception>
    public static GXUpdateArgs CreateUpdate(GXDevice device, Expression<Func<GXDevice, object>>? columns,
        GXDeviceTemplate? template, bool hasObjects)
    {
        bool assign = columns != null && ServerHelpers.Contains(columns, nameof(GXDevice.Template));
        if (assign)
        {
            if (template == null || template.Id == Guid.Empty || template.Removed != null || device.Template?.Id != template.Id
                || !ServerHelpers.Contains(columns, nameof(GXDevice.Type)))
            {
                throw new ArgumentException(Properties.Resources.ResourceManager.GetString("InvalidDeviceTemplateAssignment") ?? Properties.Resources.Error);
            }
            if (hasObjects)
            {
                throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("DeviceTemplateAssignmentHasObjects") ?? Properties.Resources.Error);
            }
            device.Type = template.Type;
        }
        var args = GXUpdateArgs.Update(device, columns);
        args.Exclude<GXDevice>(item => new { item.Objects, item.CreationTime, item.DeviceGroups, item.Properties });
        if (!assign)
        {
            args.Exclude<GXDevice>(item => new { item.Template, item.Type });
        }
        return args;
    }
}
