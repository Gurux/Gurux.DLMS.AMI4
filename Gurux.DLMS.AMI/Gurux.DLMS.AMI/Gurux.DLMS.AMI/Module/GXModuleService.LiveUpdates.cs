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

using System.Globalization;
using Gurux.DLMS.AMI.Module.Enums;
using Gurux.DLMS.AMI.Server.Module;
using Gurux.DLMS.AMI.Shared.DTOs.Enums;
using Gurux.DLMS.AMI.Shared.DTOs.Module;
using Gurux.Service.Orm;

namespace Gurux.DLMS.AMI.Module;

/// <summary>Coordinates module discovery, installation, persistent configuration, and pending update recovery.</summary>
internal sealed partial class GXModuleService
{
    /// <summary>Localized diagnostics for module update and recovery operations.</summary>
    private static readonly System.Resources.ResourceManager _liveUpdateResources = new("Gurux.DLMS.AMI.Properties.ModuleUpdates", typeof(GXModuleService).Assembly);

    /// <summary>Serializes module mutations with the stop, replacement and recovery phases of live updates.</summary>
    private readonly SemaphoreSlim _moduleChanges = new(1, 1);

    /// <summary>Owns one acquired module mutation gate until the enclosing operation completes.</summary>
    /// <param name="gate">Acquired synchronization gate released by disposal.</param>
    private sealed class ModuleChangeLease(SemaphoreSlim gate) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose() => gate.Release();
    }

    /// <summary>Acquires exclusive access to module lifecycle and package mutations.</summary>
    /// <param name="token">Cancels the wait before a mutation begins.</param>
    /// <returns>A lease that releases exclusive access when disposed.</returns>
    private async Task<IDisposable> LockModuleChangesAsync(CancellationToken token)
    {
        await _moduleChanges.WaitAsync(token);
        return new ModuleChangeLease(_moduleChanges);
    }

    /// <summary>Reads a complete localized module update diagnostic from the existing server resources.</summary>
    /// <param name="key">Resource key identifying the complete diagnostic sentence.</param>
    /// <returns>The diagnostic in the current UI culture.</returns>
    internal static string LiveUpdateMessage(string key) =>
        _liveUpdateResources.GetString(key, CultureInfo.CurrentUICulture)!;

    /// <summary>Applies an accepted update outside the originating middleware or module invocation lease.</summary>
    /// <remarks>The retained journal makes the accepted operation recoverable if the host exits before it completes.</remarks>
    /// <param name="batchId">Identity of the accepted batch, preventing a cancelled request from applying a later batch.</param>
    /// <param name="invocationCompletion">Completes after the originating request and enclosing module leases have returned.</param>
    private void ScheduleLiveModuleUpdates(Guid batchId, Task invocationCompletion)
    {
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await invocationCompletion;
                    await ApplyLiveModuleUpdatesAsync(batchId, CancellationToken.None);
                }
                catch (Exception error)
                {
                    _logger.LogError(error, "Deferred live module update failed; its recovery journal is retained");
                }
            });
        }
    }

    /// <summary>Applies a retained update batch to the running host, restoring predecessor generations on failure.</summary>
    /// <param name="batchId">Identity of the accepted update batch.</param>
    /// <param name="token">Cancels preparation and activation; recovery continues independently after shutdown begins.</param>
    /// <returns>A task that completes after installation or safe predecessor recovery.</returns>
    /// <exception cref="InvalidOperationException">A generation cannot stop, activation fails, or recovery cannot finish safely.</exception>
    private async Task ApplyLiveModuleUpdatesAsync(Guid batchId, CancellationToken token)
    {
        try
        {
            await ApplyLiveModuleUpdatesCoreAsync(batchId, token);
        }
        catch
        {
            await _pendingUpdates.ExclusiveAsync(async ct =>
            {
                var pending = await _pendingUpdates.ReadAsync(ct);
                if (pending?.Id == batchId && pending.State == "PendingApply")
                {
                    pending.State = "Failed";
                    pending.Error = LiveUpdateMessage("ModuleUpdatePreparationFailed");
                    await _pendingUpdates.SaveAsync(pending, ct);
                }
                return true;
            }, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Serializes one accepted batch with module mutations and applies its durable replacement graph.</summary>
    /// <param name="batchId">Accepted batch identity that must still match the retained journal.</param>
    /// <param name="token">Cancels preflight validation and replacement activation.</param>
    /// <returns>A task that completes after application or predecessor recovery.</returns>
    private Task ApplyLiveModuleUpdatesCoreAsync(Guid batchId, CancellationToken token) => _pendingUpdates.ExclusiveAsync(async ct =>
    {
        using var mutation = await LockModuleChangesAsync(ct);
        var batch = await _pendingUpdates.ReadAsync(ct);
        if (batch?.Id != batchId || batch.State != "PendingApply")
        {
            return true;
        }
        var prepared = await ValidatePreparedGraphAsync(batch, ct);
        var affected = batch.RequiredActive.Concat(batch.Packages.Select(package => package.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previouslyActive = _runtime.GetManifests().Where(manifest => affected.Contains(manifest.Id))
            .Select(manifest => manifest.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await using (var connection = await _dbFactory.GetConnectionAsync(ct))
        {
            foreach (var id in affected)
            {
                var previous = await AmiModuleSettingsStorage.ReadModuleAsync(connection, id, ct)
                    ?? throw new InvalidOperationException(LiveUpdateMessage("ModuleUpdateRecordMissing"));
                batch.PreviousSettings[id] = previous.GetSettings();
                if (batch.Packages.FirstOrDefault(package => package.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } package)
                {
                    package.Previous = Snapshot(previous);
                }
            }
        }
        try
        {
            if (!await PrepareLiveSwitchAsync(_runtime, _pendingUpdates, batch, affected, ct))
            {
                _logger.LogWarning("Module batch {Id} requires a restart because cleanup is still running. No package was replaced.", batch.Id);
                return true;
            }
            await SelectPreparedPackagesAsync(batch, prepared, ct);
            await ActivateUpdatedModulesAsync(batch, affected, runUpdateLifecycle: true, ct);
            VerifyUpdatedModules(batch.RequiredActive);
            batch.State = "Succeeded";
            batch.Error = null;
            await _pendingUpdates.SaveAsync(batch, ct);
        }
        catch (Exception error)
        {
            _logger.LogError(error, "Live module batch {Id} failed; restoring predecessor packages", batch.Id);
            // A cancelled request must not leave the live graph stopped or partially replaced.
            if (!await StopUpdatedModulesAsync(_runtime, affected, allowFailed: true, CancellationToken.None))
            {
                // A partially activated graph must be rolled back before the next startup.
                throw new InvalidOperationException(LiveUpdateMessage("ModuleUpdateStopIncomplete"), error);
            }
            await RestorePredecessorsAsync(batch, CancellationToken.None);
            await ActivateUpdatedModulesAsync(batch, previouslyActive, runUpdateLifecycle: false, CancellationToken.None);
            VerifyUpdatedModules(previouslyActive);
            batch.State = "Failed";
            batch.Error = LiveUpdateMessage("ModuleUpdateFailedRestored");
            await _pendingUpdates.SaveAsync(batch, CancellationToken.None);
            if (error is OperationCanceledException)
            {
                throw;
            }
            throw new InvalidOperationException(batch.Error, error);
        }
        return true;
    }, token);

    /// <summary>Records the recovery boundary between draining old modules and changing installed packages.</summary>
    /// <param name="runtime">Runtime containing the old generations.</param>
    /// <param name="journal">Journal locked by the live update operation.</param>
    /// <param name="batch">Validated packages and predecessor snapshots.</param>
    /// <param name="affected">Modules and their affected consumers.</param>
    /// <param name="token">Cancels the live stop attempt.</param>
    /// <returns>True only after every old generation stopped and rollback data was durably recorded.</returns>
    internal static async Task<bool> PrepareLiveSwitchAsync(GXModuleRuntime runtime, GXModulePendingUpdates journal,
        GXModulePendingBatch batch, IEnumerable<string> affected, CancellationToken token)
    {
        // PendingApply remains safe across process exit while only the in-memory graph changes.
        bool stopped = await StopUpdatedModulesAsync(runtime, affected, allowFailed: false, token);
        batch.State = stopped ? "Applying" : "PendingRestart";
        await journal.SaveAsync(batch, CancellationToken.None);
        return stopped;
    }

    /// <summary>Stops affected consumers before providers without retrying a generation still draining calls.</summary>
    /// <param name="runtime">Host that owns the affected generations.</param>
    /// <param name="ids">Module identities selected for shutdown.</param>
    /// <param name="allowFailed">Allows failed replacement generations to finish cleanup during recovery.</param>
    /// <param name="token">Cancels waiting for generation cleanup.</param>
    /// <returns>False when the caller must defer package changes until a fresh process starts.</returns>
    /// <exception cref="InvalidOperationException">A previously healthy generation failed during cleanup.</exception>
    private static async Task<bool> StopUpdatedModulesAsync(GXModuleRuntime runtime, IEnumerable<string> ids,
        bool allowFailed, CancellationToken token)
    {
        foreach (var id in runtime.GetRemovalOrder(ids))
        {
            var previousState = runtime.GetManifest(id)?.State;
            AmiModuleState state;
            try
            {
                state = await runtime.StopAsync(id, cancellationToken: token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested &&
                runtime.GetState(id) == AmiModuleState.Stopping)
            {
                // A disconnected request must not retry a stop that is already in progress.
                return false;
            }
            if (state == AmiModuleState.Stopping)
            {
                return false;
            }
            if (state == AmiModuleState.Failed && previousState != AmiModuleState.Failed && !allowFailed)
            {
                throw new InvalidOperationException(LiveUpdateMessage("ModuleUpdateStopIncomplete"));
            }
        }
        return true;
    }

    /// <summary>Rejects activation that returned after an immediate background-service failure.</summary>
    /// <param name="ids">Modules required to be active before installation or recovery can complete.</param>
    /// <exception cref="InvalidOperationException">A required generation is no longer active.</exception>
    private void VerifyUpdatedModules(IEnumerable<string> ids)
    {
        if (ids.Any(id => _runtime.GetManifest(id)?.State != AmiModuleState.Active))
        {
            throw new InvalidOperationException(LiveUpdateMessage("ModuleUpdateActivationFailed"));
        }
    }

    /// <summary>Enables new installations while preserving the explicit disabled choice of an installed predecessor.</summary>
    /// <param name="previous">Deployment metadata captured before package selection.</param>
    /// <returns>True for first installations and predecessors that were not explicitly disabled.</returns>
    private static bool ShouldEnableUpdatedModule(GXModulePredecessor previous) =>
        !GXModuleInstallPlanner.IsExplicitlyDisabled(new GXModule
        {
            Enabled = previous.Enabled, Status = previous.Status, FileName = previous.FileName
        });

    /// <summary>Selects isolated replacement package directories and commits their metadata without changing deployment choices.</summary>
    /// <param name="batch">Durable journal containing predecessor deployment choices.</param>
    /// <param name="prepared">Inspected replacement packages indexed by module identity.</param>
    /// <param name="token">Cancels package selection before database commit.</param>
    /// <returns>A task that completes when replacement metadata has been committed.</returns>
    private async Task SelectPreparedPackagesAsync(GXModulePendingBatch batch, Dictionary<string, PreparedModule> prepared, CancellationToken token)
    {
        await using var connection = await _dbFactory.GetConnectionAsync(token);
        using var transaction = connection.BeginTransaction();
        foreach (var package in batch.Packages)
        {
            token.ThrowIfCancellationRequested();
            var candidate = prepared[package.Id];
            var destination = ManagedPath(package.Id, candidate.BinaryVersion + ".live-" + batch.Id.ToString("N"));
            ValidateManagedDirectory(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.Move(candidate.Directory, destination);
            var current = new GXModule(package.Id)
            {
                Name = candidate.Name, Description = candidate.Description, Icon = candidate.Icon,
                Protocols = candidate.Protocols, Type = candidate.Type, Version = candidate.BinaryVersion,
                ReleaseVersion = package.Version, Path = destination, FileName = candidate.FileName,
                Enabled = ShouldEnableUpdatedModule(package.Previous!), Status = ModuleStatus.Installed | ModuleStatus.Installable
            };
            connection.Update(transaction, GXUpdateArgs.Update(current, item => new
            {
                item.Name, item.Description, item.Icon, item.Protocols, item.Type, item.Version,
                item.ReleaseVersion, item.Path, item.FileName, item.Enabled, item.Status
            }));
        }
        transaction.Commit();
    }

    /// <summary>Activates enabled affected modules in dependency order and runs disabled replacements' update hooks without starting them.</summary>
    /// <param name="batch">Journal providing predecessor versions for update lifecycle callbacks.</param>
    /// <param name="ids">Module identities selected for activation or disabled replacement installation.</param>
    /// <param name="runUpdateLifecycle">Whether this is replacement activation rather than predecessor recovery.</param>
    /// <param name="token">Cancels candidate inspection and generation activation.</param>
    /// <returns>A task that completes when every selected generation has been processed.</returns>
    private async Task ActivateUpdatedModulesAsync(GXModulePendingBatch batch, IEnumerable<string> ids, bool runUpdateLifecycle, CancellationToken token)
    {
        var modules = new Dictionary<string, GXModule>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<GXModuleStartupCandidate>();
        await using var connection = await _dbFactory.GetConnectionAsync(token);
        foreach (var id in ids)
        {
            var stored = await AmiModuleSettingsStorage.ReadModuleAsync(connection, id, token)
                ?? throw new InvalidOperationException(LiveUpdateMessage("ModuleUpdateRecordMissing"));
            modules.Add(id, stored);
            if (stored.Enabled == true)
            {
                var (instance, context) = Load(ResolvePath(stored));
                try
                {
                    candidates.Add(_runtime.DescribeStartupCandidate(instance, stored.GetSettings()));
                }
                finally
                {
                    context.Unload();
                }
            }
        }
        var order = GXModuleStartupPlanner.Plan(candidates, _runtime.GetStartupProviders());
        foreach (var id in order.Select(candidate => candidate.Id).Concat(modules.Values.Where(item => item.Enabled != true).Select(item => item.Id)))
        {
            var stored = modules[id];
            var (instance, context) = Load(ResolvePath(stored));
            var predecessor = runUpdateLifecycle ? batch.Packages.FirstOrDefault(package => package.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Previous : null;
            await _runtime.ActivateAsync(instance, ResolvePath(stored), stored.Version ?? "0", stored.GetSettings(),
                () =>
                {
                    context.Unload();
                    return ValueTask.CompletedTask;
                }, token,
                beforeStart: predecessor == null ? null : (scope, ct) =>
                    GXModuleInstallPlanner.IsInstalled(new GXModule(id) { Status = predecessor.Status, FileName = predecessor.FileName })
                        ? instance.UpdateAsync(scope, predecessor.Version ?? "0", ct)
                        : instance.InstallAsync(scope, ct),
                start: stored.Enabled == true);
        }
    }
}
