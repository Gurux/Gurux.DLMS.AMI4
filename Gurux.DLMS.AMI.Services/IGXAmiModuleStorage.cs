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

using Gurux.DLMS.AMI.Shared.DTOs.Module;

namespace Gurux.DLMS.AMI.Services
{
    /// <summary>
    /// Persists trusted module operations and encrypted module properties without module-specific tables.
    /// </summary>
    /// <remarks>
    /// Mutations require an active IGXAmiAtomicOperation. Callers must validate the authenticated owner
    /// and resource permissions. Property values are plaintext only inside trusted server code.
    /// </remarks>
    public interface IGXAmiModuleStorage
    {
        /// <summary>Prepares the host-owned operation schema and removes expired receipts before starting a transaction.</summary>
        /// <param name="cancellationToken">Cancels schema preparation.</param>
        /// <returns>Completes once operation storage is available.</returns>
        Task InitializeAsync(CancellationToken cancellationToken = default);

        /// <summary>Reads one operation in its module and kind scope.</summary>
        /// <param name="moduleId">Owning module.</param>
        /// <param name="kind">Operation category.</param>
        /// <param name="operationId">Caller-generated operation identifier.</param>
        /// <param name="ownerId">Authenticated owner.</param>
        /// <param name="cancellationToken">Cancels the query.</param>
        /// <returns>The owned, unexpired operation, or null when absent.</returns>
        /// <exception cref="UnauthorizedAccessException">The identifier belongs to another owner.</exception>
        Task<GXModuleOperation?> ReadOperationAsync(string moduleId, string kind, string operationId,
            string ownerId, CancellationToken cancellationToken = default);

        /// <summary>Lists one bounded owner-specific page of unexpired operations.</summary>
        /// <param name="moduleId">Owning module.</param>
        /// <param name="kind">Operation category.</param>
        /// <param name="ownerId">Authenticated owner.</param>
        /// <param name="offset">Number of matching operations to skip.</param>
        /// <param name="limit">Maximum results, from one to two hundred.</param>
        /// <param name="cancellationToken">Cancels the query.</param>
        /// <returns>Operations ordered by creation time and storage key, newest first.</returns>
        Task<IReadOnlyList<GXModuleOperation>> ListOperationsAsync(string moduleId, string kind,
            string ownerId, int offset, int limit, CancellationToken cancellationToken = default);

        /// <summary>Inserts or updates an operation in the current host transaction.</summary>
        /// <param name="value">Versioned nonsecret data and its expected concurrency token.</param>
        /// <param name="cancellationToken">Cancels persistence.</param>
        /// <returns>Completes after provisional persistence; the caller owns the outer commit.</returns>
        /// <exception cref="InvalidOperationException">The request or stored version conflicts.</exception>
        Task SaveOperationAsync(GXModuleOperation value, CancellationToken cancellationToken = default);

        /// <summary>Reads and decrypts reserved properties from GXModule.Properties.</summary>
        /// <param name="moduleId">Owning module.</param>
        /// <param name="prefix">Reserved property name or namespace beginning with $data.</param>
        /// <param name="cancellationToken">Cancels the query.</param>
        /// <returns>Independent properties with decrypted JSON values and concurrency tokens.</returns>
        Task<IReadOnlyList<GXModuleProperty>> ReadPropertiesAsync(string moduleId, string prefix,
            CancellationToken cancellationToken = default);

        /// <summary>Encrypts and writes one reserved property without replacing other module settings.</summary>
        /// <param name="value">Module, reserved name, plaintext JSON and expected concurrency token.</param>
        /// <param name="cancellationToken">Cancels persistence.</param>
        /// <returns>Completes after provisional persistence in the current host transaction.</returns>
        /// <exception cref="InvalidOperationException">The property was concurrently modified.</exception>
        Task SavePropertyAsync(GXModuleProperty value, CancellationToken cancellationToken = default);
    }
}
