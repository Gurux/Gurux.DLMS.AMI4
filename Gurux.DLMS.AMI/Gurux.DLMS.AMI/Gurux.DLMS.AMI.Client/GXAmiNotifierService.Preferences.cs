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

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gurux.DLMS.AMI.Client.Helpers;
using Gurux.UI.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace Gurux.DLMS.AMI.Client;

public partial class GXAmiNotifierService
{
    /// <summary>Pairs a server validator with the exact settings it describes.</summary>
    /// <typeparam name="T">Type of the cached preference payload.</typeparam>
    /// <param name="Version">Quoted entity tag supplied by the preference endpoint.</param>
    /// <param name="Value">Previously validated settings for this user and server.</param>
    private sealed record Preference<T>(string Version, T Value);

    /// <summary>Stops preference requests owned by the current connection.</summary>
    private void CancelStartupPreferences()
    {
        _startupCancellation?.Cancel();
        _startupCancellation?.Dispose();
        _startupCancellation = null;
    }

    /// <summary>Observes background refresh completion without delaying SignalR readiness.</summary>
    /// <param name="http">Client for the authenticated AMI API.</param>
    /// <param name="token">Cancels work when the connection stops.</param>
    /// <returns>A task that completes after refresh or cancellation.</returns>
    private async Task RefreshStartupPreferencesAsync(HttpClient http, CancellationToken token)
    {
        try
        {
            await MeasureStartupAsync("Preferences", () => RefreshNotificationsAsync(http, token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The connection was closed during startup.
        }
    }

    /// <summary>Separates browser preferences by server and authenticated claims.</summary>
    /// <param name="http">Client whose base address identifies the server.</param>
    /// <returns>Browser storage and its partition, or no storage when the user cannot be identified.</returns>
    private async Task<(IGXLocalStorage? Storage, string Group)> GetPreferenceCacheAsync(HttpClient http)
    {
        try
        {
            var auth = _services.GetService<AuthenticationStateProvider>();
            if (auth != null && http.BaseAddress != null)
            {
                var user = (await auth.GetAuthenticationStateAsync()).User;
                if (user.Identity?.IsAuthenticated == true && (user.FindFirst("sub") != null ||
                    user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier) != null || !string.IsNullOrEmpty(user.Identity.Name)))
                {
                    return (_services.GetService<IGXLocalStorage>(), "ami-notifications:v1:" +
                        Uri.EscapeDataString(http.BaseAddress.AbsoluteUri) + ":" + GXClientAuthorizationCache.UserKey(user));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Cannot identify the notification cache partition.");
        }
        return (null, string.Empty);
    }

    /// <summary>Restores a preference immediately and revalidates it independently of other settings.</summary>
    /// <typeparam name="T">Type returned by the preference endpoint.</typeparam>
    /// <param name="http">Client for the authenticated AMI API.</param>
    /// <param name="cache">User-specific browser storage partition.</param>
    /// <param name="path">Relative endpoint and storage key.</param>
    /// <param name="apply">Updates active notification settings.</param>
    /// <param name="fallback">Safe default if the user has lost access.</param>
    /// <param name="token">Cancels the request on timeout or shutdown.</param>
    /// <returns>A task that completes after applying any changes and persisting their version.</returns>
    private async Task RefreshPreferenceAsync<T>(HttpClient http, (IGXLocalStorage? Storage, string Group) cache,
        string path, Func<T, Task> apply, T fallback, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cache.Storage != null)
        {
            try
            {
                var json = await cache.Storage.GetValueAsync(cache.Group, path);
                var saved = json == null ? null : JsonSerializer.Deserialize<Preference<T>>(json);
                if (saved != null && saved.Value != null && EntityTagHeaderValue.TryParse(saved.Version, out var tag)
                    && tag.Tag != "*")
                {
                    token.ThrowIfCancellationRequested();
                    await apply(saved.Value);
                    request.Headers.IfNoneMatch.Add(tag);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "Cannot restore preferences for {Path}.", path);
            }
        }

        var started = Stopwatch.GetTimestamp();
        using var response = await http.SendAsync(request, token);
        _logger.LogInformation("Notification request {Path} returned {Status} in {ElapsedMs} ms.",
            path, (int)response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        token.ThrowIfCancellationRequested();
        if (response.StatusCode == HttpStatusCode.NotModified && request.Headers.IfNoneMatch.Count != 0)
        {
            return;
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            await apply(fallback);
            if (cache.Storage != null)
            {
                await cache.Storage.RemoveAsync(cache.Group, path);
            }
            return;
        }

        response.EnsureSuccessStatusCode();
        var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken: token)
            ?? throw new JsonException("Missing notification preference payload.");
        token.ThrowIfCancellationRequested();
        await apply(value);
        if (cache.Storage != null && response.Headers.ETag is { } version)
        {
            try
            {
                await cache.Storage.SetValueAsync(cache.Group, path,
                    JsonSerializer.Serialize(new Preference<T>(version.ToString(), value)));
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Cannot persist preferences for {Path}.", path);
            }
        }
    }
}
