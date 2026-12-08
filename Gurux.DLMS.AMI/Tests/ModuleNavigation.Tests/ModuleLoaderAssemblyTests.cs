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

using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Reflection.Emit;
using Gurux.DLMS.AMI.Client.Helpers;
using Gurux.DLMS.AMI.Client;
using Gurux.DLMS.AMI.Module;
using Gurux.DLMS.AMI.Module.Enums;
using Gurux.DLMS.AMI.Shared.DTOs.Module;
using Microsoft.AspNetCore.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Gurux.DLMS.AMI.Testing;

/// <summary>Exercises runtime module loading with preloaded host dependencies and changing module binaries.</summary>
[TestClass]
public sealed class ModuleLoaderAssemblyTests
{
    /// <summary>Reuses the client's existing DLMS assembly instead of requesting a reload on every page visit.</summary>
    /// <returns>A task completing after the dynamic component has loaded.</returns>
    [TestMethod]
    public async Task HostDlmsDependencyDoesNotRequireReload()
    {
        var host = typeof(Gurux.DLMS.GXDLMSClient).Assembly;
        using var endpoint = new Assets(host);
        using var http = new HttpClient(endpoint) { BaseAddress = new Uri("https://ami.test/") };
        using var loader = new ModuleLoader(http);
        await loader.RefreshAsync();
        var component = await loader.GetExtensionTypeAsync(endpoint.ModuleId);
        Assert.IsNotNull(component);
        Assert.IsTrue(typeof(IComponent).IsAssignableFrom(component));
        Assert.IsFalse(loader.ReloadRequired);
    }

    /// <summary>Rejects preloaded assemblies that are not declared dependencies of the AMI client.</summary>
    /// <returns>A task completing after the unrelated dependency collision is rejected.</returns>
    [TestMethod]
    public async Task UnrelatedPreloadedDependencyStillRequiresReload()
    {
        using var endpoint = new Assets(typeof(ModuleLoaderAssemblyTests).Assembly);
        using var http = new HttpClient(endpoint) { BaseAddress = new Uri("https://ami.test/") };
        using var loader = new ModuleLoader(http);
        await loader.RefreshAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => loader.GetExtensionTypeAsync(endpoint.ModuleId));
        Assert.IsTrue(loader.ReloadRequired);
    }

    /// <summary>Still rejects a changed main module with the same assembly identity after its first load.</summary>
    /// <returns>A task completing after the reload guard is checked.</returns>
    [TestMethod]
    public async Task ChangedModuleStillRequiresReload()
    {
        using var endpoint = new Assets();
        using var http = new HttpClient(endpoint) { BaseAddress = new Uri("https://ami.test/") };
        using var loader = new ModuleLoader(http);
        await loader.RefreshAsync();
        Assert.IsNotNull(await loader.GetExtensionTypeAsync(endpoint.ModuleId));
        endpoint.ReplaceMain();
        await loader.RefreshAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => loader.GetExtensionTypeAsync(endpoint.ModuleId));
        Assert.IsTrue(loader.ReloadRequired);
    }

    /// <summary>Keeps the hash guard for module-private dependencies that are not static client references.</summary>
    /// <returns>A task completing after the changed private dependency is rejected.</returns>
    [TestMethod]
    public async Task ChangedPrivateDependencyStillRequiresReload()
    {
        using var endpoint = new Assets();
        endpoint.SetPrivateDependency(false);
        using var http = new HttpClient(endpoint) { BaseAddress = new Uri("https://ami.test/") };
        using var loader = new ModuleLoader(http);
        await loader.RefreshAsync();
        Assert.IsNotNull(await loader.GetExtensionTypeAsync(endpoint.ModuleId));
        endpoint.SetPrivateDependency(true);
        await loader.RefreshAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => loader.GetExtensionTypeAsync(endpoint.ModuleId));
        Assert.IsTrue(loader.ReloadRequired);
    }

    /// <summary>Emits an isolated component without requiring external module source projects.</summary>
    /// <param name="name">Unique or deliberately reused assembly name.</param>
    /// <param name="changed">Whether to add a field to change the binary content.</param>
    /// <returns>Managed PE bytes for the component assembly.</returns>
    private static byte[] ComponentBytes(string name, bool changed)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(name);
        var type = module.DefineType("Fixture.Component", TypeAttributes.Public, typeof(ComponentBase));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        if (changed)
        {
            type.DefineField("Changed", typeof(int), FieldAttributes.Public);
        }
        type.CreateType();
        using var stream = new MemoryStream();
        assembly.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Serves a real emitted module plus an optional preloaded host dependency.</summary>
    private sealed class Assets : HttpMessageHandler
    {
        /// <summary>Unique module identity used by both runtime metadata and assembly assets.</summary>
        public string ModuleId { get; } = "LoaderFixture" + Guid.NewGuid().ToString("N");

        /// <summary>Current module content bytes.</summary>
        private byte[] _main;

        /// <summary>Optional module-private dependency bytes used to verify change detection.</summary>
        private byte[]? _dependency;

        /// <summary>Optional dependency already loaded by the host.</summary>
        private readonly Assembly? _host;

        /// <summary>Versioned content identity supplied by the runtime manifest.</summary>
        private string _content = "first";

        /// <summary>Creates a unique unloaded component assembly and optional duplicate host asset.</summary>
        /// <param name="host">Host assembly redundantly shipped in a module package.</param>
        public Assets(Assembly? host = null)
        {
            _host = host;
            _main = ComponentBytes(ModuleId, false);
        }

        /// <summary>Changes the main module bytes while retaining its CLR assembly identity.</summary>
        public void ReplaceMain()
        {
            _main = ComponentBytes(ModuleId, true);
            _content = "second";
        }

        /// <summary>Adds or updates a private dependency without changing its assembly identity.</summary>
        /// <param name="changed">Whether to emit different bytes under the same dependency name.</param>
        public void SetPrivateDependency(bool changed)
        {
            _dependency = ComponentBytes(ModuleId + "Dependency", changed);
            _content = changed ? "second" : "first";
        }

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            HttpContent content;
            if (request.RequestUri!.AbsolutePath.EndsWith("/Runtime", StringComparison.Ordinal))
            {
                var assemblies = new List<string> { ModuleId + ".dll" };
                if (_host != null)
                {
                    assemblies.Add(_host.GetName().Name + ".dll");
                }
                if (_dependency != null)
                {
                    assemblies.Add(ModuleId + "Dependency.dll");
                }
                content = JsonContent.Create(new[]
                {
                    new AmiModuleManifest(ModuleId, ModuleId, "1.0", _content, AmiModuleState.Active, assemblies)
                    {
                        Views = [new AmiModuleView(AmiViewArea.Extension, "Fixture.Component", "module.view", null, null, null, 0, AmiViewDisplay.Tab)]
                    }
                });
            }
            else
            {
                // A harmless PE overlay simulates different packaged bytes with the same host assembly identity.
                content = new ByteArrayContent(request.RequestUri.AbsolutePath.EndsWith(ModuleId + ".dll", StringComparison.Ordinal)
                    ? _main : _dependency ?? File.ReadAllBytes(_host!.Location).Concat(new byte[] { 0 }).ToArray());
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
