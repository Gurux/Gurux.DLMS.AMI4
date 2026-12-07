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

using Gurux.DLMS.AMI.Shared.DIs;
using System.Security.Claims;
using System.Globalization;
using Gurux.DLMS.AMI.Http;
using Gurux.DLMS.AMI.Module;
using Gurux.DLMS.AMI.Module.Enums;
using Gurux.DLMS.AMI.Shared;
using Gurux.DLMS.AMI.Shared.DTOs.Module;

namespace Gurux.DLMS.AMI.Server.Module;

/// <summary>Prepares catalog packages and installs their required modules before the requested module.</summary>
/// <param name="repository">Catalog repository enforcing visibility and installation permissions.</param>
/// <param name="modules">Module service applying downloaded packages and runtime changes.</param>
/// <param name="client">HTTP client used to download release archives.</param>
/// <param name="installed">Callback recording a completed first-time installation.</param>
/// <param name="inspect">Optional archive inspector for package compatibility metadata.</param>
internal sealed class GXModuleCatalogInstaller(IModuleRepository repository, IGXModuleService modules, HttpClient client,
    Func<GXModule, CancellationToken, Task> installed,
    Func<string, string, CancellationToken, GXModuleInstallCandidate>? inspect = null)
{
    /// <summary>Downloaded catalog release and the inspected module identity used by the installation plan.</summary>
    /// <param name="Module">Persisted catalog module selected by the user or a dependency.</param>
    /// <param name="Release">Selected catalog release supplying the archive and version.</param>
    /// <param name="Zip">Downloaded archive retained until installation completes.</param>
    /// <param name="Candidate">Inspected dependency and compatibility metadata.</param>
    private sealed record Package(GXModule Module, GXModuleVersion Release, string Zip, GXModuleInstallCandidate Candidate);

    /// <summary>Downloads a dependency-compatible release plan and installs or replaces its modules in the running host.</summary>
    /// <param name="user">Principal whose permissions govern catalog and module access.</param>
    /// <param name="id">Requested module identity.</param>
    /// <param name="versionId">Selected release, or null to select the latest eligible release.</param>
    /// <param name="cancellationToken">Cancels download and installation.</param>
    /// <returns>False because successful installation does not require a host restart.</returns>
    /// <exception cref="InvalidOperationException">A release is invalid or installation fails.</exception>
    /// <exception cref="AmiModuleDependencyException">Required modules cannot satisfy the release dependencies.</exception>
    public async Task<bool> InstallAsync(ClaimsPrincipal user, string id, Guid? versionId, CancellationToken cancellationToken)
    {
        string directory = Path.Combine(Path.GetTempPath(), "GuruxCatalogInstall", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var packages = new Dictionary<string, Package>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var rootModule = await repository.ReadAsync(id, null, cancellationToken);
            var rootRelease = versionId.HasValue ? rootModule.Versions?.SingleOrDefault(v => v.Id == versionId.Value) :
                GXModuleInstallPlanner.SelectVersion(rootModule.Versions ?? [], new(AmiModuleDependencyKind.Module, id), false);
            if (rootRelease == null || rootRelease.Enabled == false || string.IsNullOrWhiteSpace(rootRelease.Url) || string.IsNullOrWhiteSpace(rootRelease.FileName))
                {
                throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, GXModuleService.LiveUpdateMessage("ModuleUpdateInvalidVersion"), id));
            }
            var root = await DownloadAsync(rootModule, rootRelease, directory, packages, cancellationToken);
            var active = modules.GetManifests().Where(m => m.Enabled && m.State == AmiModuleState.Active &&
                GXReleaseVersionComparer.TryNormalize(m.CompatibilityVersion, out _))
                .ToDictionary(m => m.Id, m => m.CompatibilityVersion, StringComparer.OrdinalIgnoreCase);
            var plan = await GXModuleInstallPlanner.PlanAsync(root.Candidate, active, async (requirement, token) =>
            {
                // Repository reads enforce the installer's visibility and resource policies for every dependency.
                var module = await repository.ReadAsync(requirement.Id, null, token);
                if (GXModuleInstallPlanner.IsExplicitlyDisabled(module))
                    {
                    throw new AmiModuleDependencyException(string.Format(CultureInfo.CurrentCulture, GXModuleService.LiveUpdateMessage("ModuleUpdateDependencyDisabled"), module.Id, id));
                }
                var release = GXModuleInstallPlanner.SelectVersion(module.Versions ?? [], requirement, rootRelease.Prerelease);
                return release == null ? null : (await DownloadAsync(module, release, directory, packages, token)).Candidate;
            }, cancellationToken);
            if (plan.Any(candidate => GXModuleInstallPlanner.IsInstalled(packages[candidate.Id].Module)))
            {
                await modules.QueueModuleUpdatesAsync([.. plan.Select(candidate =>
                {
                    var package = packages[candidate.Id];
                    return new GXModuleUpdatePackage(candidate.Id, package.Release.Number!, package.Zip,
                        package.Module.ReleaseVersion ?? package.Module.Version, package.Module.Name);
                })], cancellationToken);
                return false;
            }
            foreach (var candidate in plan)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var package = packages[candidate.Id];
                if (!string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    var current = await repository.ReadAsync(candidate.Id, null, cancellationToken);
                    if (GXModuleInstallPlanner.IsExplicitlyDisabled(current))
                        {
                        throw new AmiModuleDependencyException(string.Format(CultureInfo.CurrentCulture, GXModuleService.LiveUpdateMessage("ModuleUpdateDependencyDisabled"), candidate.Id, id));
                    }
                }
                try
                {
                    var item = (await modules.AddModuleAsync(user, package.Zip, cancellationToken, candidate.Id)).Single();
                    if (!string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase) && modules.GetManifest(candidate.Id)?.State != AmiModuleState.Active)
                        {
                        throw new AmiModuleDependencyException(string.Format(CultureInfo.CurrentCulture, GXModuleService.LiveUpdateMessage("ModuleUpdateDependencyNotActive"), candidate.Id));
                    }
                    item.AvailableVersion = package.Module.AvailableVersion;
                    item.ReleaseVersion = package.Release.Number;
                    await repository.UpsertAsync(item, null, cancellationToken);
                    await installed(item, cancellationToken);
                }
                catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException
                    and not GXAmiForbiddenException and not GXAmiNotFoundException)
                {
                    throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, GXModuleService.LiveUpdateMessage("ModuleUpdateInstallFailed"), candidate.Id, error.Message), error);
                }
            }
            return false;
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    /// <summary>Downloads and inspects a release archive before any running modules are stopped.</summary>
    /// <param name="module">Catalog module declaring the expected package identity.</param>
    /// <param name="release">Release containing the archive URL and version.</param>
    /// <param name="directory">Temporary directory retaining downloaded archives until installation finishes.</param>
    /// <param name="packages">Prepared packages indexed by module identity.</param>
    /// <param name="token">Cancels the HTTP request and archive copy.</param>
    /// <returns>The downloaded and inspected package.</returns>
    /// <exception cref="InvalidOperationException">The catalog URL is invalid.</exception>
    private async Task<Package> DownloadAsync(GXModule module, GXModuleVersion release, string directory,
        Dictionary<string, Package> packages, CancellationToken token)
    {
        if (!Uri.TryCreate(release.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, GXModuleService.LiveUpdateMessage("ModuleUpdateInvalidPackageUrl"), module.Id));
        }
        string zip = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".zip");
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        await response.EnsureSuccessAsync(token);
        await using (var stream = File.Create(zip))
        {
            await response.Content.CopyToAsync(stream, token);
        }
        var package = new Package(module, release, zip, (inspect ?? GXModuleService.InspectPackage)(zip, module.Id, token));
        packages[module.Id] = package;
        return package;
    }

}




