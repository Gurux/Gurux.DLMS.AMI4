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

using System.Text.Json;
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.DLMS.Objects;
using Gurux.DLMS.Secure;
using Task = System.Threading.Tasks.Task;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Executes bounded clock synchronization tasks with readback before result acknowledgement.</summary>
public partial class GXAgentWorker
{
    /// <summary>Reads the current clock, writes fresh time only when required, and submits a verified result.</summary>
    /// <param name="reader">Connected protocol reader.</param>
    /// <param name="client">Configured client supplying meter date/time field skips.</param>
    /// <param name="task">Claimed targeted clock write.</param>
    /// <param name="target">Resolved protocol clock object.</param>
    /// <param name="contract">Immutable module endpoint and execution configuration.</param>
    /// <param name="token">Cancels work between protocol operations.</param>
    /// <returns>Completes after the module commits the verified outcome.</returns>
    private async Task ExecuteClockSynchronizationAsync(GXDLMSReader reader, GXDLMSSecureClient client,
        GXTask task, GXDLMSObject target, GXAmiTaskResultContract contract, CancellationToken token)
    {
        if (task.TaskType != Gurux.DLMS.AMI.Shared.Enums.TaskType.Write || task.Start == null || task.Index != 2
            || target is not GXDLMSClock clock || contract.Arguments is not JsonElement arguments)
        {
            throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("TaskResultContractRequired"));
        }
        var modern = contract.Id == GXAmiClockSynchronizationOptions.ContractId
            ? GXAmiClockSynchronizationOptions.Read(arguments) : null;
        var zoneId = modern?.TimeZoneId ?? arguments.GetProperty("timeZoneId").GetString()!;
        var tolerance = modern?.Tolerance ?? TimeSpan.FromSeconds(arguments.GetProperty("toleranceSeconds").GetInt32());
        _ = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        if (tolerance <= TimeSpan.Zero || modern == null && tolerance > TimeSpan.FromMinutes(5))
        {
            throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("TaskResultContractRequired"));
        }
        token.ThrowIfCancellationRequested();
        await reader.Read(clock, 2);
        token.ThrowIfCancellationRequested();
        bool written = !GXClockSynchronization.IsVerified(clock.Time, DateTimeOffset.UtcNow, zoneId, tolerance);
        if (written)
        {
            clock.Time = GXClockSynchronization.CreateTime(DateTimeOffset.UtcNow, zoneId, client.DateTimeSkips);
            reader.Write(clock, 2);
            token.ThrowIfCancellationRequested();
            await reader.Read(clock, 2);
        }
        var observedAt = DateTimeOffset.UtcNow;
        if (!GXClockSynchronization.IsVerified(clock.Time, observedAt, zoneId, tolerance))
        {
            throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("ClockVerificationFailed"));
        }
        token.ThrowIfCancellationRequested();
        task.Result = await Client.PostAsJson<string>(contract.Endpoint, new GXAmiTaskResultReport
        {
            Claim = new GXAmiTaskClaim { TaskId = task.Id, AgentId = RuntimeOptions.Id, Start = task.Start.Value },
            Payload = JsonSerializer.SerializeToElement(new { observedAt, meterTime = GXClockSynchronization.GetInstant(clock.Time, zoneId)!.Value, written })
        }, token);
    }
}
