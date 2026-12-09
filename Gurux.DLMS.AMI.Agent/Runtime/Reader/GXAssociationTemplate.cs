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

using System.Globalization;
using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.DLMS.Enums;
using Gurux.DLMS.Objects;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Converts a freshly read association view to reusable COSEM metadata without copying attribute values.</summary>
public static class GXAssociationTemplate
{
    /// <summary>Builds object and access metadata using the association's reported version.</summary>
    /// <param name="objects">Objects just read from the association view.</param>
    /// <param name="useLogicalNames">Whether the association uses logical-name referencing.</param>
    /// <returns>Independent template objects with no measured values or device credentials.</returns>
    public static List<GXObjectTemplate> Create(GXDLMSObjectCollection objects, bool useLogicalNames)
    {
        var version = useLogicalNames ? objects.OfType<GXDLMSAssociationLogicalName>().FirstOrDefault()?.Version ?? 1 : 1;
        List<GXObjectTemplate> result = [];
        foreach (var value in objects)
        {
            if (value is not IGXDLMSBase definition)
            {
                continue;
            }
            var names = definition.GetNames();
            var item = new GXObjectTemplate
            {
                ObjectType = (int)value.ObjectType, Version = value.Version,
                Name = value.Description ?? string.Empty, LogicalName = value.LogicalName,
                ShortName = value.ShortName, Attributes = []
            };
            if (item.Name.Length > 256)
            {
                item.Name = item.Name[..256];
            }
            for (int index = 2; index <= definition.GetAttributeCount(); ++index)
            {
                item.Attributes.Add(new GXAttributeTemplate
                {
                    Index = index, Name = names[index - 1], Weight = index - 1,
                    DataType = (int)definition.GetDataType(index), UIDataType = (int)value.GetUIDataType(index),
                    AccessLevel = version >= 3 ? (int)value.GetAccess3(index) : (int)value.GetAccess(index)
                });
            }
            item.ActionAccessLevels = version >= 3 ? "0x" : string.Empty;
            for (int index = 1; index <= definition.GetMethodCount(); ++index)
            {
                item.ActionAccessLevels += version >= 3
                    ? ((int)value.GetMethodAccess3(index)).ToString("X2", CultureInfo.InvariantCulture)
                    : ((int)value.GetMethodAccess(index)).ToString(CultureInfo.InvariantCulture);
            }
            result.Add(item);
        }
        return result;
    }
}
