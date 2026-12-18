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

using System.Diagnostics.Metrics;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Tracks idle time independently for each sequential background loop.</summary>
/// <param name="worker">Stable worker name for metrics and configuration.</param>
/// <param name="defaultSeconds">Idle ceiling when no override is supplied.</param>
internal sealed class GXIdlePolling(string worker, int defaultSeconds)
{
    /// <summary>Publishes counters only when a metrics listener subscribes.</summary>
    internal static readonly Meter _meter = new("Gurux.AMI.Database");

    /// <summary>Counts background passes, including empty passes.</summary>
    private static readonly Counter<long> _passes = _meter.CreateCounter<long>("ami.worker.passes");

    /// <summary>Records scheduled waits before any local wake signal.</summary>
    private static readonly Histogram<double> _wait = _meter.CreateHistogram<double>("ami.worker.wait", "s");

    /// <summary>Limits remote queue detection latency even with an invalid override.</summary>
    private readonly int _maximum = int.TryParse(Environment.GetEnvironmentVariable(
        $"AMI_{worker}_IDLE_SECONDS"), out int seconds) && seconds is >= 1 and <= 60 ? seconds : defaultSeconds;

    /// <summary>Seconds to wait after the next empty pass.</summary>
    private int _seconds = 1;

    /// <summary>Resets the idle interval when a signal arrives during a wait.</summary>
    internal void Reset() => _seconds = 1;

    /// <summary>Drains available work immediately and backs off after consecutive empty passes.</summary>
    /// <param name="processed">Whether the last pass advanced durable work.</param>
    /// <returns>The delay before retrying unless interrupted by a notification.</returns>
    internal TimeSpan Next(bool processed)
    {
        int delay = processed ? 0 : _seconds;
        _seconds = processed ? 1 : Math.Min(_maximum, 2 * _seconds);
        var tag = new KeyValuePair<string, object?>("worker", worker);
        _passes.Add(1, tag);
        _wait.Record(delay, tag);
        return TimeSpan.FromSeconds(delay);
    }
}
