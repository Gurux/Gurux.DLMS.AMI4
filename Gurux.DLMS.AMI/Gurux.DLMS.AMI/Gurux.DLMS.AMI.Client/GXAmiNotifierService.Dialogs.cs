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

using Gurux.DLMS.AMI.Shared;
using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.UI.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace Gurux.DLMS.AMI.Client;

/// <summary>AMI notification transport with dialog-scoped UI refresh delivery.</summary>
public partial class GXAmiNotifierService
{
    /// <summary>Internal notification used solely to release buffered UI invalidations.</summary>
    private const string DialogRefreshNotification = "DialogUiRefresh";
    /// <summary>Serializes subscription and pending UI-update bookkeeping.</summary>
    private readonly Lock _dialogUpdatesSync = new();
    /// <summary>Uses the shared notifier's nested deferral behavior without delaying background or authorization subscribers.</summary>
    private readonly GXNotifierService _dialogRefreshNotifier = new();
    /// <summary>Tracks UI handlers and their pending payloads until the last open dialog closes.</summary>
#if NET11_0_OR_GREATER
    private readonly Dictionary<object, List<DialogSubscription>> _dialogSubscriptions = [with(ReferenceEqualityComparer.Instance)];
#else
    private readonly Dictionary<object, List<DialogSubscription>> _dialogSubscriptions = new(ReferenceEqualityComparer.Instance);
#endif

    /// <summary>Retains the original callback and all resource invalidations for one active UI subscription.</summary>
    /// <param name="handler">Callback registered by the page through the application notifier.</param>
    private sealed class DialogSubscription(Action<IEnumerable<GXTarget>> handler)
    {
        /// <summary>Original page callback invoked after dialog editing has completed.</summary>
        public Action<IEnumerable<GXTarget>> Handler { get; } = handler;
        /// <summary>Complete resource changes received while UI refreshes are deferred.</summary>
        public List<GXTarget> Pending { get; } = [];
        /// <summary>Whether the owning page still accepts notifications.</summary>
        public bool Active { get; set; } = true;
    }

    /// <inheritdoc />
    public new void On(object listener, string methodName, Action handler) => base.On(listener, methodName, handler);

    /// <inheritdoc />
    public new void On<T>(object listener, string methodName, Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (listener is not ComponentBase || methodName != nameof(IGXHubEvents.OnUpdate) || typeof(T) != typeof(IEnumerable<GXTarget>))
        {
            base.On(listener, methodName, handler);
            return;
        }
        var subscription = new DialogSubscription(updates => handler((T)(object)updates));
        lock (_dialogUpdatesSync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_dialogSubscriptions.TryGetValue(listener, out var handlers))
            {
                _dialogSubscriptions.Add(listener, handlers = []);
            }
            handlers.Add(subscription);
            try
            {
                base.On<IEnumerable<GXTarget>>(listener, methodName, updates => QueueDialogUpdates(subscription, updates));
            }
            catch
            {
                subscription.Active = false;
                handlers.Remove(subscription);
                if (handlers.Count == 0)
                {
                    _dialogSubscriptions.Remove(listener);
                }
                throw;
            }
        }
    }

    /// <summary>Defers UI refresh delivery until every open dialog has released its scope.</summary>
    /// <returns>A nested asynchronous scope that flushes pending UI callbacks when the last dialog closes.</returns>
    /// <remarks>Background subscriptions, authentication events and authorization refreshes remain live.</remarks>
    public IAsyncDisposable DeferDialogUpdates() =>
        _dialogRefreshNotifier.DeferUpdates(this, [DialogRefreshNotification], FlushDialogUpdatesAsync);

    /// <inheritdoc />
    public new void RemoveListener(object listener)
    {
        lock (_dialogUpdatesSync)
        {
            if (_dialogSubscriptions.Remove(listener, out var handlers))
            {
                foreach (var handler in handlers)
                {
                    handler.Active = false;
                    handler.Pending.Clear();
                }
            }
            base.RemoveListener(listener);
        }
    }

    /// <summary>Buffers resource changes for a UI handler and requests a coalesced refresh.</summary>
    /// <param name="subscription">Active page callback associated with these changes.</param>
    /// <param name="updates">Resource changes that must remain available until editing completes.</param>
    private void QueueDialogUpdates(DialogSubscription subscription, IEnumerable<GXTarget> updates)
    {
        lock (_dialogUpdatesSync)
        {
            if (_disposed || !subscription.Active)
            {
                return;
            }
            subscription.Pending.AddRange(updates);
        }
        _ = RequestDialogRefreshAsync();
    }

    /// <summary>Requests UI refresh delivery and records failures without dropping other notification consumers.</summary>
    /// <returns>A task completing after delivery is accepted or postponed by an open dialog.</returns>
    private async Task RequestDialogRefreshAsync()
    {
        try
        {
            await _dialogRefreshNotifier.ChangedAsync(DialogRefreshNotification);
        }
        catch (ObjectDisposedException) when (_disposed)
        {
        }
        catch (Exception error)
        {
            _logger.LogError(error, "Unable to deliver dialog-scoped UI updates.");
        }
    }

    /// <summary>Delivers each active UI callback once with its complete buffered resource changes.</summary>
    /// <returns>A completed task after pending UI callbacks have been invoked.</returns>
    private Task FlushDialogUpdatesAsync()
    {
        List<(DialogSubscription Handler, GXTarget[] Updates)> pending = [];
        lock (_dialogUpdatesSync)
        {
            foreach (var handlers in _dialogSubscriptions.Values)
            {
                foreach (var handler in handlers.Where(handler => handler.Active && handler.Pending.Count != 0))
                {
                    pending.Add((handler, handler.Pending.ToArray()));
                    handler.Pending.Clear();
                }
            }
        }
        foreach (var (handler, updates) in pending)
        {
            lock (_dialogUpdatesSync)
            {
                if (_disposed || !handler.Active)
                {
                    continue;
                }
            }
            try
            {
                handler.Handler(updates);
            }
            catch (Exception error)
            {
                _logger.LogError(error, "Unable to refresh a UI listener after dialog editing.");
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>Drops pending UI callbacks and makes outstanding dialog scopes inert during application shutdown.</summary>
    private void DisposeDialogUpdates()
    {
        lock (_dialogUpdatesSync)
        {
            foreach (var handlers in _dialogSubscriptions.Values)
            {
                foreach (var handler in handlers)
                {
                    handler.Active = false;
                    handler.Pending.Clear();
                }
            }
            _dialogSubscriptions.Clear();
        }
        _dialogRefreshNotifier.Dispose();
    }
}
