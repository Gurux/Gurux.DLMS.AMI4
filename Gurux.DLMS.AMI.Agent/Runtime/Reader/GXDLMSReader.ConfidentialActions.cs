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

using Gurux.DLMS.Objects;
using Gurux.DLMS.Enums;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Provides trace-free confidential operations through the existing device session.</summary>
internal partial class GXDLMSReader
{

    /// <summary>Reads a confidential attribute without AMI action-value logging.</summary>
    /// <param name="target">The configured COSEM object.</param>
    /// <param name="index">Attribute index.</param>
    /// <returns>The fresh protocol value, owned by the caller.</returns>
    internal async System.Threading.Tasks.Task<object?> ConfidentialReadAsync(GXDLMSObject target, int index)
    {
        if (PacketTracingEnabled) { throw new InvalidOperationException("Confidential operations require packet tracing to be disabled."); }
        return await _session.ReadAsync(target, index, cancellationToken: CancellationToken);
    }

    /// <summary>Invokes an octet-string method without logging its parameter.</summary>
    /// <param name="target">The configured COSEM object.</param>
    /// <param name="index">Method index.</param>
    /// <param name="parameter">Ephemeral octets owned and cleared by the caller.</param>
    /// <remarks>The shared device-access reader does not retry response timeouts. Only explicitly rejected packets may be retried.</remarks>
    internal void ConfidentialMethod(GXDLMSObject target, int index, byte[] parameter)
    {
        if (PacketTracingEnabled) { throw new InvalidOperationException("Confidential operations require packet tracing to be disabled."); }
        _session.Method(target, index, parameter, DataType.OctetString, cancellationToken: CancellationToken);
    }
}
