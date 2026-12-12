// -----------------------------------------------------------------------
// <copyright file="HostDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using OpaNet.Acceptance.Cli.Ledger;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Suites;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 5.4: <see cref="HostDriver"/> through the <c>host.*</c> handlers on the in-memory designer host
/// (<c>service:designer-host</c>) - parameters, error results, the catalog's capture shape, an LSP session, disposal
/// through <c>case.end</c>, process mode failing fast without a published host, and the designer fixture shipping only
/// on the product side.
/// </summary>
[TestClass]
public sealed class HostDriverTests
{
    private static readonly Dictionary<string, Func<ActionRequest, object?>> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = OpaNetActions.CaseBegin,
        ["case.end"] = OpaNetActions.CaseEnd,
        ["fixture.workspace"] = OpaNetActions.FixtureWorkspace,
        ["host.start"] = OpaNetActions.HostStart,
        ["host.request"] = OpaNetActions.HostRequest,
        ["host.lsp"] = OpaNetActions.HostLsp,
        ["host.stop"] = OpaNetActions.HostStop,
    };

    private TempDirFixture root = null!;
    private AcceptanceRun run = null!;

    [TestInitialize]
    public void Initialize()
    {
        this.root = new TempDirFixture();
        var missingHost = Path.Combine(this.root.Path, "no-published-host");
        this.run = new AcceptanceRun(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "packages"), this.root.Path, designerHostDir: missingHost);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (!this.run.Cases.IsEmpty)
        {
            this.Step("case.end");
        }

        this.root.Dispose();
    }

    [TestMethod]
    public void Request_Healthz_OnTheInMemoryHost_CapturesStatusHeadersAndJson()
    {
        this.Step("case.begin");
        var workspace = (string)this.Step("fixture.workspace").Value("path")!;
        File.WriteAllText(Path.Combine(workspace, "policy.rego"), "package p\n\nallow := true\n");

        var started = this.Step("host.start", "mode: testServer");
        started.Value("started").Should().Be(true);
        started.Value("workspaceRoot").Should().Be(workspace);
        started.Has("pid").Should().BeFalse("an in-memory host has no process");
        started.Has("error").Should().BeFalse();
        new Uri((string)started.Value("baseUrl")!).IsAbsoluteUri.Should().BeTrue();

        var health = this.Step("host.request", "path: /healthz");

        health.Value("status").Should().Be(200L);
        ((OrderedMap)health.Value("headers")!).Value("Content-Type").Should().BeOfType<string>().Which.Should().Contain("application/json");
        health.Value("body").Should().BeOfType<string>().Which.Should().Contain("\"status\"");
        var json = (OrderedMap)health.Value("json")!;
        json.Value("status").Should().Be("ok");
        json.Value("version").Should().BeOfType<string>().Which.Should().NotBeEmpty();
        json.Value("opaCapabilities").Should().BeOfType<string>().Which.Should().NotBeEmpty();
        health.Value("durationMs").Should().BeOfType<double>().Which.Should().BeGreaterThanOrEqualTo(0);

        // A file extension keeps the path off the SPA fallback ({*path:nonfile}), which serves index.html with 200 once
        // a BuildDesigner run has left wwwroot populated; such a path is a 404 with or without the bundle.
        var missing = this.Step("host.request", "method: get\npath: /no/such/route.json");
        missing.Value("status").Should().Be(404L);
        missing.Value("json").Should().BeNull();
        const string TraceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        this.Step("host.request", $"path: /healthz\nheaders: {{ traceparent: '00-{TraceId}-00f067aa0ba902b7-01' }}").Value("status").Should().Be(200L);
        this.run.Cases.Values.Single().TraceIds.Select(t => t.ToHexString()).Should().Contain(TraceId, "a caller-supplied traceparent is adopted");

        var end = this.Step("case.end");
        end.Value("disposed").Should().Be(2L, "the host and the workspace");
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Request_WorkspaceFile_CapturesHeaderNamesInTheCasingSuitesLookUp()
    {
        // 06-policy-management.yml pol-002 reads get.headers.Content-Type and get.headers.ETag; captures are
        // case-sensitive maps, so a lower-cased name would read as absent.
        this.Step("case.begin");
        var workspace = (string)this.Step("fixture.workspace").Value("path")!;
        this.Step("host.start", $"mode: testServer\nworkspaceRoot: '{workspace}'");
        var put = this.Step("host.request", "method: PUT\npath: /api/v1/workspaces/ws1/files/example.rego\nbody: \"package example\\n\\nallow := true\\n\"");
        put.Value("status").Should().Be(201L);

        var get = this.Step("host.request", "path: /api/v1/workspaces/ws1/files/example.rego");

        get.Value("status").Should().Be(200L);
        var headers = (OrderedMap)get.Value("headers")!;
        headers.Value("Content-Type").Should().BeOfType<string>().Which.Should().StartWith("text/plain");
        headers.Value("ETag").Should().Be(((OrderedMap)put.Value("json")!).Value("etag"));
        headers.Has("content-type").Should().BeFalse("names keep their HTTP casing");
        headers.Has("etag").Should().BeFalse("names keep their HTTP casing");
    }

    [TestMethod]
    public void Request_JsonBody_DeeperThanAJsonDocumentsDefault_ReachesTheHost_AndComesBackParsed()
    {
        this.Step("case.begin");
        this.Step("host.start");
        var nested = new string('[', 100) + "true" + new string(']', 100);

        var response = this.Step("host.request", $"method: POST\npath: /api/v1/eval\njson: {{ query: input, input: {nested} }}");

        response.Value("status").Should().Be(200L, (string?)response.Value("body"));
        var json = response.Value("json").Should().BeOfType<OrderedMap>("a 100-level response is valid JSON, deeper than a JsonDocument's default 64").Subject;
        object? value = ((List<object?>)json.Value("results")!).Should().ContainSingle().Subject;
        var depth = 0;
        while (value is List<object?> level)
        {
            depth++;
            value = level.Should().ContainSingle().Subject;
        }

        depth.Should().Be(100);
        value.Should().Be(true);
    }

    [TestMethod]
    public void Request_CancelAfterMs_CapturesCancelled_StepCancellationTimesOut_AndOtherCancellationFails()
    {
        this.Step("case.begin");
        Func<CancellationToken, Task<HttpResponseMessage>> send = async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("unreachable");
        };
        var request = this.StubbedHost(token => send(token));

        var aborted = (OrderedMap)request(FakeActionRequest.For("host.request", "path: /slow\ncancelAfterMs: 20", this.run))!;
        aborted.Value("cancelled").Should().Be(true);
        aborted.Value("durationMs").Should().BeOfType<double>();
        AssertShape("host.request", aborted);

        using (var stepTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(20)))
        {
            var timedOut = () => request(FakeActionRequest.For("host.request", "path: /slow", this.run, cancellation: stepTimeout.Token));
            timedOut.Should().Throw<ActionException>().Which.Reason.Should().Be(ActionException.TimedOut("x").Reason);
        }

        // HttpClient.Timeout or a handler's own cancellation is not the step's abort: it fails the step, never 'cancelled'.
        send = _ => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout", new TimeoutException());
        foreach (var yaml in new[] { "path: /slow", "path: /slow\ncancelAfterMs: 60000" })
        {
            var failed = () => request(FakeActionRequest.For("host.request", yaml, this.run));
            var failure = failed.Should().Throw<ActionException>().Which;
            failure.Reason.Should().Be("action");
            failure.Message.Should().Contain("TaskCanceledException").And.Contain("HttpClient.Timeout");
        }
    }

    [TestMethod]
    public async Task ProcessHost_AfterDisposal_KeepsItsExitState_AndStopsOnlyOnce()
    {
        // Regression: disposal released the Process, then HostEntry.StillRunning (ResourceStack's running check) and a
        // repeat stop read it and threw "No process is associated with this object", which case.end reported as a leak.
        var process = DesignerHostProcess.Start(Path.Combine(this.root.Path, "absent.dll"), [], new Dictionary<string, string>());
        await FluentActions.Awaiting(() => process.Listening).Should().ThrowAsync<InvalidOperationException>();
        var entry = new HostEntry(process, new Uri("http://127.0.0.1:0/"), workspaceRoot: null);

        await entry.DisposeAsync();

        entry.StillRunning.Should().BeFalse();
        process.HasExited.Should().BeTrue();
        var code = process.ExitCode;
        code.Should().NotBe(0, "dotnet cannot run an absent dll");
        await entry.DisposeAsync();
        (await entry.StopAsync(kill: false, TimeSpan.FromSeconds(1))).Should().Be(code);
        (await process.StopAsync(kill: true, TimeSpan.Zero)).Should().Be(code);
    }

    [TestMethod]
    public void Lsp_InitializeThenShutdown_CapturesCapabilitiesAndTheCloseCode_AndCaseEndReportsNoLeak()
    {
        this.Step("case.begin");
        this.Step("host.start");

        var initialized = this.Step("host.lsp", "method: initialize\nparams: { processId: null, rootUri: null, capabilities: {} }");

        var result = (OrderedMap)initialized.Value("result")!;
        result.Value("capabilities").Should().BeOfType<OrderedMap>().Which.Keys.Should().NotBeEmpty();
        initialized.Has("error").Should().BeFalse();
        initialized.Has("closeCode").Should().BeFalse("the session is still open");
        initialized.Value("notifications").Should().BeOfType<List<object?>>();
        this.Step("host.lsp", "method: initialized\nnotification: true\nparams: {}").Value("result").Should().BeNull();

        var shutdown = this.Step("host.lsp", "method: shutdown");

        shutdown.Value("closeCode").Should().Be(1000L, "the host closes the socket normally after shutdown and exit");
        this.Entry().Sessions.Should().BeEmpty("a closed session is released");
        var end = this.Step("case.end");
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Lsp_WaitForNotification_FailsFastBeforeInitialize_AndArrivesAfterIt()
    {
        // The server drops messages before initialize; waiting for publishDiagnostics then hung until the step timeout.
        this.Step("case.begin");
        this.Step("host.start");
        const string DidOpen = "method: textDocument/didOpen\nnotification: true\nwaitForNotification: textDocument/publishDiagnostics\n"
            + "params: { textDocument: { uri: 'file:///w/p.rego', languageId: rego, version: 1, text: \"package p\\n\\nx := \" } }";

        this.Failing("host.lsp", DidOpen).Message.Should().Contain("not initialized").And.Contain("send 'initialize'");

        this.Step("host.lsp", "method: initialize\nparams: { capabilities: {} }");
        this.Step("host.lsp", "method: initialized\nnotification: true\nparams: {}");
        var opened = this.Step("host.lsp", DidOpen);

        ((List<object?>)opened.Value("notifications")!).OfType<OrderedMap>()
            .Should().Contain(n => (string?)n.Value("method") == "textDocument/publishDiagnostics");
    }

    [TestMethod]
    public void Lsp_WaitForNotificationCount_WaitsForTheCompilePublishAfterTheSyntaxOne()
    {
        // PAR-007: didOpen publishes syntax diagnostics at once and the unsafe-variable error only after the compile.
        this.Step("case.begin");
        this.Step("host.start");
        this.Step("host.lsp", "method: initialize\nparams: { capabilities: {} }");
        this.Failing("host.lsp", "method: initialized\nnotification: true\nwaitForNotificationCount: 2")
            .Message.Should().Contain("'waitForNotificationCount' needs 'waitForNotification'");
        this.Step("host.lsp", "method: initialized\nnotification: true\nparams: {}");

        var opened = this.Step(
            "host.lsp",
            "method: textDocument/didOpen\nnotification: true\nwaitForNotification: textDocument/publishDiagnostics\nwaitForNotificationCount: 2\n"
            + "params: { textDocument: { uri: 'file:///w/p.rego', languageId: rego, version: 1, text: \"package p\\n\\nx := y\\n\" } }");

        var published = ((List<object?>)opened.Value("notifications")!).OfType<OrderedMap>()
            .Where(n => (string?)n.Value("method") == "textDocument/publishDiagnostics")
            .Select(n => (List<object?>)((OrderedMap)n.Value("params")!).Value("diagnostics")!)
            .ToList();
        published.Should().HaveCount(2);
        published[0].Should().BeEmpty("the document parses");
        published[1].Should().NotBeEmpty("the compile reports the unsafe variable y");

        // A suite cannot filter by method, so it indexes into `waited`, which holds only the waited-for publishes.
        var waited = ((List<object?>)opened.Value("waited")!).Cast<OrderedMap>().ToList();
        waited.Select(n => (string?)n.Value("method")).Should().AllBe("textDocument/publishDiagnostics");
        waited.Select(n => (List<object?>)((OrderedMap)n.Value("params")!).Value("diagnostics")!)
            .Should().BeEquivalentTo(published, o => o.WithStrictOrdering());
        this.Step("host.lsp", "method: shutdown").Has("waited")
            .Should().BeFalse("without waitForNotification there is nothing waited for");
    }

    [TestMethod]
    public void Lsp_SessionLeftOpen_IsClosedByCaseEnd()
    {
        this.Step("case.begin");
        this.Step("host.start");
        this.Step("host.lsp", "session: left\nmethod: initialize\nparams: { capabilities: {} }");
        var session = this.Entry().Sessions["left"];

        var end = this.Step("case.end");

        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
        session.Ended.Should().BeTrue();
    }

    [TestMethod]
    public void Stop_DisposesTheHost_CapturesTheClosedShape_AndLaterStepsFail()
    {
        this.Step("case.begin");
        this.Step("host.start", "options: { 'Designer:EvalEnabled': false }\nenv: { ASPNETCORE_Designer__MaxModules: '4' }");
        var entry = this.Entry();

        var stopped = this.Step("host.stop", "mode: kill");

        stopped.Keys.Should().Equal("exitCode", "durationMs");
        stopped.Value("exitCode").Should().Be(0L);
        entry.StillRunning.Should().BeFalse();
        this.Failing("host.request", "path: /healthz").Message.Should().Contain("no designer host is running");
        this.Failing("host.lsp", "method: initialize").Message.Should().Contain("no designer host is running");
        var end = this.Step("case.end");
        end.Value("disposed").Should().Be(0L, "host.stop already released the host");
    }

    // D-44 (d): stop, start, stop, stop - the restart gets a new host, the last stop is a cleanup no-op, and host.stop
    // in a case that never started a host fails.
    [TestMethod]
    public void Stop_AllowsARestart_AndACleanupStop_ButFailsInACaseThatStartedNoHost()
    {
        this.Step("case.begin");
        this.Step("host.start");
        var first = this.Entry();
        this.Step("host.stop").Value("exitCode").Should().Be(0L);

        var restarted = this.Step("host.start");

        restarted.Value("started").Should().Be(true);
        var second = this.Entry();
        second.Should().NotBeSameAs(first);
        this.Step("host.request", "path: /healthz").Value("status").Should().Be(200L);
        var stopped = this.Step("host.stop", "mode: graceful");
        stopped.Value("exitCode").Should().Be(0L);
        second.StillRunning.Should().BeFalse();

        var cleanup = this.Step("host.stop");

        cleanup.Keys.Should().Equal("exitCode", "durationMs");
        cleanup.Value("exitCode").Should().Be(stopped.Value("exitCode"));
        cleanup.Value("durationMs").Should().Be(0L);
        var end = this.Step("case.end");
        end.Value("disposed").Should().Be(0L, "both hosts were stopped by host.stop");
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();

        this.Step("case.begin");
        this.Failing("host.stop", string.Empty).Message.Should().Contain("no designer host was started in this case");
    }

    // D-44 (c): services.customBuiltins registers test.ok in the host's engines, and services.autoAdvanceMs advances
    // the fake TimeProvider on each read, so EvalEndpoints' GetTimestamp/GetElapsedTime sees whole steps of it.
    [TestMethod]
    public void Start_ServicesCustomBuiltinsAndAutoAdvance_ReachTheHostsEvaluations()
    {
        const string TestOk = "[{ name: test.ok, decl: { args: [], result: boolean }, behavior: return, returns: true }]";
        const string Eval = "method: POST\npath: /api/v1/eval\njson: { query: data.t.ok, modules: [{ path: t.rego, text: \"package t\\n\\nok := test.ok()\\n\" }] }";
        this.Step("case.begin");
        this.Step("host.start", $"services: {{ timeProvider: fake, autoAdvanceMs: 100, customBuiltins: {TestOk} }}");
        this.Entry().Probe!.Names.Should().Equal("test.ok");

        var advanced = this.Step("host.request", Eval);

        advanced.Value("status").Should().Be(200L, (string?)advanced.Value("body"));
        var json = (OrderedMap)advanced.Value("json")!;
        ((IList<object?>)json.Value("results")!).Should().Equal(true);
        var durationMs = Convert.ToDouble(json.Value("durationMs"), System.Globalization.CultureInfo.InvariantCulture);
        durationMs.Should().BeGreaterThanOrEqualTo(100);
        (durationMs % 100).Should().Be(0, "every fake-time read advances by exactly autoAdvanceMs");
        this.Step("host.stop");

        this.Step("host.start", $"services: {{ timeProvider: fake, customBuiltins: {TestOk} }}");
        var control = this.Step("host.request", Eval);

        control.Value("status").Should().Be(200L, (string?)control.Value("body"));
        var controlJson = (OrderedMap)control.Value("json")!;
        ((IList<object?>)controlJson.Value("results")!).Should().Equal(true);
        Convert.ToDouble(controlJson.Value("durationMs"), System.Globalization.CultureInfo.InvariantCulture).Should().Be(0, "fake time that never advances");
        this.Step("host.stop");

        this.Failing("host.start", "services: { autoAdvanceMs: 100 }").Message.Should().Contain("services.autoAdvanceMs").And.Contain("timeProvider: fake");
        this.Failing("host.start", "services: { advanceTimeMs: 5, autoAdvanceMs: 100 }").Message.Should().Contain("services.autoAdvanceMs");
        this.Failing("host.start", "services: { timeProvider: fake, autoAdvanceMs: -1 }").Message.Should().Contain("services.autoAdvanceMs");
        this.Failing("host.start", "services: { customBuiltins: test.ok }").Message.Should().Contain("services.customBuiltins");
        this.Failing("host.start", "services: { customBuiltins: [{ name: test.ok, decl: { args: [], result: boolean } }] }")
            .Message.Should().Contain("services.customBuiltins[0].behavior");
        this.Failing("host.start", "services: { bogus: 1 }").Message.Should().Contain("host.start.services.bogus");
        this.Failing("host.start", "mode: process\nservices: { timeProvider: fake, autoAdvanceMs: 100 }").Message.Should().Contain("testServer only");
        this.run.Cases.Values.Single().Items.Should().NotContainKey(HostDriver.ItemKey);
    }

    // D-46 (b): a CPU-bound evaluation reads no time, so AutoAdvanceAmount alone never fires EvalEndpoints' fake-time
    // deadline; host.request advances the auto-advancing host's clock while the request is in flight. The control host
    // (fake time, no autoAdvanceMs) advances nothing: the same query there is cut only by the step's own cancelAfterMs.
    [TestMethod]
    public void Request_OnAnAutoAdvancingHost_AdvancesFakeTimeWhileInFlight_SoTheDeadlineFires()
    {
        const string Cpu = "method: POST\npath: /api/v1/eval\njson: { query: 'count([1 | some i in numbers.range(1, 10000); some j in numbers.range(1, 10000)])', timeoutMs: 100 }";
        this.Step("case.begin");
        this.Step("host.start", "services: { timeProvider: fake, autoAdvanceMs: 100 }");
        this.Entry().AdvancingClock.Should().NotBeNull();
        this.Entry().AdvanceStep.Should().Be(TimeSpan.FromMilliseconds(100));

        var cpu = this.Step("host.request", Cpu);

        cpu.Value("status").Should().Be(408L, (string?)cpu.Value("body"));
        cpu.Value("body").Should().BeOfType<string>().Which.Should().Contain("eval_cancel_error");
        this.Step("host.stop");

        this.Step("host.start", "services: { timeProvider: fake }");
        this.Entry().AdvancingClock.Should().BeNull("a host without autoAdvanceMs advances nothing");
        var control = this.Step("host.request", Cpu + "\ncancelAfterMs: 300");

        control.Value("cancelled").Should().Be(true, "fake time that never moves never fires the deadline");
    }

    [TestMethod]
    public void Start_RejectsBadParameters_AndASecondHost()
    {
        this.Step("case.begin");
        this.Failing("host.start", "mode: docker").Message.Should().Contain("expected one of testServer, process");
        this.Failing("host.start", "options: { 'Designer:X': [1] }").Message.Should().Contain("options.Designer:X");
        this.Failing("host.start", "env: { X: 1 }").Message.Should().Contain("env.X");
        this.Failing("host.start", "mode: process\nservices: { timeProvider: fake }").Message.Should().Contain("testServer only");
        this.Step("host.start");

        this.Failing("host.start", string.Empty).Message.Should().Contain("already running");
        this.Failing("host.request", "path: healthz").Message.Should().Contain("must start with '/'");
        this.Failing("host.request", "path: /x\nbody: a\njson: { a: 1 }").Message.Should().Contain("not both");
        this.Failing("host.stop", "mode: later").Message.Should().Contain("expected one of graceful, kill");
    }

    [TestMethod]
    public void Start_ProcessMode_WithoutAPublishedHost_FailsFast_NamingThePath_AndStartsNothing()
    {
        this.Step("case.begin");
        var expected = Path.Combine(this.root.Path, "no-published-host", HostDriver.HostAssembly);

        var failure = this.Failing("host.start", "mode: process");

        failure.Message.Should().Contain(expected).And.Contain(AcceptanceRun.DesignerHostDirVariable);
        this.run.Cases.Values.Single().Items.Should().NotContainKey(HostDriver.ItemKey, "no child process was started");
        var end = this.Step("case.end");
        end.Value("disposed").Should().Be(0L);
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Start_WhenTheProductCannotStartTheHost_CapturesStartedFalseWithTheError()
    {
        var request = FakeActionRequest.For("host.start", "mode: testServer", this.run);
        this.Step("case.begin");
        var product = new Mock<IProductHost>(MockBehavior.Strict);
        product.Setup(p => p.StartDesignerHost(It.IsAny<DesignerHostSpec>()))
            .Throws(new InvalidOperationException("the designer host did not start: port in use"));
        var driver = new HostDriver(this.run.For(request), ServiceSeams.Default(), this.run.DesignerHostDir, product.Object);

        var capture = driver.Start(StepReader.For(request));

        capture.Value("started").Should().Be(false);
        capture.Value("error").Should().Be("the designer host did not start: port in use");
        capture.Has("baseUrl").Should().BeFalse();
        AssertShape("host.start", capture);
        this.run.Cases.Values.Single().Items.Should().NotContainKey(HostDriver.ItemKey);
    }

    // REL-019 matches 'contains: OptionsValidationException', and an exception's message does not name its own type: the
    // product's error names it. An unknown log level is a real startup failure: the host builds its LoggerFactory then.
    [TestMethod]
    public void Start_WhenTheRealHostFailsAtStartup_CapturesTheExceptionTypeAndMessage()
    {
        this.Step("case.begin");

        var capture = this.Step("host.start", "mode: testServer\nenv: { Logging__LogLevel__Default: Bogus }");

        capture.Value("started").Should().Be(false);
        capture.Value("error").Should().BeOfType<string>().Which.Should()
            .StartWith("the designer host did not start: InvalidOperationException: ").And.Contain("'Bogus'");
        this.run.Cases.Values.Single().Items.Should().NotContainKey(HostDriver.ItemKey);
        this.Step("host.stop");
    }

    // REL-019 and FUZ-016 assert host.started: false and then run 'cleanup: host.stop'; the captured start failure is an
    // expected outcome, so the cleanup stop is the no-op, not "no designer host was started in this case".
    [TestMethod]
    public void Stop_AfterAStartThatCapturedStartedFalse_IsACleanupNoOp()
    {
        var request = FakeActionRequest.For("host.start", "mode: testServer", this.run);
        this.Step("case.begin");
        var product = new Mock<IProductHost>(MockBehavior.Strict);
        product.Setup(p => p.StartDesignerHost(It.IsAny<DesignerHostSpec>()))
            .Throws(new InvalidOperationException("OptionsValidationException: Designer:MaxRequestBodyBytes"));
        var driver = new HostDriver(this.run.For(request), ServiceSeams.Default(), this.run.DesignerHostDir, product.Object);
        driver.Start(StepReader.For(request)).Value("started").Should().Be(false);

        var cleanup = this.Step("host.stop");

        cleanup.Keys.Should().Equal("exitCode", "durationMs");
        cleanup.Value("exitCode").Should().Be(0L, "an in-memory host that did not start has no exit code of its own");
        cleanup.Value("durationMs").Should().Be(0L);
        var end = this.Step("case.end");
        end.Value("disposed").Should().Be(0L);
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    // The designer fixture and the host ship only on the product side (D-33): AcceptanceProduct.targets copies them to
    // product\, puts the host's deps.json and the MvcTesting manifest at the output root, and no harness assembly
    // references either.
    [TestMethod]
    public void DesignerFixture_ShipsOnlyOnTheProductSide()
    {
        var output = AppContext.BaseDirectory;

        File.Exists(Path.Combine(output, "product", "OpaNet.TestFixtures.Designer.dll")).Should().BeTrue();
        File.Exists(Path.Combine(output, "product", "OpaNet.Designer.Host.dll")).Should().BeTrue();
        File.Exists(Path.Combine(output, "OpaNet.Designer.Host.deps.json")).Should().BeTrue();
        File.Exists(Path.Combine(output, "MvcTestingAppManifest.json")).Should().BeTrue();
        File.Exists(Path.Combine(output, "OpaNet.TestFixtures.Designer.dll")).Should().BeFalse("the fixture loads only from product\\");
        var roots = new[]
        {
            typeof(OpaNetActions).Assembly,
            typeof(IProductHost).Assembly,
            typeof(Suite_RegoLanguage).Assembly,
            typeof(AcceptanceExpected).Assembly,
            typeof(HostDriverTests).Assembly,
        };
        roots.SelectMany(a => a.GetReferencedAssemblies()).Select(n => n.Name)
            .Should().NotContain(["OpaNet.TestFixtures.Designer", "OpaNet.Designer.Host"]);
    }

    // Keys a capture leaves out by design (pid on TestServer, error on success) are not shape problems.
    private static void AssertShape(string action, OrderedMap capture) =>
        CatalogShape.Check(action, capture).Where(p => !p.Contains("missing key", StringComparison.Ordinal)).Should().BeEmpty();

    private HostEntry Entry() => (HostEntry)this.run.Cases.Values.Single().Items[HostDriver.ItemKey];

    // Starts a host whose clients send through 'send' instead of the in-memory server, and returns host.request run
    // through HandlerErrors.Run, as OpaNetActions.HostRequest runs it.
    private Func<ActionRequest, object?> StubbedHost(Func<CancellationToken, Task<HttpResponseMessage>> send)
    {
        var baseAddress = new Uri("http://localhost/");
        var server = new Mock<IProductDesignerHost>();
        server.SetupGet(s => s.BaseAddress).Returns(baseAddress);
        server.Setup(s => s.CreateClient()).Returns(() => new HttpClient(new StubHandler(send)) { BaseAddress = baseAddress });
        var product = new Mock<IProductHost>(MockBehavior.Strict);
        product.Setup(p => p.StartDesignerHost(It.IsAny<DesignerHostSpec>())).Returns(server.Object);
        HostDriver Driver(ActionRequest request) => new(this.run.For(request), ServiceSeams.Default(), this.run.DesignerHostDir, product.Object);

        var start = FakeActionRequest.For("host.start", "mode: testServer", this.run);
        Driver(start).Start(StepReader.For(start)).Value("started").Should().Be(true);
        return request => HandlerErrors.Run(request, () => Driver(request).Request(StepReader.For(request)));
    }

    private OrderedMap Step(string action, string yaml = "")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var capture = (OrderedMap)Handlers[action](FakeActionRequest.For(action, yaml, this.run, cancellation: timeout.Token))!;
        AssertShape(action, capture);
        return capture;
    }

    private ActionException Failing(string action, string yaml)
    {
        var act = () => Handlers[action](FakeActionRequest.For(action, yaml, this.run));
        var failure = act.Should().Throw<ActionException>().Which;
        failure.Reason.Should().Be("action");
        return failure;
    }

    private sealed class StubHandler(Func<CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(cancellationToken);
    }
}
