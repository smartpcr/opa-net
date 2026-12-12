// -----------------------------------------------------------------------
// <copyright file="HostDriverProcessIntegrationTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// Stage 5.4: <c>host.start mode: process</c> against the published designer host (<c>service:designer-host-process</c>).
/// The <c>acceptance-process</c> job publishes it to <c>artifacts/designer-host</c> and sets
/// <see cref="AcceptanceRun.DesignerHostDirVariable"/> (Stage 6.8); the class is <c>ci-only</c>, so the gate's project
/// filter keeps it off the gate.
/// </summary>
[TestClass]
[TestCategory("ci-only")]
public sealed class HostDriverProcessIntegrationTests
{
    private static readonly Dictionary<string, Func<ActionRequest, object?>> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = OpaNetActions.CaseBegin,
        ["case.end"] = OpaNetActions.CaseEnd,
        ["host.start"] = OpaNetActions.HostStart,
        ["host.request"] = OpaNetActions.HostRequest,
        ["host.stop"] = OpaNetActions.HostStop,
    };

    private AcceptanceRun run = null!;

    [TestInitialize]
    public void Initialize() =>
        this.run = AcceptanceRun.Start(new Dictionary<string, string>(), Environment.GetEnvironmentVariable, AppContext.BaseDirectory);

    [TestCleanup]
    public void Cleanup()
    {
        if (!this.run.Cases.IsEmpty)
        {
            this.Step("case.end");
        }
    }

    [TestMethod]
    public void ProcessMode_ServesHealthzOnLoopback_OnAnOsAssignedPort()
    {
        this.Step("case.begin");

        var started = this.Step("host.start", "mode: process");

        started.Value("started").Should().Be(true, started.Value("error") as string);
        var baseUrl = new Uri((string)started.Value("baseUrl")!);
        baseUrl.Host.Should().Be("127.0.0.1");
        baseUrl.Port.Should().BeGreaterThan(0, "--urls asked for port 0; the OS assigned it");
        started.Value("pid").Should().BeOfType<long>().Which.Should().BeGreaterThan(0);

        var health = this.Step("host.request", "path: /healthz");

        health.Value("status").Should().Be(200L);
        ((OrderedMap)health.Value("json")!).Value("status").Should().Be("ok");

        this.Step("host.stop").Keys.Should().Equal("exitCode", "durationMs");
        var end = this.Step("case.end");
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void ProcessMode_LeftRunning_IsStoppedByCaseEnd_WithNoLeak()
    {
        // Regression: case.end stopped (and released) the process, then its running check read the released
        // Process and reported a leak ("No process is associated with this object").
        this.Step("case.begin");
        var started = this.Step("host.start", "mode: process");
        started.Value("started").Should().Be(true, started.Value("error") as string);
        var pid = (int)(long)started.Value("pid")!;
        this.Step("host.request", "path: /healthz").Value("status").Should().Be(200L);

        var end = this.Step("case.end");

        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
        end.Value("disposed").Should().Be(1L, "the host");
        ProcessExited(pid).Should().BeTrue("case.end kills the host process tree");
    }

    private static bool ProcessExited(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private OrderedMap Step(string action, string yaml = "")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        return (OrderedMap)Handlers[action](FakeActionRequest.For(action, yaml, this.run, cancellation: timeout.Token))!;
    }
}
