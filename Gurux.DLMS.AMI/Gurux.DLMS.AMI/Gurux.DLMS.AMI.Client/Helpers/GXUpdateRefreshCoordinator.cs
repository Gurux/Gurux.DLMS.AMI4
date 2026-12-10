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

namespace Gurux.DLMS.AMI.Client.Helpers;

/// <summary>Serializes a view's notification reads and rechecks pending changes against its loaded data.</summary>
/// <param name="needsRefresh">Checks the accumulated changes against the currently displayed data.</param>
/// <param name="refresh">Reads and applies the changes selected for the current pass.</param>
/// <param name="refreshDelay">Optional fixed coalescing window before each read; incoming changes do not restart it.</param>
public sealed class GXUpdateRefreshCoordinator(
    Func<IReadOnlyList<GXTarget>, bool> needsRefresh, Func<Task> refresh, TimeSpan refreshDelay) : IDisposable
{
    /// <summary>Protects pending changes and the shared refresh completion.</summary>
    private readonly Lock _gate = new();

    /// <summary>Retains every distinct version until a refresh pass consumes it.</summary>
    private readonly Dictionary<(string Type, string? Source, string? Id, string? Version), GXTarget> _pending = [];

    /// <summary>Bounds notification bursts without postponing a read indefinitely.</summary>
    private readonly TimeSpan _refreshDelay = refreshDelay >= TimeSpan.Zero
        ? refreshDelay : throw new ArgumentOutOfRangeException(nameof(refreshDelay));

    /// <summary>Represents all reads required by the currently queued changes.</summary>
    private Task? _running;

    /// <summary>Prevents reads after the owning view has been disposed.</summary>
    private bool _disposed;

    /// <summary>Creates a coordinator that combines notifications dispatched in the same UI turn.</summary>
    /// <param name="needsRefresh">Checks accumulated changes against the currently displayed data.</param>
    /// <param name="refresh">Reads and applies changes selected for the current pass.</param>
    public GXUpdateRefreshCoordinator(Func<IReadOnlyList<GXTarget>, bool> needsRefresh, Func<Task> refresh)
        : this(needsRefresh, refresh, TimeSpan.Zero)
    {
    }

    /// <summary>Queues changes; overlapping callers share one task including any required follow-up read.</summary>
    /// <param name="updates">Changes to combine with any pending refresh.</param>
    /// <returns>The completion of all queued refresh passes.</returns>
    public Task RequestAsync(IEnumerable<GXTarget> updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        TaskCompletionSource? completion = null;
        Task result;
        lock (_gate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }
            foreach (var update in updates)
            {
                _pending[(update.Type, update.Source, update.Id, update.ConcurrencyStamp)] = update;
            }

            if (_pending.Count == 0)
            {
                return _running ?? Task.CompletedTask;
            }
            if (_running == null)
            {
                completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _running = completion.Task;
            }
            result = _running;
        }
        if (completion != null)
        {
            _ = RunAsync(completion);
        }
        return result;
    }

    /// <summary>Consumes notification batches serially and retains versions when a read fails.</summary>
    /// <param name="completion">Completion shared by overlapping notification callers.</param>
    /// <returns>The completion of the refresh loop.</returns>
    private async Task RunAsync(TaskCompletionSource completion)
    {
        GXTarget[] batch = [];
        try
        {
            // Preserve immediate coalescing for views that do not request a window.
            await Task.Yield();
            while (true)
            {
                if (_refreshDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_refreshDelay);
                }
                lock (_gate)
                {
                    if (_disposed || _pending.Count == 0)
                    {
                        _running = null;
                        completion.TrySetResult();
                        return;
                    }
                    batch = [.. _pending.Values];
                    _pending.Clear();
                }
                // Check actual loaded versions on every pass. Receipt alone never acknowledges a version.
                if (needsRefresh(batch))
                {
                    await refresh();
                }
            }
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                if (!_disposed)
                {
                    foreach (var update in batch)
                    {
                        _pending[(update.Type, update.Source, update.Id, update.ConcurrencyStamp)] = update;
                    }
                }
                _running = null;
                completion.TrySetException(error);
            }
        }
    }

    /// <summary>Prevents further reads and discards pending events when the view is removed.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _pending.Clear();
        }
    }
}
