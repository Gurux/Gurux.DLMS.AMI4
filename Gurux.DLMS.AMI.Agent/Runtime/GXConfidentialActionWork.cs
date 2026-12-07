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

using System.Security.Cryptography;

namespace Gurux.DLMS.AMI.Agent.Worker;

/// <summary>Ephemeral work returned only to the persisted claiming Agent; ordinary tasks contain no payload.</summary>
internal sealed class GXConfidentialActionWork : IDisposable
{

    /// <summary>COSEM interface class identifier.</summary>
    public int ObjectType { get; set; }

    /// <summary>Selected meter-specific logical name.</summary>
    public string LogicalName { get; set; } = "";

    /// <summary>COSEM method index.</summary>
    public int MethodIndex { get; set; }

    /// <summary>Ephemeral octet-string method parameter.</summary>
    public byte[] Parameter { get; set; } = [];

    /// <summary>Attribute whose raw octets are compared locally, never uploaded.</summary>
    public int CompareAttribute { get; set; }

    /// <summary>Payload-free attributes returned as XML after execution.</summary>
    public int[] ReadAttributes { get; set; } = [];

    /// <summary>Indicates that only fresh evidence is requested; the method must never run.</summary>
    public bool VerificationOnly { get; set; }

    /// <summary>Indicates an already-terminal operation; no device command is permitted.</summary>
    public bool Completed { get; set; }

    /// <summary>Latest permitted physical invocation time; read-only reconciliation is still allowed afterward.</summary>
    public DateTimeOffset? Deadline { get; set; }

    /// <inheritdoc />
    public void Dispose() => CryptographicOperations.ZeroMemory(Parameter);
}
