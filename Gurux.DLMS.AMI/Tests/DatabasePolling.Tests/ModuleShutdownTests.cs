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

using Gurux.DLMS.AMI.Module;
using Gurux.DLMS.AMI.Module.Enums;
using Gurux.DLMS.AMI.Server.Module;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Gurux.DLMS.AMI.Client.Testing;

/// <summary>Exercises the handoff from live updates to restart recovery using real module lifetimes.</summary>
[TestClass]
public sealed class ModuleShutdownTests
{
    /// <summary>Models a worker that cannot exit until its last operation returns.</summary>
    private sealed class DelayedWorker : BackgroundService
    {
        /// <summary>Allows the outstanding operation to finish independently of cancellation.</summary>
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Signals when the worker is executing inside its generation.</summary>
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            Started.TrySetResult();
            return Release.Task;
        }
    }

    /// <summary>Exposes a controllable hosted service through the production registration path.</summary>
    /// <param name="id">Unique generation identity for this test.</param>
    private sealed class TestModule(string id) : GXAmiModuleBase
    {
        /// <inheritdoc />
        public override string Id => id;

        /// <inheritdoc />
        public override string Name => id;

        /// <inheritdoc />
        public override string Description => id;

        /// <summary>Worker whose last operation is controlled by the test.</summary>
        internal DelayedWorker Worker { get; } = new();

        /// <inheritdoc />
        public override void Configure(AmiModuleBuilder builder)
        {
            builder.Services.AddScoped<IHostedService>(_ => Worker);
        }
    }

    /// <summary>Ensures a timeout leaves the old package intact and the journal ready for a fresh process.</summary>
    /// <param name="blocked">Whether the worker is unable to acknowledge shutdown within the live update deadline.</param>
    /// <returns>A task that completes after rereading the durable state and draining the test worker.</returns>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RecordsSwitchBoundary(bool blocked)
    {
        var root = Directory.CreateTempSubdirectory("AmiSwitch");
        var module = new TestModule("Example.Advisor");
        try
        {
            using var host = new HostBuilder().UseContentRoot(root.FullName).Build();
            var environment = host.Services.GetRequiredService<IHostEnvironment>();
            var journal = new GXModulePendingUpdates(environment);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Modules:StopTimeoutSeconds"] = "1" }).Build();
            await using var runtime = new GXModuleRuntime(host.Services, configuration, NullLogger<GXModuleRuntime>.Instance);
            await runtime.ActivateAsync(module, typeof(TestModule).Assembly.Location, "1", null);
            await module.Worker.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (!blocked)
            {
                module.Worker.Release.TrySetResult();
            }
            var batch = new GXModulePendingBatch
            {
                Id = Guid.NewGuid(), State = "PendingApply",
                Packages = [new GXModulePendingPackage { Id = module.Id, Version = "2", CurrentVersion = "1" }]
            };
            bool ready = await journal.ExclusiveAsync(token => GXModuleService.PrepareLiveSwitchAsync(
                runtime, journal, batch, [module.Id], token), CancellationToken.None);
            Assert.AreEqual(!blocked, ready);
            var persisted = await new GXModulePendingUpdates(environment).ReadAsync(default);
            Assert.AreEqual(blocked ? "PendingRestart" : "Applying", persisted?.State);
            Assert.AreEqual("2", persisted?.Packages.Single().Version);
            Assert.AreEqual(blocked ? AmiModuleState.Stopping : AmiModuleState.Stopped, runtime.GetState(module.Id));
            module.Worker.Release.TrySetResult();
            await runtime.StopAllAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(AmiModuleState.Stopped, runtime.GetState(module.Id));
        }
        finally
        {
            module.Worker.Release.TrySetResult();
            root.Delete(true);
        }
    }

    /// <summary>Checks that a stuck module cannot delay another worker or restart the shutdown deadline on disposal.</summary>
    /// <returns>A task completing once the independent worker and runtime have shut down.</returns>
    [TestMethod]
    public async Task BlockedWorkerDoesNotPreventIndependentShutdown()
    {
        using var host = new HostBuilder().Build();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Modules:StopTimeoutSeconds"] = "1" }).Build();
        await using var runtime = new GXModuleRuntime(host.Services, configuration, NullLogger<GXModuleRuntime>.Instance);
        var blocked = new TestModule("Example.Blocked");
        var other = new TestModule("Example.Independent");
        try
        {
            await runtime.ActivateAsync(blocked, typeof(TestModule).Assembly.Location, "1", null);
            await runtime.ActivateAsync(other, typeof(TestModule).Assembly.Location, "1", null);
            await blocked.Worker.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            other.Worker.Release.TrySetResult();
            await runtime.StopAllAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(AmiModuleState.Stopped, runtime.GetState(other.Id));
            Assert.AreEqual(AmiModuleState.Stopping, runtime.GetState(blocked.Id));
            await runtime.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(500));
        }
        finally
        {
            blocked.Worker.Release.TrySetResult();
            other.Worker.Release.TrySetResult();
        }
    }
}
