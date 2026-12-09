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

namespace Gurux.DLMS.AMI.Module;

/// <summary>Thread-safe typed event delivery with detachable, drainable subscriptions.</summary>
public sealed class AmiEventHub : IGXAmiEvents, IAsyncDisposable
{
    /// <summary>Serializes subscription changes and active invocation tracking.</summary>
    private readonly object _gate = new();
    /// <summary>Attached subscriptions grouped by the exact published event type.</summary>
    private readonly Dictionary<Type, List<Registration>> _subscribers = new();
    /// <summary>Subscriptions retained until detachment and completion of their active callbacks.</summary>
    private readonly HashSet<Registration> _registrations = new();
    /// <summary>Invocation chain used to exclude the caller from its own drain operation.</summary>
    private readonly AsyncLocal<Frame?> _current = new();
    /// <summary>Optional isolated reporter for callback failures other than requested cancellation.</summary>
    private readonly Action<Exception>? _onError;
    /// <summary>Prevents new subscriptions after hub disposal begins.</summary>
    private bool _disposed;

    /// <summary>A safe event service for contexts without a runtime event hub.</summary>
    public static IGXAmiEvents None { get; } = new NullEvents();

    /// <summary>Creates a hub with optional isolated error reporting.</summary>
    /// <param name="onError">Receives callback failures; exceptions raised by the reporter are ignored.</param>
    public AmiEventHub(Action<Exception>? onError = null)
    {
        this._onError = onError;
    }

    /// <inheritdoc />
    public IDisposable Subscribe<T>(Func<T, CancellationToken, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var registration = new Registration(this, typeof(T), (value, token) => handler((T)value!, token));
            if (!_subscribers.TryGetValue(typeof(T), out var handlers))
            {
                handlers = new List<Registration>();
                _subscribers.Add(typeof(T), handlers);
            }
            handlers.Add(registration);
            _registrations.Add(registration);
            return registration;
        }
    }

    /// <inheritdoc />
    public async Task PublishAsync<T>(T value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Registration[] snapshot;
        lock (_gate)
        {
            snapshot = _subscribers.TryGetValue(typeof(T), out var handlers) ? handlers.ToArray() : Array.Empty<Registration>();
        }
        foreach (var registration in snapshot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Func<object?, CancellationToken, Task>? callback;
            Invocation invocation;
            lock (_gate)
            {
                callback = registration.Callback;
                if (callback == null)
                {
                    continue;
                }
                invocation = new Invocation();
                registration.Active.Add(invocation);
            }
            await DeliverAsync(registration, invocation, callback, value, cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Invokes one subscriber, isolates failures, and completes its drain marker.</summary>
    /// <param name="registration">Subscription receiving this event.</param>
    /// <param name="invocation">Marker tracked until delivery finishes.</param>
    /// <param name="callback">Subscriber callback captured before invocation.</param>
    /// <param name="value">Published event value.</param>
    /// <param name="token">Cancellation token passed to the subscriber.</param>
    /// <returns>A task that completes after invocation tracking has been released.</returns>
    /// <exception cref="OperationCanceledException">The callback observes requested cancellation.</exception>
    private async Task DeliverAsync(Registration registration, Invocation invocation,
        Func<object?, CancellationToken, Task> callback, object? value, CancellationToken token)
    {
        var previous = _current.Value;
        _current.Value = new Frame(invocation, previous);
        try
        {
            await callback(value, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            try
            {
                _onError?.Invoke(exception);
            }
            catch (Exception)
            {
                // Reporting must never affect delivery to other subscribers.
            }
        }
        finally
        {
            _current.Value = previous;
            lock (_gate)
            {
                registration.Active.Remove(invocation);
                if (registration.Callback == null && registration.Active.Count == 0)
                {
                    _registrations.Remove(registration);
                }
                invocation.Completion.TrySetResult();
            }
        }
    }

    /// <summary>Removes a subscription from future delivery while retaining any active callbacks.</summary>
    /// <param name="registration">Subscription to detach while holding the hub lock.</param>
    private void Detach(Registration registration)
    {
        if (registration.EventType != null)
        {
            var handlers = _subscribers[registration.EventType];
            handlers.Remove(registration);
            if (handlers.Count == 0)
            {
                _subscribers.Remove(registration.EventType);
            }
            registration.EventType = null;
            registration.Callback = null;
        }
        if (registration.Active.Count == 0)
        {
            _registrations.Remove(registration);
        }
    }

    /// <summary>Waits for active callbacks except those in the calling invocation chain.</summary>
    /// <param name="items">Subscriptions whose invocation markers are read while holding the hub lock.</param>
    /// <returns>A task completed after all selected callbacks finish.</returns>
    private Task Drain(IEnumerable<Registration> items)
    {
        var self = new HashSet<Invocation>();
        for (var frame = _current.Value; frame != null; frame = frame.Parent)
        {
            self.Add(frame.Invocation);
        }
        return Task.WhenAll(items.SelectMany(item => item.Active)
            .Where(invocation => !self.Contains(invocation)).Select(invocation => invocation.Completion.Task).ToArray());
    }

    /// <summary>Detaches all subscribers and drains callbacks already in progress.
    /// When called within a callback, its current invocation chain is excluded to avoid self-deadlock.</summary>
    /// <returns>An operation that completes after outstanding callbacks outside the calling chain finish.</returns>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _disposed = true;
            var snapshot = _registrations.ToArray();
            foreach (var registration in snapshot)
            {
                Detach(registration);
            }
            return new ValueTask(Drain(snapshot));
        }
    }

    /// <summary>Owns a detachable subscription and the invocations that must be drained on disposal.</summary>
    /// <param name="owner">Hub that synchronizes subscription lifetime.</param>
    /// <param name="eventType">Exact type accepted by this subscription.</param>
    /// <param name="callback">Type-erased callback used for event delivery.</param>
    private sealed class Registration(AmiEventHub owner, Type eventType, Func<object?, CancellationToken, Task> callback) : IDisposable, IAsyncDisposable
    {
        /// <summary>Subscribed event type, cleared when detached.</summary>
        internal Type? EventType = eventType;
        /// <summary>Callback retained only while the subscription is attached.</summary>
        internal Func<object?, CancellationToken, Task>? Callback = callback;
        /// <summary>Invocations that have begun delivery and have not completed cleanup.</summary>
        internal readonly HashSet<Invocation> Active = new();

        /// <inheritdoc />
        public void Dispose()
        {
            lock (owner._gate)
            {
                owner.Detach(this);
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            lock (owner._gate)
            {
                owner.Detach(this);
                return new ValueTask(owner.Drain(new[] { this }));
            }
        }
    }

    /// <summary>Tracks completion of a single callback for asynchronous subscription draining.</summary>
    private sealed class Invocation
    {
        /// <summary>Signals callback cleanup without running drain continuations under the hub lock.</summary>
        internal readonly TaskCompletionSource Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Links an invocation to its asynchronous calling chain.</summary>
    /// <param name="Invocation">Current callback marker.</param>
    /// <param name="Parent">Calling callback frame, if delivery is nested.</param>
    private sealed record Frame(Invocation Invocation, Frame? Parent);

    /// <summary>Accepts subscriptions and publications without retaining or invoking handlers.</summary>
    private sealed class NullEvents : IGXAmiEvents, IDisposable, IAsyncDisposable
    {
        /// <inheritdoc />
        public IDisposable Subscribe<T>(Func<T, CancellationToken, Task> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            return this;
        }

        /// <inheritdoc />
        public Task PublishAsync<T>(T value, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public void Dispose()
        {
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
