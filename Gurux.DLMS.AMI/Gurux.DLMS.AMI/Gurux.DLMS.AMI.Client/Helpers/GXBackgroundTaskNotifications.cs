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

using System.Text.Json;
using System.Globalization;
using System.Resources;
using Gurux.DLMS.AMI.Client.Rest;
using Gurux.DLMS.AMI.Client.Shared;
using Gurux.DLMS.AMI.Http;
using Gurux.DLMS.AMI.Shared;
using Gurux.DLMS.AMI.Shared.DTOs;
using Gurux.DLMS.AMI.Shared.DTOs.Enums;
using Gurux.DLMS.AMI.Shared.Rest;
using Gurux.UI.Components;
using Gurux.UI.Components.Enums;

namespace Gurux.DLMS.AMI.Client.Helpers;

/// <summary>Tracks notifications for update checks across page navigation, using each execution's RunId.</summary>
public sealed class GXBackgroundTaskNotifications : IDisposable
{
    /// <summary>Associates an accepted execution with its global notification.</summary>
    /// <param name="TaskId">Registered background operation used to validate completion messages.</param>
    /// <param name="Item">Notification retained while the execution is pending.</param>
    private sealed record Pending(string TaskId, GXNotificationItem Item);
    /// <summary>Submits checks and polls accepted execution status.</summary>
    private readonly HttpClient _http;
    /// <summary>Owns notifications that remain visible across page navigation.</summary>
    private readonly IGXNotificationService _notifications;
    /// <summary>Delivers terminal execution messages from the authenticated hub.</summary>
    private readonly IGXNotifier? _notifier;
    /// <summary>Cancels service-owned monitoring when the application scope ends.</summary>
    private readonly CancellationTokenSource _lifetime = new();
    /// <summary>Serializes notification ownership and completion-cache changes.</summary>
    private readonly Lock _gate = new();
    /// <summary>Accepted executions indexed by their server-assigned identifiers.</summary>
    private readonly Dictionary<Guid, Pending> _active = [];
    /// <summary>Notifications awaiting a server queue acknowledgement.</summary>
    private readonly Dictionary<Guid, GXNotificationItem> _pending = [];
    /// <summary>Early hub completions retained until queue acknowledgement is associated.</summary>
    private readonly Dictionary<Guid, GXBackgroundTaskStatus> _completed = [];
    /// <summary>Insertion order used to bound retained early completions.</summary>
    private readonly Queue<Guid> _completionOrder = [];
    /// <summary>Prevents late monitoring callbacks from publishing after disposal.</summary>
    private bool _disposed;

    /// <summary>Localized messages for queue and background-check failures.</summary>
    private static readonly ResourceManager _messages = new("Gurux.DLMS.AMI.Client.Properties.BackgroundTaskNotifications", typeof(GXBackgroundTaskNotifications).Assembly);

    /// <summary>Notifies open script-template views after a service-monitored check succeeds, including without a hub connection.</summary>
    public event Action? ScriptCheckCompleted;

    /// <summary>Notifies open update views after a full catalog check succeeds, including without a hub connection.</summary>
    public event Action? UpdateCheckCompleted;

    /// <summary>Notifies open manufacturer-template views after discovery succeeds, including without a hub connection.</summary>
    public event Action? ManufacturerCheckCompleted;

    /// <summary>Subscribes independently of the page that starts an update check.</summary>
    /// <param name="http">HTTP client used to submit checks and read execution status.</param>
    /// <param name="notifications">Global notification service shared across pages.</param>
    /// <param name="services">Application services providing the optional authenticated hub notifier.</param>
    public GXBackgroundTaskNotifications(HttpClient http, IGXNotificationService notifications, IServiceProvider services)
    {
        _http = http;
        _notifications = notifications;
        _notifier = services.GetService<IGXNotifier>();
        _notifier?.On<IEnumerable<GXTarget>>(this, nameof(IGXHubEvents.OnUpdate), OnUpdated);
    }

    /// <summary>Queues manufacturer discovery and monitors completion independently of the initiating page.</summary>
    /// <param name="token">Cancels submission before the server acknowledges the queued execution.</param>
    /// <returns>The accepted background execution identifier.</returns>
    public async Task<Guid> CheckManufacturersAsync(CancellationToken token = default)
    {
        var runId = await StartAsync("update.manufacturers", Properties.Resources.Manufacturers, GXProgress.CheckingManufacturers,
            async ct => (await _http.PostAsJson<CheckManufacturerResponse>("api/Manufacturer/Check", new CheckManufacturer(), ct)).RunId, token);
        _ = ObserveCheckAsync(runId, "update.manufacturers", () => ManufacturerCheckCompleted?.Invoke());
        return runId;
    }

    /// <summary>Queues a module version check and tracks its notification.</summary>
    /// <param name="token">Cancels submission before the server acknowledges the queued execution.</param>
    /// <returns>The accepted background execution identifier.</returns>
    public Task<Guid> CheckModulesAsync(CancellationToken token = default) => StartAsync(
        "update.modules", Properties.Resources.ModulesTitle, GXProgress.CheckingNewVersions,
        async ct => (await _http.PostAsJson<CheckModuleResponse>("api/Module/Check", new CheckModule(), ct)).RunId, token);

    /// <summary>Queues an agent version check and tracks its notification.</summary>
    /// <param name="token">Cancels submission before the server acknowledges the queued execution.</param>
    /// <returns>The accepted background execution identifier.</returns>
    public Task<Guid> CheckAgentsAsync(CancellationToken token = default) => StartAsync(
        "update.agents", Properties.Resources.Agents, GXProgress.CheckingNewVersions,
        async ct => (await _http.PostAsJson<CheckModuleResponse>("api/Agent/Check", new CheckModule(), ct)).RunId, token);

    /// <summary>Queues script catalog discovery and monitors its global notification independently of the initiating page.</summary>
    /// <param name="token">Cancels submission before the server acknowledges the queued execution.</param>
    /// <returns>The accepted execution identifier without waiting for catalog discovery to finish.</returns>
    public Task<Guid> CheckScriptsAsync(CancellationToken token = default) => CheckCatalogAsync(Properties.Resources.Scripts, token);

    /// <summary>Queues full catalog discovery and monitors its global notification independently of the Updates page.</summary>
    /// <param name="token">Cancels submission before the server acknowledges the queued execution.</param>
    /// <returns>The accepted execution identifier without waiting for discovery to finish.</returns>
    public Task<Guid> CheckUpdatesAsync(CancellationToken token = default) => CheckCatalogAsync(Properties.Resources.AvailableUpdates, token);

    /// <summary>Queues the shared update discovery operation with the initiating view's localized title.</summary>
    /// <param name="title">Title identifying the check in global notifications.</param>
    /// <param name="token">Cancels submission before acknowledgement.</param>
    /// <returns>The accepted execution identifier.</returns>
    private async Task<Guid> CheckCatalogAsync(string title, CancellationToken token)
    {
        var runId = await StartAsync("update", title, GXProgress.CheckingNewVersions,
            async ct => (await _http.PostAsJson<GXAvailableUpdatesResponse>("api/Update/Check", new { }, ct)).RunId, token);
        _ = ObserveCheckAsync(runId, "update", OnCatalogCheckCompleted);
        return runId;
    }

    /// <summary>Refreshes script-template and update views after their shared discovery operation succeeds.</summary>
    private void OnCatalogCheckCompleted()
    {
        ScriptCheckCompleted?.Invoke();
        UpdateCheckCompleted?.Invoke();
    }

    /// <summary>Clears or updates accepted check feedback after completion, even when the initiating page has been disposed.</summary>
    /// <param name="runId">Accepted catalog discovery execution.</param>
    /// <param name="taskId">Registered background task expected in completion responses.</param>
    /// <param name="completed">Notifies subscribed views after successful discovery.</param>
    /// <returns>A task that completes after monitoring finishes or the application scope is disposed.</returns>
    private async Task ObserveCheckAsync(Guid runId, string taskId, Action completed)
    {
        try
        {
            while (true)
            {
                try
                {
                    await WaitForCompletionAsync(runId, taskId, _lifetime.Token);
                    break;
                }
                catch (HttpRequestException)
                {
                    // Accepted server work continues through a temporary connection failure.
                    await Task.Delay(TimeSpan.FromSeconds(1), _lifetime.Token);
                }
                catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
                {
                    // An HTTP timeout must not cancel application-owned completion tracking.
                    await Task.Delay(TimeSpan.FromSeconds(1), _lifetime.Token);
                }
            }
            if (!_disposed)
            {
                completed();
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                // Terminal server failures were already reported by Finish. Transport failures still own an active notification.
                if (!_disposed && _active.Remove(runId, out var tracked))
                {
                    _notifications.Add(tracked.Item with { Level = NotificationLevel.Error, Description = error.Message });
                }
            }
        }
    }

    /// <summary>Waits for a queued check, including when hub notifications are unavailable.</summary>
    /// <param name="runId">Accepted background execution identity.</param>
    /// <param name="taskId">Expected registered task identity.</param>
    /// <param name="token">Cancels this wait without cancelling the accepted server execution.</param>
    /// <returns>A task that completes when the execution succeeds.</returns>
    /// <exception cref="InvalidOperationException">The status is invalid or the execution fails or is cancelled.</exception>
    public async Task WaitForCompletionAsync(Guid runId, string taskId, CancellationToken token = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        while (true)
        {
            cancellation.Token.ThrowIfCancellationRequested();
            GXBackgroundTaskStatus? status;
            lock (_gate)
            {
                _completed.TryGetValue(runId, out status);
            }
            status ??= await _http.GetAsJsonAsync<GXBackgroundTaskStatus>($"api/BackgroundTask/Status/{runId:D}", cancellation.Token);
            if (status == null || status.RunId != runId || status.TaskId != taskId)
            {
                throw new InvalidOperationException(Properties.Resources.UpdateInformationUnavailable);
            }
            if (status.State is BackgroundTaskState.Succeeded or BackgroundTaskState.Failed or BackgroundTaskState.Cancelled)
            {
                lock (_gate)
                {
                    Finish(status);
                }
                if (status.State != BackgroundTaskState.Succeeded)
                {
                    throw new InvalidOperationException(status.Error ?? Properties.Resources.UpdateInformationUnavailable);
                }
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(1), cancellation.Token);
        }
    }

    /// <summary>Creates global pending feedback and associates it with the server's queue acknowledgement.</summary>
    /// <param name="taskId">Registered background operation being submitted.</param>
    /// <param name="title">Localized operation title.</param>
    /// <param name="message">Localized pending-operation description.</param>
    /// <param name="start">Submission callback returning the accepted execution identity.</param>
    /// <param name="token">Cancels submission before acknowledgement.</param>
    /// <returns>The accepted execution identifier.</returns>
    /// <exception cref="InvalidOperationException">The server does not return a unique nonempty execution identity.</exception>
    private async Task<Guid> StartAsync(string taskId, string title, string message,
        Func<CancellationToken, Task<Guid?>> start, CancellationToken token)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        cancellation.Token.ThrowIfCancellationRequested();
        var item = new GXNotificationItem(NotificationLevel.Information, title, message,
            "background-task:pending:" + Guid.NewGuid(), true, NotificationScope.Global);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _pending.Add(item.Id, item);
            _notifications.Add(item);
        }
        try
        {
            var runId = await start(cancellation.Token);
            if (runId is null || runId == Guid.Empty)
            {
                throw new InvalidOperationException(Message("MissingExecutionId"));
            }
            lock (_gate)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(_disposed, this);
                _pending.Remove(item.Id);
                var tracked = new Pending(taskId, item with { Key = "background-task:" + runId.Value.ToString("D") });
                if (!_active.TryAdd(runId.Value, tracked))
                {
                    throw new InvalidOperationException(Message("DuplicateExecutionId"));
                }
                // Keep the same notification identity when associating the server's run ID.
                _notifications.Add(tracked.Item);
                if (_completed.TryGetValue(runId.Value, out var completed) && completed.TaskId == taskId)
                {
                    Finish(completed);
                }
            }
            return runId.Value;
        }
        catch
        {
            lock (_gate)
            {
                _pending.Remove(item.Id);
                _notifications.Remove(item.Id);
            }
            throw;
        }
    }

    /// <summary>Processes terminal hub messages while tolerating completions that arrive before HTTP acknowledgement.</summary>
    /// <param name="items">Authenticated update targets delivered by the shared notifier.</param>
    private void OnUpdated(IEnumerable<GXTarget> items)
    {
        foreach (var item in items.Where(i => i.Type == GXConfigurationPolicies.Cron && i.Id == GXCronNotifications.Completed))
        {
            if (string.IsNullOrWhiteSpace(item.Settings))
            {
                continue;
            }
            GXBackgroundTaskStatus? status;
            try
            { status = JsonSerializer.Deserialize<GXBackgroundTaskStatus>(item.Settings); }
            catch (JsonException) { continue; }
            if (status == null || status.RunId == Guid.Empty ||
                status.TaskId is not ("update" or "update.manufacturers" or "update.modules" or "update.agents") ||
                status.State is not (BackgroundTaskState.Succeeded or BackgroundTaskState.Failed or BackgroundTaskState.Cancelled))
            {
                continue;
            }
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                // Completion can arrive before the HTTP response containing the execution ID.
                // Bound the retained early/duplicate completion snapshots.
                if (_completed.TryAdd(status.RunId, status))
                {
                    _completionOrder.Enqueue(status.RunId);
                    while (_completionOrder.Count > 256)
                    {
                        _completed.Remove(_completionOrder.Dequeue());
                    }
                }
                Finish(status);
            }
        }
    }

    /// <summary>Clears successful execution feedback or retains a single global failure notification.</summary>
    /// <param name="status">Terminal status whose task identity must match the tracked execution.</param>
    private void Finish(GXBackgroundTaskStatus status)
    {
        if (!_active.TryGetValue(status.RunId, out var tracked) || tracked.TaskId != status.TaskId)
        {
            return;
        }
        _active.Remove(status.RunId);
        _notifications.Remove(tracked.Item.Id);
        if (status.State == BackgroundTaskState.Succeeded)
        {
            return;
        }
        var description = status.State == BackgroundTaskState.Cancelled
            ? Message("CheckCancelled")
            : status.Error ?? Message("CheckFailed");
        _notifications.Add(tracked.Item with
        {
            Level = status.State == BackgroundTaskState.Cancelled ? NotificationLevel.Warning : NotificationLevel.Error,
            Description = description
        });
    }

    /// <summary>Looks up a complete localized queue or monitoring message.</summary>
    /// <param name="key">Resource key identifying the message.</param>
    /// <returns>The message in the current UI culture.</returns>
    private static string Message(string key) => _messages.GetString(key, CultureInfo.CurrentUICulture)!;

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            foreach (var item in _pending.Values.Concat(_active.Values.Select(p => p.Item)))
            {
                _notifications.Remove(item.Id);
            }
            _active.Clear();
            _pending.Clear();
            _completed.Clear();
            _completionOrder.Clear();
        }
        ScriptCheckCompleted = null;
        UpdateCheckCompleted = null;
        ManufacturerCheckCompleted = null;
        _notifier?.RemoveListener(this);
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
