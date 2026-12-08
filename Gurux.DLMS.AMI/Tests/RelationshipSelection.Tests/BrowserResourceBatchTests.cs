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

using Bunit;
using Gurux.DLMS.AMI.Client.Helpers;
using Gurux.DLMS.AMI.Client.Rest;
using Gurux.UI.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.JSInterop;

namespace Gurux.DLMS.AMI.Client.Testing;

/// <summary>Verifies that startup resource groups use bounded JavaScript calls while retaining memory-cache behavior.</summary>
[TestClass]
public sealed class BrowserResourceBatchTests
{
    /// <summary>Persists an entire startup resource group with one browser call and serves the new values from memory.</summary>
    /// <returns>A task completing after the persisted and in-memory values have been checked.</returns>
    [TestMethod]
    public async Task WritesOneResourceGroupWithOneBrowserCall()
    {
        await using var context = new BunitContext();
        context.Services.AddSingleton<GXLocalStorage>();
        var module = context.JSInterop.SetupModule("./resource-cache.js");
        module.SetupVoid("set", _ => true).SetVoidResult();
        module.SetupVoid("setMany", _ => true).SetVoidResult();
        await using var storage = new GXBrowserStorage(context.JSInterop.JSRuntime,
            NullLogger<GXBrowserStorage>.Instance, context.Services.GetRequiredService<GXLocalStorage>());
        var values = new Dictionary<string, string?> { ["first"] = "one", ["second"] = "two", ["removed"] = null };
        await storage.WriteValuesAsync("ami-resource:v2:test:text", values);
        Assert.AreEqual(1, module.Invocations.Count, "A resource group must not open one IndexedDB transaction for every value.");
        Assert.AreEqual("setMany", module.Invocations.Single().Identifier);
        Assert.AreEqual("one", await storage.GetValueAsync("ami-resource:v2:test:text", "first"));
        Assert.AreEqual("two", await storage.GetValueAsync("ami-resource:v2:test:text", "second"));
        Assert.IsNull(await storage.GetValueAsync("ami-resource:v2:test:text", "removed"));
        Assert.AreEqual(1, module.Invocations.Count, "Fresh resource values must remain available without another browser read.");
    }

    /// <summary>Reads several uncached values with one browser call and preserves distinct keys and missing values.</summary>
    /// <returns>A task completing after the requested group snapshot has been checked.</returns>
    [TestMethod]
    public async Task ReadsOneResourceGroupWithOneBrowserCall()
    {
        await using var context = new BunitContext();
        context.Services.AddSingleton<GXLocalStorage>();
        const string group = "ami-resource:v2:test:image";
        var module = context.JSInterop.SetupModule("./resource-cache.js");
        module.Setup<string?>("get", _ => true).SetResult("individual value");
        module.Setup<Dictionary<string, string?>>("getMany", _ => true).SetResult(new()
        {
            [group + ":first"] = "one", [group + ":second"] = "two", [group + ":missing"] = null
        });
        await using var storage = new GXBrowserStorage(context.JSInterop.JSRuntime,
            NullLogger<GXBrowserStorage>.Instance, context.Services.GetRequiredService<GXLocalStorage>());
        var values = await storage.ReadValuesAsync(group, ["first", "second", "missing", "first"]);
        Assert.AreEqual(1, module.Invocations.Count, "A group read must not open an IndexedDB transaction for every resource key.");
        Assert.AreEqual("getMany", module.Invocations.Single().Identifier);
        Assert.HasCount(3, values);
        Assert.AreEqual("one", values["first"]);
        Assert.AreEqual("two", values["second"]);
        Assert.IsNull(values["missing"]);
    }

    /// <summary>Keeps a newer memory write or clear when an older IndexedDB group read completes afterwards.</summary>
    /// <param name="clear">Whether the concurrent operation clears the group instead of writing a new value.</param>
    /// <returns>A task completing after the stale browser response has been ignored.</returns>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NewerWritesAndClearsWinOverPendingBatchReads(bool clear)
    {
        await using var context = new BunitContext();
        context.Services.AddSingleton<GXLocalStorage>();
        const string group = "ami-resource:v2:test:image";
        var module = context.JSInterop.SetupModule("./resource-cache.js");
        var pending = module.Setup<Dictionary<string, string?>>("getMany", _ => true);
        module.SetupVoid("set", _ => true).SetVoidResult();
        module.SetupVoid("clear", _ => true).SetVoidResult();
        await using var storage = new GXBrowserStorage(context.JSInterop.JSRuntime,
            NullLogger<GXBrowserStorage>.Instance, context.Services.GetRequiredService<GXLocalStorage>());
        var read = storage.ReadValuesAsync(group, ["icon"]);
        if (clear)
        {
            await storage.ClearAsync(group);
        }
        else
        {
            await storage.SetValueAsync(group, "icon", "new value");
        }
        pending.SetResult(new() { [group + ":icon"] = "old value" });
        var values = await read;
        Assert.AreEqual(clear ? null : "new value", values["icon"]);
    }

    /// <summary>Keeps initial resources usable when browser persistence rejects the batch.</summary>
    /// <returns>A task completing after the memory fallback is verified.</returns>
    [TestMethod]
    public async Task FailedBatchPersistenceKeepsResourcesInMemory()
    {
        await using var context = new BunitContext();
        context.Services.AddSingleton<GXLocalStorage>();
        var module = context.JSInterop.SetupModule("./resource-cache.js");
        module.SetupVoid("setMany", _ => true).SetException(new JSException("Storage is unavailable."));
        await using var storage = new GXBrowserStorage(context.JSInterop.JSRuntime,
            NullLogger<GXBrowserStorage>.Instance, context.Services.GetRequiredService<GXLocalStorage>());
        await storage.WriteValuesAsync("ami-resource:v2:test:text", new Dictionary<string, string?> { ["title"] = "Loaded title" });
        Assert.AreEqual("Loaded title", await storage.GetValueAsync("ami-resource:v2:test:text", "title"));
    }

    /// <summary>Persists and restores a complete startup cache group with one write and one read batch.</summary>
    /// <returns>A task completing after all resource values survive a fresh cache instance.</returns>
    [TestMethod]
    public async Task InitialResourceCacheUsesBatchesForEntireVersionedGroup()
    {
        await using var context = new BunitContext();
        context.Services.AddSingleton<GXLocalStorage>();
        const string version = "2026-12-08T10:00:00.0000000+00:00";
        var module = context.JSInterop.SetupModule("./resource-cache.js");
        module.Setup<string?>("get", _ => true).SetResult(version);
        module.SetupVoid("set", _ => true).SetVoidResult();
        module.SetupVoid("setMany", _ => true).SetVoidResult();
        await using var storage = new GXBrowserStorage(context.JSInterop.JSRuntime,
            NullLogger<GXBrowserStorage>.Instance, context.Services.GetRequiredService<GXLocalStorage>());
        using var http = new HttpClient { BaseAddress = new Uri("http://localhost/") };
        var type = typeof(GXBrowserStorage).Assembly.GetType("Gurux.DLMS.AMI.Client.Helpers.GXResourceCache", true)!;
        var cache = Activator.CreateInstance(type, NullLogger.Instance)!;
        var snapshotTask = (Task)type.GetMethod("ReadInitialAsync")!.Invoke(cache, [storage, http, "text:en", Array.Empty<string>(), false, null])!;
        await snapshotTask;
        var snapshot = snapshotTask.GetType().GetProperty("Result")!.GetValue(snapshotTask)!;
        var response = new GXInitialResourceGroup
        {
            Version = version,
            Values = Enumerable.Range(0, 100).ToDictionary(index => "resource" + index, index => (string?)("value" + index))
        };
        Assert.IsTrue(await (Task<bool>)type.GetMethod("ApplyInitialAsync")!.Invoke(cache, [storage, http, snapshot, response, (Func<bool>)(() => true), null])!);
        var write = module.Invocations.Single(invocation => invocation.Identifier == "setMany");
        Assert.AreEqual(0, module.Invocations.Count(invocation => invocation.Identifier == "set"));
        var persisted = (Dictionary<string, string?>)write.Arguments[0]!;
        Assert.HasCount(101, persisted, "Version metadata and 100 resources must share one write batch.");
        module.Setup<Dictionary<string, string?>>("getMany", _ => true).SetResult(persisted);
        await using var restoredStorage = new GXBrowserStorage(context.JSInterop.JSRuntime,
            NullLogger<GXBrowserStorage>.Instance, context.Services.GetRequiredService<GXLocalStorage>());
        var restoredCache = Activator.CreateInstance(type, NullLogger.Instance)!;
        var read = (Task)type.GetMethod("ReadInitialAsync")!.Invoke(restoredCache, [restoredStorage, http, "text:en", response.Values.Keys, false, null])!;
        await read;
        var restored = read.GetType().GetProperty("Result")!.GetValue(read)!;
        var values = (Dictionary<string, string?>)restored.GetType().GetProperty("Values")!.GetValue(restored)!;
        Assert.HasCount(100, values);
        Assert.AreEqual("value0", values["resource0"]);
        Assert.AreEqual("value99", values["resource99"]);
        Assert.AreEqual(1, module.Invocations.Count(invocation => invocation.Identifier == "getMany"));
    }
}
