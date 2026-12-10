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

using Gurux.DLMS.Enums;
using DeviceSettings = Gurux.DLMS.AMI.Shared.DTOs.Device.GXDLMSSettings;
using Gurux.DLMS.AMI.Shared.DTOs.ComponentView;
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Shared.DTOs;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Builds and verifies clock values using an explicit meter time zone at execution time.</summary>
internal static class GXClockSynchronization
{
    /// <summary>Versioned Agent execution and module result contract for verified clock writes.</summary>
    internal const string ContractId = "dlms.clock.synchronize.v1";

    /// <summary>Isolates each version two task so its current creator grants are checked before opening an association.</summary>
    /// <param name="task">Claimed queue task.</param>
    /// <returns>The version two task identity, or an empty key for ordinary shared sessions.</returns>
    internal static Guid ConnectionKey(GXTask task)
    {
        if (GXAmiTaskResultContract.TryRead(task.Data, out var contract) && contract.Id == GXAmiClockSynchronizationOptions.ContractId)
        {
            _ = GXAmiClockSynchronizationOptions.Read(contract.Arguments);
            if (task.Id == Guid.Empty)
            {
                throw new ArgumentException();
            }
            return task.Id;
        }
        return Guid.Empty;
    }

    /// <summary>Partitions a meter queue into one association and work needing a later connection.</summary>
    /// <param name="tasks">Nonempty tasks for the same meter in execution order.</param>
    /// <returns>Tasks that may share the first task's association and deferred independent associations.</returns>
    internal static (GXTask[] Selected, GXTask[] Deferred) PartitionTasks(IEnumerable<GXTask> tasks)
    {
        var values = tasks.ToArray();
        var key = ConnectionKey(values.First());
        var count = values.TakeWhile(task => ConnectionKey(task) == key).Count();
        return (values.Take(count).ToArray(), values.Skip(count).ToArray());
    }

    /// <summary>Applies an interface's selected client while preserving the physical target for temporary clock associations.</summary>
    /// <param name="settings">Effective device addressing and association settings.</param>
    /// <param name="template">Selected template's protocol defaults.</param>
    /// <param name="profile">Selected communication profile for the active interface.</param>
    /// <param name="preserveAddress">Whether task-specific authentication must retain the meter's own target address.</param>
    internal static void ApplyConnectionProfile(DeviceSettings settings, DeviceSettings template, GXCommunicationProfile profile, bool preserveAddress)
    {
        settings.InterfaceType = profile.InterfaceType;
        template.ClientAddress = settings.ClientAddress = profile.ClientAddress;
        if (preserveAddress)
        {
            return;
        }
        settings.LogicalAddress = profile.LogicalAddress;
        if (settings.HDLCAddressing != (int)Gurux.DLMS.ManufacturerSettings.HDLCAddressType.SerialNumber)
        {
            settings.PhysicalAddress = profile.PhysicalAddress;
        }
        else if (settings.PhysicalAddress == 0)
        {
            settings.HDLCAddressing = (int)Gurux.DLMS.ManufacturerSettings.HDLCAddressType.Default;
            settings.PhysicalAddress = profile.PhysicalAddress;
        }
    }

    /// <summary>Converts a current UTC instant to the meter's civil time and deviation.</summary>
    /// <param name="now">Actual execution instant.</param>
    /// <param name="timeZoneId">IANA or supported operating-system meter time zone.</param>
    /// <param name="skips">Protocol fields omitted by this meter's client configuration.</param>
    /// <returns>The protocol time with the selected zone's offset and daylight-saving flag.</returns>
    internal static GXDateTime CreateTime(DateTimeOffset now, string timeZoneId, DateTimeSkips skips)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var value = new GXDateTime(local);
        value.Skip |= skips;
        if (zone.IsDaylightSavingTime(local))
        {
            value.Status |= ClockStatus.DaylightSavingActive;
        }
        return value;
    }

    /// <summary>Checks a readback against its observation time, interpreting omitted deviation in the selected zone.</summary>
    /// <param name="value">Clock time read from the meter.</param>
    /// <param name="observedAt">UTC instant immediately after readback.</param>
    /// <param name="timeZoneId">Explicit meter time zone.</param>
    /// <param name="toleranceSeconds">Maximum accepted absolute drift.</param>
    /// <returns>Whether a complete, valid reading is within tolerance.</returns>
    internal static bool IsVerified(GXDateTime? value, DateTimeOffset observedAt, string timeZoneId, int toleranceSeconds)
        => toleranceSeconds is >= 1 and <= 300 && IsVerified(value, observedAt, timeZoneId, TimeSpan.FromSeconds(toleranceSeconds));

    /// <summary>Checks measured drift against a positive task-specific duration, including fractional seconds.</summary>
    /// <param name="value">Clock time read from the meter.</param>
    /// <param name="observedAt">UTC instant immediately after readback.</param>
    /// <param name="timeZoneId">Explicit meter time zone.</param>
    /// <param name="tolerance">Maximum accepted absolute drift.</param>
    /// <returns>Whether a complete, valid reading is within tolerance.</returns>
    internal static bool IsVerified(GXDateTime? value, DateTimeOffset observedAt, string timeZoneId, TimeSpan tolerance)
        => tolerance > TimeSpan.Zero && GetInstant(value, timeZoneId) is DateTimeOffset instant
            && (instant - observedAt.ToUniversalTime()).Duration() <= tolerance;

    /// <summary>Normalizes readback to a UTC instant, resolving omitted deviation in the selected meter zone.</summary>
    /// <param name="value">Clock time read from the meter.</param>
    /// <param name="timeZoneId">Explicit meter time zone used when deviation is absent.</param>
    /// <returns>The measured UTC instant, or null for invalid, incomplete or ambiguous clock values.</returns>
    internal static DateTimeOffset? GetInstant(GXDateTime? value, string timeZoneId)
    {
        if (value == null || (value.Status & (ClockStatus.InvalidValue | ClockStatus.DoubtfulValue)) != 0
            || (value.Skip & (DateTimeSkips.Year | DateTimeSkips.Month | DateTimeSkips.Day | DateTimeSkips.Hour | DateTimeSkips.Minute | DateTimeSkips.Second)) != 0)
        {
            return null;
        }
        DateTimeOffset instant = value.Value;
        if ((value.Skip & DateTimeSkips.Deviation) != 0)
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            var civil = DateTime.SpecifyKind(value.Value.DateTime, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(civil) || zone.IsAmbiguousTime(civil))
            {
                return null;
            }
            instant = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(civil, zone));
        }
        return instant.ToUniversalTime();
    }
}
