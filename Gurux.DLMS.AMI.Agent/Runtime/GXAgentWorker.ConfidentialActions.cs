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

using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.DLMS.AMI.Shared.DTOs.Device;
using Gurux.DLMS.AMI.Shared.Enums;
using Gurux.DLMS.Objects;
using Gurux.DLMS.Secure;
using Task = System.Threading.Tasks.Task;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Executes generic reference-only confidential COSEM actions supplied by installed modules.</summary>
public partial class GXAgentWorker
{

    /// <summary>Recognizes the generic marker without exposing any confidential method parameter.</summary>
    /// <param name="task">Claimed AMI task.</param>
    /// <param name="moduleId">Receives the validated installed module identifier.</param>
    /// <param name="operationId">Receives the module-owned operation identifier.</param>
    /// <returns>Whether this is a supported confidential-action marker.</returns>
    private static bool IsConfidentialAction(GXTask task, out string moduleId, out Guid operationId)
    {
        moduleId = ""; operationId = Guid.Empty;
        if (task.TaskType != TaskType.Action || task.Data?.Length > 1024 ||
            string.IsNullOrWhiteSpace(task.Data) || !task.Data.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            return false;
        }
        try
        {
            using var json = JsonDocument.Parse(task.Data);
            var root = json.RootElement;
            if (!root.TryGetProperty("ConfidentialAction", out var version) || version.GetInt32() != 1 ||
                !root.TryGetProperty("ModuleId", out var module) || !root.TryGetProperty("OperationId", out var operation))
            {
                return false;
            }
            moduleId = module.GetString() ?? "";
            return moduleId.Length is > 0 and <= 128 && char.IsAsciiLetter(moduleId[0]) && !moduleId.Contains("..", StringComparison.Ordinal) &&
                moduleId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') &&
                operation.TryGetGuid(out operationId) && operationId != Guid.Empty;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Executes a non-idempotent action only after durable intent is acknowledged by its module.</summary>
    /// <param name="device">Device using the existing secure association.</param>
    /// <param name="reader">Connected AMI protocol reader.</param>
    /// <param name="connection">Current secure DLMS client.</param>
    /// <param name="task">Reference-only task and immutable allocation timestamp.</param>
    /// <param name="token">Cancels device and server operations.</param>
    /// <returns>Completes after payload-free result acknowledgement.</returns>
    private async Task ExecuteConfidentialActionAsync(GXDevice device, GXDLMSReader reader,
        GXDLMSSecureClient connection, GXTask task, CancellationToken token)
    {
        if (!IsConfidentialAction(task, out string module, out Guid operation) ||
            task.Start == null || task.TargetDevice != device.Id || reader.PacketTracingEnabled)
        {
            throw new InvalidOperationException("Confidential actions require a claimed device task and disabled packet tracing.");
        }
        string path = "/api/modules/" + Uri.EscapeDataString(module) + "/operations/" + operation.ToString("D");
        var claim = new GXConfidentialActionClaim { TaskId = task.Id, AgentId = RuntimeOptions.Id, Start = task.Start.Value };
        using var work = await Client.PostAsJson<GXConfidentialActionWork>(path + "/work", claim, token);
        if (work.Completed) { return; }
        if (work.ObjectType <= 0 || work.Parameter.Length is 0 or > 4096 || work.MethodIndex <= 0 ||
            work.CompareAttribute <= 0 || work.ReadAttributes.Length > 16 || work.ReadAttributes.Contains(work.CompareAttribute))
        {
            throw new InvalidOperationException("Invalid confidential action work.");
        }
        GXDLMSObject target = GXDLMSClient.CreateObject((Gurux.DLMS.Enums.ObjectType)work.ObjectType);
        target.LogicalName = work.LogicalName;
        var report = new GXConfidentialActionReport { Claim = claim };
        async Task ReadEvidence()
        {
            byte[]? actual = await reader.ConfidentialReadAsync(target, work.CompareAttribute) as byte[];
            try
            {
                report.ParameterMatched = actual != null && CryptographicOperations.FixedTimeEquals(actual, work.Parameter);
            }
            finally
            {
                if (actual != null) { CryptographicOperations.ZeroMemory(actual); }
            }
            foreach (int index in work.ReadAttributes)
            {
                report.Values[index] = GXDLMSTranslator.ValueToXml(await reader.ConfidentialReadAsync(target, index));
            }
        }
        async Task Intent()
        {
            foreach (int index in work.ReadAttributes)
            {
                report.Values[index] = GXDLMSTranslator.ValueToXml(await reader.ConfidentialReadAsync(target, index));
            }
            using var response = await Client.PostAsJsonAsync(path + "/intent", report, token);
            await response.EnsureSuccessAsync(token);
            report.Values.Clear();
        }
        try
        {
            await GXConfidentialActionExecution.RunAsync(work.VerificationOnly, Intent,
                () => { token.ThrowIfCancellationRequested(); if (work.Deadline <= DateTimeOffset.UtcNow) { throw new InvalidOperationException("Confidential action deadline passed."); } reader.ConfidentialMethod(target, work.MethodIndex, work.Parameter); return Task.CompletedTask; },
                ReadEvidence, async failed =>
                {
                    report.CommunicationFailed = failed;
                    using var response = await Client.PostAsJsonAsync(path + "/complete", report, token);
                    await response.EnsureSuccessAsync(token);
                });
        }
        finally
        {
            foreach (byte[] bytes in target.GetValues().OfType<byte[]>())
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }
}
