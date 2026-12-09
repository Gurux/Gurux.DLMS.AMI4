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

using Gurux.DLMS.AMI.Db;
using Gurux.DLMS.AMI.Hubs;
using System.Data.Common;
using Gurux.DLMS.AMI.Services;
using Gurux.DLMS.AMI.Server.Repository;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Exposes the shared repository history transaction to trusted module callbacks.</summary>
/// <param name="services">Current authenticated host repository scope.</param>
public sealed class GXAmiAtomicOperation(IServiceProvider services) : IGXAmiAtomicOperation
{
    /// <inheritdoc/>
    public Task<TResult> RunAsync<TResult>(Func<IServiceProvider, CancellationToken, Task<TResult>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return GXHistoryScope.RunAsync(services.GetRequiredService<IDbConnectionFactory>(),
            _ => action(services, cancellationToken), cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<TResult> RunAsync<TResult>(GXAmiAtomicOperationOptions options,
        Func<IServiceProvider, CancellationToken, Task<TResult>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.NotificationSource);
        ArgumentNullException.ThrowIfNull(options.NotificationTypes);
        var source = options.NotificationSource;
        var types = options.NotificationTypes.ToHashSet(StringComparer.Ordinal);
        using var notifications = new GXNotificationMutationScope(notification =>
        {
            if (notification.Source == null && types.Contains(notification.Type))
            {
                notification.Source = source;
            }
        });
        return await RunAsync(action, cancellationToken);
    }

    /// <inheritdoc/>
    public DbConnection OpenConnection()
    {
        var lease = GXHistoryScope.TryLease(services.GetRequiredService<IDbConnectionFactory>());
        return lease?.Connection ?? throw new InvalidOperationException(Properties.Resources.ResourceManager.GetString("AtomicOperationRequired") ?? Properties.Resources.Error);
    }
}

