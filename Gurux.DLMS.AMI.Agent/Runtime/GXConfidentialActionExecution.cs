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

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Orders durable intent, one physical invocation and payload-free evidence reporting.</summary>
internal static class GXConfidentialActionExecution
{

    /// <summary>Runs one non-idempotent action or a read-only reconciliation.</summary>
    /// <param name="verificationOnly">Whether physical invocation is permanently forbidden.</param>
    /// <param name="intent">Commits intent before allowing any invocation; ambiguous failure must propagate.</param>
    /// <param name="invoke">Invokes the method exactly once through the existing device session.</param>
    /// <param name="readEvidence">Collects fresh verification evidence without uploading the parameter.</param>
    /// <param name="report">Commits the result; true denotes an ambiguous execution failure.</param>
    /// <returns>Completes after durable result reporting.</returns>
    internal static async Task RunAsync(bool verificationOnly, Func<Task> intent, Func<Task> invoke,
        Func<Task> readEvidence, Func<bool, Task> report)
    {
        if (!verificationOnly)
        {
            await intent();
        }
        try
        {
            if (!verificationOnly)
            {
                await invoke();
            }
            await readEvidence();
            await report(false);
        }
        catch (OperationCanceledException)
        {
            // The server's committed intent preserves uncertainty across shutdown.
            throw;
        }
        catch
        {
            await report(true);
            // Do not retain protocol or conversion exceptions which may contain confidential data.
            throw new InvalidOperationException("Confidential action outcome requires verification.");
        }
    }
}
