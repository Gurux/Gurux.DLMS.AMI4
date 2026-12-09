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

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Builds and verifies clock values using an explicit meter time zone at execution time.</summary>
internal static class GXClockSynchronization
{
    /// <summary>Versioned Agent execution and module result contract for verified clock writes.</summary>
    internal const string ContractId = "dlms.clock.synchronize.v1";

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
        => toleranceSeconds is >= 1 and <= 300 && GetInstant(value, timeZoneId) is DateTimeOffset instant
            && Math.Abs((instant - observedAt.ToUniversalTime()).TotalSeconds) <= toleranceSeconds;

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
