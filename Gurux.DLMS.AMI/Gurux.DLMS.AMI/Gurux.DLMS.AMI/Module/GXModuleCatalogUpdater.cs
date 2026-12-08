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
using System.Security.Claims;
using Gurux.DLMS.AMI.Module;
using Gurux.DLMS.AMI.Module.Enums;
using Gurux.DLMS.AMI.Shared;
using Gurux.DLMS.AMI.Shared.DIs;
using Gurux.DLMS.AMI.Shared.DTOs.Enums;
using Gurux.DLMS.AMI.Shared.DTOs.Module;
using Gurux.DLMS.AMI.Shared.Rest;

namespace Gurux.DLMS.AMI.Server.Module;

/// <summary>Refreshes the catalog and prepares one dependency-resolved update batch for installed modules.</summary>
/// <param name="repository">Catalog repository enforcing the caller's module visibility and resource policies.</param>
/// <param name="modules">Existing live-update service retaining, validating and applying the complete package batch.</param>
/// <param name="client">HTTP transport for selected release archives.</param>
/// <param name="refreshCatalog">Forces fresh catalog synchronization before selecting installed updates.</param>
/// <param name="inspect">Optional archive inspector for dependency planning and isolated tests.</param>
internal sealed class GXModuleCatalogUpdater(IModuleRepository repository, IGXModuleService modules, HttpClient client,
    Func<CancellationToken, Task> refreshCatalog,
    Func<string, string, CancellationToken, GXModuleInstallCandidate>? inspect = null)
{
    /// <summary>Retains the archive and catalog record associated with one inspected package.</summary>
    /// <param name="Module">Catalog record supplying the installed predecessor version.</param>
    /// <param name="Release">Selected release supplying the new catalog version.</param>
    /// <param name="Zip">Downloaded archive retained until the update service copies it.</param>
    /// <param name="Candidate">Inspected module identity and dependency declarations.</param>
    private sealed record Package(GXModule Module, GXModuleVersion Release, string Zip, GXModuleInstallCandidate Candidate);

    /// <summary>Updates installed catalog modules with newer releases without depending on the page's selection, filters or paging.</summary>
    /// <param name="user">Principal initiating the operation through its authorized repository scope.</param>
    /// <param name="includePrereleases">Whether the page's selected release channel allows prereleases.</param>
    /// <param name="cancellationToken">Cancels catalog synchronization, downloads and update preparation.</param>
    /// <returns>The number of already installed modules selected for update, excluding newly required dependencies.</returns>
    /// <exception cref="AmiModuleDependencyException">No compatible combined dependency graph can be prepared.</exception>
    /// <exception cref="HttpRequestException">A release archive cannot be downloaded.</exception>
    public async Task<int> UpdateInstalledAsync(ClaimsPrincipal user, bool includePrereleases = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        await refreshCatalog(cancellationToken);
        var roots = new Dictionary<string, (GXModule Module, GXModuleVersion Release)>(StringComparer.OrdinalIgnoreCase);
        var visible = await repository.ListAsync(new ListModules { Index = 0, Count = 0 }, null, cancellationToken);
        foreach (var row in visible.Where(IsCatalogInstallation))
        {
            var module = await repository.ReadAsync(row.Id, null, cancellationToken);
            if (!IsCatalogInstallation(module))
            {
                continue;
            }
            var release = GXModuleInstallPlanner.SelectVersion(module.Versions ?? [],
                new(AmiModuleDependencyKind.Module, module.Id), includePrereleases);
            if (release != null && GXReleaseVersionComparer.Instance.Compare(release.Number, module.ReleaseVersion ?? module.Version) > 0)
            {
                roots.Add(module.Id, (module, release));
            }
        }
        if (roots.Count == 0)
        {
            return 0;
        }
        var directory = Directory.CreateTempSubdirectory("GuruxModuleUpdates-").FullName;
        var downloaded = new Dictionary<string, Package>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var active = modules.GetManifests().Where(manifest => manifest.Enabled && manifest.State == AmiModuleState.Active &&
                GXReleaseVersionComparer.TryNormalize(manifest.CompatibilityVersion, out _))
                .ToDictionary(manifest => manifest.Id, manifest => manifest.CompatibilityVersion, StringComparer.OrdinalIgnoreCase);
            foreach (var id in roots.Keys)
            {
                active.Remove(id);
            }
            // A synthetic root lets the existing planner intersect requirements across every selected update.
            string rootId = "Gurux.Internal.UpdateInstalled." + Guid.NewGuid().ToString("N");
            var root = new GXModuleInstallCandidate(rootId, "0.0.0",
                [.. roots.Select(item => new AmiModuleDependency(AmiModuleDependencyKind.Module, item.Key, item.Value.Release.Number))]);
            var plan = await GXModuleInstallPlanner.PlanAsync(root, active,
                (requirement, token) => ResolveAsync(requirement, roots, downloaded, directory, includePrereleases, token), cancellationToken);
            var packages = plan.Where(candidate => candidate.Id != rootId).Select(candidate => downloaded[candidate.Id]).ToArray();
            await modules.QueueModuleUpdatesAsync([.. packages.Select(package => new GXModuleUpdatePackage(
                package.Module.Id, package.Release.Number!, package.Zip,
                package.Module.ReleaseVersion ?? package.Module.Version, package.Module.Name))], cancellationToken);
            return roots.Count;
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Identifies installed catalog packages while preserving local and development builds.</summary>
    /// <param name="module">Module record whose installation is considered.</param>
    /// <returns>True when the module has an installed non-custom package.</returns>
    private static bool IsCatalogInstallation(GXModule module) => GXModuleInstallPlanner.IsInstalled(module) &&
        (module.Status.GetValueOrDefault() & ModuleStatus.CustomBuild) == 0;

    /// <summary>Resolves a required release and downloads its archive only once for the current plan selection.</summary>
    /// <param name="requirement">Combined version range required by selected module updates.</param>
    /// <param name="roots">Installed modules selected for explicit update.</param>
    /// <param name="downloaded">Most recently inspected release for each module identity.</param>
    /// <param name="directory">Temporary directory owned by this update operation.</param>
    /// <param name="includePrereleases">Whether prerelease packages are eligible.</param>
    /// <param name="token">Cancels repository reads and archive downloads.</param>
    /// <returns>The inspected compatible package, or null when no eligible release exists.</returns>
    /// <exception cref="AmiModuleDependencyException">A required installation is disabled or uses a custom build.</exception>
    /// <exception cref="InvalidDataException">Archive compatibility metadata differs from the selected release.</exception>
    private async Task<GXModuleInstallCandidate?> ResolveAsync(AmiModuleDependency requirement,
        Dictionary<string, (GXModule Module, GXModuleVersion Release)> roots, Dictionary<string, Package> downloaded,
        string directory, bool includePrereleases, CancellationToken token)
    {
        var module = roots.TryGetValue(requirement.Id, out var selected) ? selected.Module : await repository.ReadAsync(requirement.Id, null, token);
        if (!roots.ContainsKey(module.Id) && GXModuleInstallPlanner.IsExplicitlyDisabled(module))
        {
            throw new AmiModuleDependencyException(string.Format(CultureInfo.CurrentCulture,
                GXModuleService.LiveUpdateMessage("ModuleUpdateDisabledDependency"), module.Id));
        }
        if ((module.Status.GetValueOrDefault() & ModuleStatus.CustomBuild) != 0)
        {
            throw new AmiModuleDependencyException(string.Format(CultureInfo.CurrentCulture,
                GXModuleService.LiveUpdateMessage("ModuleUpdateCustomDependency"), module.Id));
        }
        var release = GXModuleInstallPlanner.SelectVersion(module.Versions ?? [], requirement, includePrereleases);
        if (release == null)
        {
            return null;
        }
        if (downloaded.TryGetValue(module.Id, out var existing) && existing.Release.Id == release.Id)
        {
            return existing.Candidate;
        }
        string zip = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".zip");
        using var response = await client.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using (var stream = File.Create(zip))
        {
            await response.Content.CopyToAsync(stream, token);
        }
        var candidate = (inspect ?? GXModuleService.InspectPackage)(zip, module.Id, token);
        if (GXReleaseVersionComparer.Instance.Compare(candidate.CompatibilityVersion, release.Number) != 0)
        {
            throw new InvalidDataException(GXModuleService.LiveUpdateMessage("ModuleUpdatePackageVersionMismatch"));
        }
        downloaded[module.Id] = new(module, release, zip, candidate);
        return candidate;
    }
}
