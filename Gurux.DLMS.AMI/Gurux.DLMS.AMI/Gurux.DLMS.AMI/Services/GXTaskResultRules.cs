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

using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Shared.DTOs;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Protects queue bindings and server-committed module task receipts.</summary>
public static class GXTaskResultRules
{
    /// <summary>Rejects stale allocations, substituted Agents and callbacks for another contract.</summary>
    /// <param name="task">Current persisted task.</param>
    /// <param name="claim">Untrusted Agent allocation report.</param>
    /// <param name="contractId">Handler expected by the receiving module endpoint.</param>
    /// <exception cref="UnauthorizedAccessException">The report does not match the queue binding and active allocation.</exception>
    public static void ValidateClaim(GXTask task, GXAmiTaskClaim claim, string contractId)
    {
        if (claim.TaskId == Guid.Empty || claim.AgentId == Guid.Empty || claim.Start == default || task.Id != claim.TaskId
            || task.Start != claim.Start || task.OperatingAgent?.Id != claim.AgentId
            || task.TargetAgent is Guid target && target != claim.AgentId
            || !GXAmiTaskResultContract.TryRead(task.Data, out var contract) || contract.Id != contractId)
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>Preserves the queue binding and accepts success only after a host-side result commit.</summary>
    /// <param name="task">Stored task whose Result can only be committed by the host.</param>
    /// <param name="report">Agent completion report to normalize.</param>
    public static void NormalizeCompletion(GXTask task, GXTask report)
    {
        if (!GXAmiTaskResultContract.TryRead(task.Data, out _))
        {
            if (GXAmiTaskResultContract.TryRead(report.Data, out _))
            {
                report.Data = task.Data;
                report.Result = null;
                report.Error = Properties.Resources.ResourceManager.GetString("TaskResultMissing") ?? Properties.Resources.Error;
            }
            return;
        }
        report.Data = task.Data;
        report.Result = task.Result;
        if (!string.IsNullOrEmpty(task.Result))
        {
            report.Error = null;
        }
        else if (string.IsNullOrEmpty(report.Error))
        {
            report.Error = Properties.Resources.ResourceManager.GetString("TaskResultMissing") ?? Properties.Resources.Error;
        }
    }
}
