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

using System.Data.Common;

namespace Gurux.DLMS.AMI.Services;

/// <summary>Groups host repository mutations and history into one serializable transaction.</summary>
/// <remarks>Callbacks must use the supplied services sequentially. Use OpenConnection for module-owned metadata. Physical device operations and independent connections are outside this transaction.</remarks>
public interface IGXAmiAtomicOperation
{
    /// <summary>Commits all participating repository writes together or rolls them all back.</summary>
    /// <typeparam name="TResult">Callback result returned only after commit.</typeparam>
    /// <param name="action">Mutation using the supplied current-user repository scope.</param>
    /// <param name="cancellationToken">Cancels the operation before commit.</param>
    /// <returns>The committed callback result.</returns>
    Task<TResult> RunAsync<TResult>(Func<IServiceProvider, CancellationToken, Task<TResult>> action, CancellationToken cancellationToken = default);

    /// <summary>Commits a mutation while attributing selected notifications to its owning module.</summary>
    /// <typeparam name="TResult">Callback result returned only after commit.</typeparam>
    /// <param name="options">Source attribution restricted to the listed action identifiers.</param>
    /// <param name="action">Mutation using the supplied current-user repository scope.</param>
    /// <param name="cancellationToken">Cancels the operation before commit.</param>
    /// <returns>The committed callback result.</returns>
    /// <exception cref="ArgumentNullException">The options, callback or notification type collection is missing.</exception>
    /// <exception cref="ArgumentException">The notification source is empty or whitespace.</exception>
    Task<TResult> RunAsync<TResult>(GXAmiAtomicOperationOptions options,
        Func<IServiceProvider, CancellationToken, Task<TResult>> action, CancellationToken cancellationToken = default);

    /// <summary>Borrows a connection enlisted in the current atomic operation for module-owned metadata.</summary>
    /// <returns>A disposable non-owning connection whose commands share the enclosing transaction.</returns>
    /// <exception cref="InvalidOperationException">No atomic operation is active in this execution context.</exception>
    DbConnection OpenConnection();
}

