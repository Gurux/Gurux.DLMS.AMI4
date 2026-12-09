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

using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.DLMS.AMI.Shared.DTOs.Device;
using Gurux.DLMS.Secure;
using Gurux.DLMS.AMI.Services;
using System.Text.Json;
using Task = System.Threading.Tasks.Task;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Executes standard Refresh tasks using an association-only read and an atomic host-side template replacement.</summary>
public partial class GXAgentWorker
{
    /// <summary>Reads the association and persists its reusable metadata under the original task creator.</summary>
    /// <param name="device">Device with the supplied draft and protected connection settings.</param>
    /// <param name="reader">Already connected protocol reader.</param>
    /// <param name="client">Client receiving the freshly discovered objects.</param>
    /// <param name="task">Claimed standard Refresh task.</param>
    /// <param name="token">Cancels the meter read or server acknowledgement.</param>
    /// <returns>Completes after the host has atomically attached the resulting template.</returns>
    private async Task ExecuteRefreshAsync(GXDevice device, GXDLMSReader reader, GXDLMSSecureClient client,
        GXTask task, CancellationToken token)
    {
        if (task.Start == null || device.Template == null)
        {
            throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("RefreshClaimRequired"));
        }
        reader.GetAssociationView(false);
        token.ThrowIfCancellationRequested();
        var objects = GXAssociationTemplate.Create(client.Objects, client.UseLogicalNameReferencing);
        if (objects.Count == 0)
        {
            throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("RefreshNoObjects"));
        }
        if (!GXAmiTaskResultContract.TryRead(task.Data, out var contract))
        {
            throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("TaskResultContractRequired"));
        }
        task.Result = await Client.PostAsJson<string>(contract.Endpoint, new GXAmiTaskResultReport
        {
            Claim = new GXAmiTaskClaim { TaskId = task.Id, AgentId = RuntimeOptions.Id, Start = task.Start.Value },
            Payload = JsonSerializer.SerializeToElement(new { DraftTemplateId = device.Template.Id, Objects = objects })
        }, token);
    }
}
