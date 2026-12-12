// -----------------------------------------------------------------------
// <copyright file="designer-host-driverSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>designer-host-driver.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Network Host
/// Telemetry and Store Actions H4", Stage 5.4 Designer Host Driver). The real <c>case.*</c>, <c>fixture.workspace</c> and
/// <c>host.*</c> handlers run in-process through <see cref="AcceptanceBinding"/>, loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder, so <c>host.start mode: testServer</c> runs the real designer host
/// on TestServer from that folder's <c>product\</c> closure. Harness objects live in the binding's load context and are
/// read by reflection. The process scenario publishes the host with <c>dotnet publish --no-build</c> into a
/// <see cref="TempDirFixture"/> and runs the ci-only <c>HostDriverProcessIntegrationTests</c> in a child
/// <c>dotnet test --no-build</c>; the closure scenario runs <c>HostDriverTests.DesignerFixture_ShipsOnlyOnTheProductSide</c>
/// the same way.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class DesignerHostDriverSteps : IDisposable
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_designer_host_driver";
    private const string HostDriverType = "OpaNet.Acceptance.Drivers.HostDriver";
    private const string DesignerHostDirVariable = "OPANET_DESIGNER_HOST_DIR";
    private const string UnitTestProject = "tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest/OpaNet.Acceptance.UnitTest.csproj";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    /// <summary>Bounds every handler call, so a hung host fails the step instead of the run.</summary>
    private static readonly TimeSpan StepBudget = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan ChildRunTimeout = TimeSpan.FromMinutes(10);

    // Variables a child run must not inherit: the capture redirect, the acceptance journal and the ci-only switch.
    private static readonly string[] AlwaysUnset = ["OPANET_CAPTURE_BASELINES", "OPANET_ACCEPTANCE_JOURNAL", "OPANET_ACCEPTANCE_PROCESS", DesignerHostDirVariable];

    /// <summary>The <c>OpaNetActions</c> method behind each action the scenarios drive.</summary>
    private static readonly Dictionary<string, string> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = "CaseBegin",
        ["case.end"] = "CaseEnd",
        ["fixture.workspace"] = "FixtureWorkspace",
        ["host.start"] = "HostStart",
        ["host.request"] = "HostRequest",
        ["host.lsp"] = "HostLsp",
        ["host.stop"] = "HostStop",
    };

    private static readonly string BuildConfiguration =
        typeof(DesignerHostDriverSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<(string Action, object Capture)> captures = [];
    private readonly List<object> hosts = [];

    private object? run;
    private string? caseName;
    private string? workspace;
    private string? evalYaml;
    private object? lastRequest;
    private object? endCapture;
    private object? failure;
    private bool failedBeforeTimeout;
    private object? lspSession;
    private string? emptyHostDir;
    private string? publishedHostDir;
    private TrxRun? childRun;
    private string? productDirectory;
    private List<string> productFiles = [];
    private List<(string Root, List<string> References)> harnessRoots = [];

    public DesignerHostDriverSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still stops its host.</summary>
    [AfterScenario]
    public void EndOpenCases()
    {
        if (this.run is not null && this.caseName is not null && ((IDictionary)AcceptanceBinding.Get(this.run, "Cases")!).Count > 0)
        {
            AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", "CaseEnd", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run, this.caseName));
        }
    }

    public void Dispose()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }
    }

    // ---------------- shared: run, case, host steps and case.end ----------------

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action) => this.BeginCase(name, action, _ => null);

    [Given("a workspace from {string} holding {string}")]
    public void GivenAWorkspace(string action, string file)
    {
        action.Should().Be("fixture.workspace");
        this.workspace = (string)Value(this.Step(action, string.Empty), "path")!;
        File.WriteAllText(Path.Combine(this.workspace, file), "package p\n\nallow := true\n");
    }

    [Given("{string} ran with {string}")]
    [When("{string} runs with {string}")]
    public void GivenActionRanWith(string action, string yaml) => this.Record(action, this.Step(action, yaml));

    [When("{string} runs")]
    public void WhenActionRuns(string action)
    {
        if (action == "case.end")
        {
            this.endCapture = this.Step(action, string.Empty);
            return;
        }

        this.Record(action, this.Step(action, string.Empty));
    }

    [Given("{string} ran with {string} and services {string}")]
    [When("a control {string} ran with {string} and services {string}")]
    public void GivenStartedWithServices(string action, string yaml, string services)
    {
        action.Should().Be("host.start");
        var started = this.Step(action, $"{yaml}\nservices: {services}");
        Value(started, "started").Should().Be(true, Value(started, "error") as string);
        this.Record(action, started);
    }

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        action.Should().Be("case.end");
        this.WhenActionRuns(action);
        Strings(Value(this.endCapture!, "leaks")).Should().BeEmpty("nothing is still running at case end (HC-11)");
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
        this.output.WriteLine($"case.end disposed {Value(this.endCapture!, "disposed")}");
    }

    // ---------------- Scenario: Request through the in-memory host ----------------

    [When("{string} sends {string}")]
    public void WhenHostRequestSends(string action, string request)
    {
        action.Should().Be("host.request");
        var parts = request.Split(' ', 2);
        this.lastRequest = this.Step(action, $"method: {parts[0]}\npath: {parts[1]}");
    }

    [Then("the capture has status {int}")]
    public void ThenTheCaptureHasStatus(int status) =>
        Value(this.lastRequest!, "status").Should().Be((long)status, Value(this.lastRequest!, "body") as string);

    [Then("{string} equals {string} with a non-empty {string} and {string}")]
    public void ThenJsonStatusAndNonEmptyFields(string path, string expected, string first, string second)
    {
        JsonAt(this.lastRequest!, path).Should().Be(expected);
        foreach (var field in new[] { first, second })
        {
            JsonAt(this.lastRequest!, field).Should().BeOfType<string>().Which.Should().NotBeNullOrWhiteSpace("{0} is reported", field);
        }

        ((string)Value(Value(this.lastRequest!, "headers")!, "Content-Type")!).Should().Contain("application/json");
    }

    [Then("{string} is the route {string} maps to {string}")]
    public void ThenTheRouteMapsTo(string route, string source, string record)
    {
        var text = File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, source));
        text.Should().MatchRegex($@"MapGet\(\s*""{Regex.Escape(route)}"".*new {record}\(", "the host maps {0} to {1}", route, record);
        text.Should().MatchRegex($@"record {record}\(string Status, string Version, string OpaCapabilities\)");
    }

    [Then("the {string} capture is started true on an in-memory host with that workspace as its root and no pid")]
    public void ThenStartedInMemory(string action)
    {
        var started = this.Last(action);
        Value(started, "started").Should().Be(true);
        Value(started, "workspaceRoot").Should().Be(this.workspace);
        Has(started, "pid").Should().BeFalse("an in-memory host has no process");
        Has(started, "error").Should().BeFalse();
        new Uri((string)Value(started, "baseUrl")!).IsAbsoluteUri.Should().BeTrue();
        var entry = this.Entry()!;
        AcceptanceBinding.Get(entry, "Process").Should().BeNull("mode: testServer starts no process");
        AcceptanceBinding.Get(entry, "Server").Should().NotBeNull("the host runs on TestServer through the product bridge");
    }

    // ---------------- Scenario: LSP session opens and closes ----------------

    [When("{string} runs {string} on session {string}")]
    public void WhenLspRuns(string action, string method, string session)
    {
        action.Should().Be("host.lsp");
        this.Record(method, this.Step(action, $"session: {session}\nmethod: {method}\nparams: {{ processId: null, rootUri: null, capabilities: {{}} }}"));
        Value(this.Step(action, $"session: {session}\nmethod: initialized\nnotification: true\nparams: {{}}"), "result").Should().BeNull();
    }

    [When("{string} closes session {string} with {string}")]
    public void WhenLspCloses(string action, string session, string method)
    {
        action.Should().Be("host.lsp");
        this.Record(method, this.Step(action, $"session: {session}\nmethod: {method}"));
    }

    [Then("the {string} capture shows the server capabilities and no error")]
    public void ThenCapabilities(string method)
    {
        var capture = this.Last(method);
        var capabilities = Value(Value(capture, "result")!, "capabilities")!;
        Keys(capabilities).Should().NotBeEmpty("the server advertises its capabilities");
        this.output.WriteLine($"server capabilities: {string.Join(", ", Keys(capabilities))}");
        Has(capture, "error").Should().BeFalse();
        Has(capture, "closeCode").Should().BeFalse("the session is still open after initialize");
        Value(capture, "notifications").Should().BeAssignableTo<IEnumerable>();
    }

    [Then("the {string} capture reports close code {int} and the host holds no open LSP session")]
    public void ThenClosed(string method, int code)
    {
        Value(this.Last(method), "closeCode").Should().Be((long)code, "the host closes the socket normally after shutdown and exit");
        ((IDictionary)AcceptanceBinding.Get(this.Entry()!, "Sessions")!).Count.Should().Be(0, "a closed session is released");
    }

    // ---------------- Scenario: The designer fixture ships only on the product side ----------------

    [Given("the {string} folder that {string} copies beside the {string} output")]
    public void GivenTheProductFolder(string folder, string targets, string project)
    {
        AcceptanceBinding.Host.GetName().Name.Should().Be(project);
        File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, "tests", "bdd", "bindings", "dotnet", targets))
            .Should().Contain($"$(OutDir){folder}\\");
        AcceptanceBinding.Constant("OpaNet.Acceptance.Product.ProductLoadContext", "FolderName").Should().Be(folder);
        this.productDirectory = Path.Combine(AcceptanceBinding.OutputDirectory, folder);
        Directory.Exists(this.productDirectory).Should().BeTrue("{0} is built before the E2E tests run", project);
    }

    [When("the closure test reads it and the loaded harness roots' GetReferencedAssemblies\\()")]
    public void WhenTheClosureTestReads()
    {
        this.productFiles = [.. Directory.EnumerateFiles(this.productDirectory!).Select(Path.GetFileName).Select(n => n!)];
        string[] rootTypes =
        [
            "OpaNet.Acceptance.OpaNetActions",
            "OpaNet.Acceptance.Product.IProductHost",
            "OpaNet.Acceptance.UnitTest.HostDriverTests",
        ];
        var roots = rootTypes.Select(t => AcceptanceBinding.Type(t).Assembly).ToList();
        roots.Add(AcceptanceBinding.Context.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance.MsTest")));
        roots.Add(AcceptanceBinding.Context.LoadFromAssemblyName(new AssemblyName("suiterun")));
        roots.Select(a => a.GetName().Name).Should().Contain(["OpaNet.Acceptance", "OpaNet.Acceptance.UnitTest", "OpaNet.Acceptance.MsTest", "suiterun"]);
        roots.Should().AllSatisfy(a => Path.GetDirectoryName(a.Location).Should().Be(AcceptanceBinding.OutputDirectory, "the harness roots load from the output root"));
        this.harnessRoots = [.. roots.Distinct().Select(a => (a.GetName().Name!, a.GetReferencedAssemblies().Select(n => n.Name!).ToList()))];
    }

    [Then("{string} holds {string} and {string}")]
    public void ThenProductHolds(string folder, string first, string second)
    {
        Path.GetFileName(this.productDirectory).Should().Be(folder);
        this.productFiles.Should().Contain([first, second]);
    }

    [Then("the output root holds {string} but not {string}")]
    public void ThenTheOutputRootHolds(string present, string absent)
    {
        File.Exists(Path.Combine(AcceptanceBinding.OutputDirectory, present)).Should().BeTrue("WebApplicationFactory reads the host's deps.json from the output root");
        File.Exists(Path.Combine(AcceptanceBinding.OutputDirectory, absent)).Should().BeFalse("the fixture loads only from product\\");
    }

    [Then("no harness root references {string} or {string}")]
    public void ThenNoHarnessRootReferences(string first, string second)
    {
        foreach (var (root, references) in this.harnessRoots)
        {
            references.Should().NotContain([first, second], "{0} is a harness root (D-33)", root);
        }
    }

    [Then("{string} passes in a child {string} of {string}")]
    public async Task ThenTheClosureTestPasses(string test, string command, string project)
    {
        command.Should().Be("dotnet test --no-build");
        UnitTestProject.Should().EndWith($"{project}.csproj");
        var run = await this.ChildTestAsync($"FullyQualifiedName~OpaNet.Acceptance.UnitTest.{test}", null);
        var method = test.Split('.').Last();
        run.Results.Should().ContainSingle(r => r.MethodName == method, run.Describe()).Which.Outcome.Should().Be("Passed", run.Describe());
        run.ExitCode.Should().Be(0, run.Describe());
    }

    // ---------------- Scenario: Host services carry test builtins and auto-advancing time ----------------

    [When("{string} posts {string} with a module whose rule calls {string}")]
    public void WhenPostsEval(string action, string request, string call)
    {
        action.Should().Be("host.request");
        var parts = request.Split(' ', 2);
        this.evalYaml = $"method: {parts[0]}\npath: {parts[1]}\njson: {{ query: data.t.ok, modules: [{{ path: t.rego, text: \"package t\\n\\nok := {call}\\n\" }}] }}";
        this.lastRequest = this.Step(action, this.evalYaml);
    }

    [When("{string} posts the same request to the control host")]
    public void WhenPostsTheSameRequest(string action)
    {
        action.Should().Be("host.request");
        this.lastRequest = this.Step(action, this.evalYaml!);
    }

    [Then("the status is {int} and the result is true")]
    public void ThenStatusAndResult(int status)
    {
        Value(this.lastRequest!, "status").Should().Be((long)status, Value(this.lastRequest!, "body") as string);
        List(JsonAt(this.lastRequest!, "json.results")).Should().Equal([true], "test.ok() is registered and returns true");
    }

    [Then("{string} is at least {int} and a whole multiple of {int}")]
    public void ThenDurationAdvanced(string path, int minimum, int step)
    {
        var durationMs = Convert.ToDouble(JsonAt(this.lastRequest!, path), CultureInfo.InvariantCulture);
        this.output.WriteLine($"{path} = {durationMs.ToString(CultureInfo.InvariantCulture)}");
        durationMs.Should().BeGreaterThanOrEqualTo(minimum, "the host's fake TimeProvider advances autoAdvanceMs on each read");
        (durationMs % step).Should().Be(0, "every fake-time read advances by exactly autoAdvanceMs");
    }

    [Then("only then is {string} asserted equal to {int}")]
    public void ThenDurationIsZero(string path, int expected)
    {
        // Ordered after the 200 and true result: an unregistered test.ok would give a 422 with no durationMs at all.
        Value(this.lastRequest!, "status").Should().Be(200L);
        Convert.ToDouble(JsonAt(this.lastRequest!, path), CultureInfo.InvariantCulture).Should().Be(expected, "fake time that never advances");
    }

    [Then("after {string}, a host started with services {string} answers the same request {int} with no {string}")]
    public void ThenUnregisteredBuiltinIsACompileError(string stop, string services, int status, string path)
    {
        this.Record(stop, this.Step(stop, string.Empty));
        this.GivenStartedWithServices("host.start", "mode: testServer", services);
        var response = this.Step("host.request", this.evalYaml!);
        Value(response, "status").Should().Be((long)status, Value(response, "body") as string);
        var json = Value(response, "json");
        if (json is not null)
        {
            Has(json, path.Split('.').Last()).Should().BeFalse("a compile error carries no {0}", path);
        }

        this.Record(stop, this.Step(stop, string.Empty));
    }

    [Then("{string} with services {string} fails the step naming {string}")]
    public void ThenStartWithServicesFails(string action, string services, string named)
    {
        var failed = this.Failing(action, $"services: {services}");
        ((string)AcceptanceBinding.Get(failed, "Message")!).Should().Contain(named).And.Contain("timeProvider: fake");
        this.Entry().Should().BeNull("a refused start leaves no host behind");
    }

    // ---------------- Scenario: Stop allows a restart and a cleanup stop ----------------

    [Then("the second {string} captures started true on a new host that answered {string} with {int}")]
    public void ThenSecondStart(string action, string request, int status)
    {
        var starts = this.captures.Where(c => c.Action == action).Select(c => c.Capture).ToList();
        starts.Should().HaveCount(2);
        Value(starts[1], "started").Should().Be(true);
        this.hosts.Should().HaveCount(2).And.OnlyHaveUniqueItems("the restart started a new host");
        this.hosts.Should().AllSatisfy(h => AcceptanceBinding.Get(h, "StillRunning").Should().Be(false, "both hosts were stopped by host.stop"));
        this.Entry().Should().BeNull("the case holds no host after its stops");
        request.Should().Be("GET /healthz");
        this.ThenTheCaptureHasStatus(status);
        JsonAt(this.lastRequest!, "json.status").Should().Be("ok", "the restarted host served the request");
    }

    [Then("the last {string} is a no-op capturing the previous exitCode with durationMs {int}")]
    public void ThenCleanupStop(string action, int durationMs)
    {
        var stops = this.captures.Where(c => c.Action == action).Select(c => c.Capture).ToList();
        stops.Should().HaveCount(3);
        Keys(stops[2]).Should().Equal("exitCode", "durationMs");
        Value(stops[2], "exitCode").Should().Be(Value(stops[1], "exitCode"));
        Value(stops[2], "durationMs").Should().Be((long)durationMs);
        Value(stops[1], "exitCode").Should().Be(0L, "an in-memory host stops with exit code 0");
    }

    [Then("{string} in a fresh case {string} that started no host fails the step naming {string}")]
    public void ThenStopInFreshCaseFails(string action, string name, string named)
    {
        this.caseName = name;
        this.Step("case.begin", string.Empty);
        ((string)AcceptanceBinding.Get(this.Failing(action, string.Empty), "Message")!).Should().Contain(named);
        this.Step("case.end", string.Empty);
    }

    // ---------------- Scenario: Waiting for diagnostics before initialize fails at once ----------------

    [When("{string} sends {string} with waitForNotification {string} on session {string} that never sent {string}")]
    public void WhenDidOpenBeforeInitialize(string action, string method, string waitFor, string session, string initialize)
    {
        action.Should().Be("host.lsp");
        initialize.Should().Be("initialize");
        var yaml = $"session: {session}\nmethod: {method}\nnotification: true\nwaitForNotification: {waitFor}\n"
            + "params: { textDocument: { uri: 'file:///w/p.rego', languageId: rego, version: 1, text: \"package p\\n\\nx := \" } }";
        using var budget = new CancellationTokenSource(StepBudget);
        var request = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, this.run!, this.caseName!, budget.Token)!;
        var act = () => AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", Handlers[action], request);
        var thrown = act.Should().Throw<Exception>().Which;
        this.failedBeforeTimeout = !budget.IsCancellationRequested;
        AcceptanceBinding.IsActionException(thrown).Should().BeTrue("the refusal is a step failure: {0}", thrown);
        this.failure = thrown;
    }

    [Then("the step fails naming the session {string} and {string}")]
    public void ThenFailsNaming(string session, string initialize) =>
        ((string)AcceptanceBinding.Get(this.failure!, "Message")!).Should().Contain($"'{session}'").And.Contain($"'{initialize}'").And.Contain("not initialized");

    [Then("it failed as a step failure before its step timeout fired, not as a timeout")]
    public void ThenFailedBeforeTimeout()
    {
        this.failedBeforeTimeout.Should().BeTrue("the step failed while its step timeout was still pending");
        var timedOut = AcceptanceBinding.Get(AcceptanceBinding.CallStatic("Bdd.Suite.Actions.ActionException", "TimedOut", "probe")!, "Reason");
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason).And.NotBe(timedOut);
    }

    [Then("session {string} is still open and not initialized")]
    public void ThenSessionOpen(string session)
    {
        var sessions = (IDictionary)AcceptanceBinding.Get(this.Entry()!, "Sessions")!;
        sessions.Contains(session).Should().BeTrue("the session opened on first use before the check");
        this.lspSession = sessions[session]!;
        AcceptanceBinding.Get(this.lspSession, "Initialized").Should().Be(false);
        AcceptanceBinding.Get(this.lspSession, "Ended").Should().Be(false);
    }

    [Then("session {string} was closed by {string}")]
    public void ThenSessionClosed(string session, string action)
    {
        action.Should().Be("case.end");
        AcceptanceBinding.Get(this.lspSession!, "Name").Should().Be(session);
        AcceptanceBinding.Get(this.lspSession!, "Ended").Should().Be(true, "case.end closes the host's LSP sessions");
    }

    // ---------------- Scenario: Process mode fails fast without a published host ----------------

    [Given("an AcceptanceRun whose {string} names an empty folder, with case {string} begun through {string}")]
    public void GivenARunOnAnEmptyHostDir(string variable, string name, string action)
    {
        variable.Should().Be(DesignerHostDirVariable);
        this.emptyHostDir = Path.Combine(this.NewFixture().Path, "designer-host");
        Directory.CreateDirectory(this.emptyHostDir);
        this.BeginCase(name, action, v => v == variable ? this.emptyHostDir : null);
        AcceptanceBinding.Get(this.run!, "DesignerHostDir").Should().Be(this.emptyHostDir);
    }

    [When("{string} runs with {string} and no published host")]
    public void WhenStartRunsWithoutAPublishedHost(string action, string yaml)
    {
        action.Should().Be("host.start");
        this.failure = this.Failing(action, yaml);
    }

    [Then("ActionException.Failed names the missing host path {string} in that folder")]
    public void ThenFailedNamesThePath(string dll)
    {
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        ((string)AcceptanceBinding.Get(this.failure!, "Message")!).Should().Contain(Path.Combine(this.emptyHostDir!, dll)).And.Contain(DesignerHostDirVariable);
    }

    [Then("no child process was started")]
    public void ThenNoChildProcess()
    {
        var items = this.Items();
        items.Contains(AcceptanceBinding.Constant(HostDriverType, "ItemKey")!).Should().BeFalse("no host was registered");
        items.Contains(AcceptanceBinding.Constant(HostDriverType, "LastExitCodeKey")!).Should().BeFalse("no process ran, so none exited");
        Directory.EnumerateFileSystemEntries(this.emptyHostDir!).Should().BeEmpty();
    }

    [Then("{string} reports no leaks with nothing disposed")]
    public void ThenCaseEndDisposedNothing(string action)
    {
        this.ThenCaseEndReportsNoLeaks(action);
        Value(this.endCapture!, "disposed").Should().Be(0L, "no host process was pushed on the case's ResourceStack");
    }

    // ---------------- Scenario: Process mode serves on loopback in CI ----------------

    [Given("the published host, from {string} into a TempDirFixture folder as {string} publishes it")]
    public async Task GivenThePublishedHost(string command, string job)
    {
        command.Should().Be("dotnet publish src/OpaNet.Designer.Host --no-build");
        File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, ".github", "workflows", "build.yml")).Should().Contain(job);
        this.publishedHostDir = Path.Combine(this.NewFixture().Path, "designer-host");
        var info = NewDotnet(
            "publish", Path.Combine(AcceptanceBinding.RepoRoot, "src", "OpaNet.Designer.Host", "OpaNet.Designer.Host.csproj"),
            "--configuration", BuildConfiguration, "--no-build", "-o", this.publishedHostDir, "-nodeReuse:false");
        var (exitCode, console) = await RunProcessAsync(info, ChildRunTimeout);
        exitCode.Should().Be(0, Tail(console));
        File.Exists(Path.Combine(this.publishedHostDir, "OpaNet.Designer.Host.dll")).Should().BeTrue(Tail(console));
        File.Exists(Path.Combine(this.publishedHostDir, "OpaNet.Designer.Host.runtimeconfig.json")).Should().BeTrue();
    }

    [Given("{string} is a test class tagged {string}")]
    public void GivenTheClassIsTagged(string name, string category)
    {
        var type = AcceptanceBinding.Type($"OpaNet.Acceptance.UnitTest.{name}");
        var attributes = type.GetCustomAttributesData();
        attributes.Should().Contain(a => a.AttributeType.Name == "TestClassAttribute");
        attributes.Where(a => a.AttributeType.Name == "TestCategoryAttribute")
            .SelectMany(a => a.ConstructorArguments).Select(a => a.Value as string).Should().Contain(category, "the gate's default filter keeps it off the gate");
    }

    [When("{string} runs in a child {string} with {string} set to the published host")]
    public async Task WhenTheCiOnlyClassRuns(string name, string command, string variable)
    {
        command.Should().Be("dotnet test --no-build");
        this.childRun = await this.ChildTestAsync($"TestCategory=ci-only&FullyQualifiedName~OpaNet.Acceptance.UnitTest.{name}", (variable, this.publishedHostDir!));
    }

    [When("an AcceptanceRun on the published host with case {string} starts {string} and requests {string}")]
    public void WhenAProcessHostServes(string name, string startYaml, string request)
    {
        this.BeginCase(name, "case.begin", v => v == DesignerHostDirVariable ? this.publishedHostDir : null);
        this.GivenActionRanWith("host.start", startYaml);
        this.WhenHostRequestSends("host.request", request);
    }

    [Then("every {string} test passed")]
    public void ThenEveryTestPassed(string name)
    {
        var run = this.childRun!;
        var methods = AcceptanceBinding.Type($"OpaNet.Acceptance.UnitTest.{name}").GetMethods()
            .Where(m => m.GetCustomAttributesData().Any(a => a.AttributeType.Name == "TestMethodAttribute")).Select(m => m.Name).ToList();
        methods.Should().NotBeEmpty();
        run.Results.Select(r => r.MethodName).Should().BeEquivalentTo(methods, run.Describe());
        run.Results.Should().AllSatisfy(r => r.Outcome.Should().Be("Passed", run.Describe()));
        run.ExitCode.Should().Be(0, run.Describe());
    }

    [Then("the base address is {string} with an OS-assigned port and a pid")]
    public void ThenTheBaseAddressIsLoopback(string host)
    {
        var started = this.Last("host.start");
        Value(started, "started").Should().Be(true, Value(started, "error") as string);
        var baseUrl = new Uri((string)Value(started, "baseUrl")!);
        baseUrl.Host.Should().Be(host);
        baseUrl.IsDefaultPort.Should().BeFalse();
        baseUrl.Port.Should().BeInRange(1, 65535, "--urls asked for port 0; the OS assigned it");
        Value(started, "pid").Should().BeOfType<long>().Which.Should().BeGreaterThan(0);
        AcceptanceBinding.Get(this.Entry()!, "Process").Should().NotBeNull("mode: process runs the published host");
    }

    [Then("the status is {int} and {string} equals {string}")]
    public void ThenStatusAndJson(int status, string path, string expected)
    {
        Value(this.lastRequest!, "status").Should().Be((long)status, Value(this.lastRequest!, "body") as string);
        JsonAt(this.lastRequest!, path).Should().Be(expected);
    }

    // ---------------- helpers ----------------

    private static object? Value(object map, string key) => AcceptanceBinding.Call(map, "Value", key);

    private static bool Has(object map, string key) => (bool)AcceptanceBinding.Call(map, "Has", key)!;

    private static List<string> Keys(object map) => [.. ((IEnumerable)AcceptanceBinding.Get(map, "Keys")!).Cast<string>()];

    private static object? JsonAt(object capture, string dotted) =>
        dotted.Split('.').Aggregate((object?)capture, (map, key) => map is null ? null : Value(map, key));

    private static List<object?> List(object? value) =>
        value.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().ToList();

    private static List<string> Strings(object? list) =>
        List(list).Select(item => item.Should().BeOfType<string>().Which).ToList();

    private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];

    private static ProcessStartInfo NewDotnet(params string[] args)
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        var info = new ProcessStartInfo(!string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet")
        {
            WorkingDirectory = AcceptanceBinding.RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var name in info.Environment.Keys.ToList())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                AlwaysUnset.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        return info;
    }

    // Exit and both output pipes share one budget, so a grandchild that holds the pipes fails within the limit.
    private static async Task<(int ExitCode, string Console)> RunProcessAsync(ProcessStartInfo info, TimeSpan limit)
    {
        var command = $"dotnet {string.Join(' ', info.ArgumentList)}";
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException($"{info.FileName} did not start.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"'{info.FileName}' could not be started; it must be on PATH for this scenario (no skip).", exception);
        }

        using (process)
        {
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(limit);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdout, stderr);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Already exited; only a grandchild held the pipes.
                }

                throw new TimeoutException($"{command} did not finish within {limit}.");
            }

            return (process.ExitCode, await stdout + await stderr);
        }
    }

    private void BeginCase(string name, string action, Func<string, string?> environment)
    {
        action.Should().Be("case.begin");
        this.run = AcceptanceBinding.StartRun(environment);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        this.caseName = name;
        Value(this.Step(action, string.Empty), "case").Should().Be($"fake/{name}");
    }

    private void Record(string action, object capture)
    {
        this.captures.Add((action, capture));
        if (action == "host.start" && Value(capture, "started") is true && this.Entry() is { } entry)
        {
            this.hosts.Add(entry);
        }
    }

    private object Last(string action) =>
        this.captures.LastOrDefault(c => c.Action == action).Capture ?? throw new InvalidOperationException($"No '{action}' capture was recorded.");

    private IDictionary Items()
    {
        var context = ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;
        return (IDictionary)AcceptanceBinding.Get(context, "Items")!;
    }

    private object? Entry() => this.Items()[AcceptanceBinding.Constant(HostDriverType, "ItemKey")!];

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable);
        var fixture = string.IsNullOrWhiteSpace(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.disposables.Add(fixture);
        return fixture;
    }

    /// <summary>
    /// Runs a handler, which must be implemented, under <see cref="StepBudget"/> and checks its capture against the
    /// catalog (keys an open shape leaves out by design, such as pid on TestServer, are not shape problems).
    /// </summary>
    private object Step(string action, string yaml)
    {
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        var budget = new CancellationTokenSource(StepBudget);
        var request = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, this.run!, this.caseName!, budget.Token)!;
        var handler = Task.Run(() => AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", Handlers[action], request));
        var finished = Task.WhenAny(handler, Task.Delay(StepBudget + StepBudget)).GetAwaiter().GetResult() == handler;
        _ = handler.ContinueWith(_ => budget.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        finished.Should().BeTrue("{0} finished within its step budget", action);
        var capture = handler.GetAwaiter().GetResult()!;
        var problems = ((IEnumerable<string>)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", action, capture)!)
            .Where(p => !p.Contains("missing key", StringComparison.Ordinal));
        problems.Should().BeEmpty("the {0} capture matches the catalog", action);
        return capture;
    }

    private object Failing(string action, string yaml)
    {
        using var budget = new CancellationTokenSource(StepBudget);
        var request = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, this.run!, this.caseName!, budget.Token)!;
        var act = () => AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", Handlers[action], request);
        var thrown = act.Should().Throw<Exception>().Which;
        AcceptanceBinding.IsActionException(thrown).Should().BeTrue("{0} is refused as a step failure, not a crash: {1}", action, thrown);
        AcceptanceBinding.Get(thrown, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        this.output.WriteLine($"{action} failed as expected: {thrown.Message}");
        return thrown;
    }

    private async Task<TrxRun> ChildTestAsync(string filter, (string Name, string Value)? variable)
    {
        var results = Path.Combine(this.NewFixture().Path, "results");
        var info = NewDotnet(
            "test", Path.Combine(AcceptanceBinding.RepoRoot, UnitTestProject), "--configuration", BuildConfiguration, "--no-build",
            "--logger", "trx;LogFileName=run.trx", "--results-directory", results, "-nodeReuse:false", "--filter", filter);
        if (variable is { } v)
        {
            info.Environment[v.Name] = v.Value;
        }

        var (exitCode, console) = await RunProcessAsync(info, ChildRunTimeout);
        var trx = Path.Combine(results, "run.trx");
        File.Exists(trx).Should().BeTrue("the TRX logger writes {0}.\n{1}", trx, Tail(console));
        var run = TrxRun.Parse($"dotnet test --filter \"{filter}\"", exitCode, console, XDocument.Load(trx));
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}, {run.Results.Count} result(s)");
        return run;
    }

    private sealed record TrxResult(string MethodName, string Outcome, string Message);

    private sealed record TrxRun(string Command, int ExitCode, string Console, IReadOnlyList<TrxResult> Results)
    {
        public static TrxRun Parse(string command, int exitCode, string console, XDocument trx)
        {
            XNamespace ns = TrxNamespace;
            var methods = trx.Descendants(ns + "UnitTest").ToDictionary(
                unitTest => (string)unitTest.Attribute("id")!,
                unitTest => (string?)unitTest.Element(ns + "TestMethod")?.Attribute("name") ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);
            var results = trx.Descendants(ns + "UnitTestResult")
                .Select(result => new TrxResult(
                    methods.GetValueOrDefault((string)result.Attribute("testId")!) ?? string.Empty,
                    (string)result.Attribute("outcome")!,
                    (string?)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message") ?? string.Empty))
                .ToList();
            return new TrxRun(command, exitCode, console, results);
        }

        public string Describe() =>
            $"{this.Command} exited {this.ExitCode}; results: {string.Join(", ", this.Results.Select(r => $"{r.MethodName}={r.Outcome} {r.Message}"))}\n{Tail(this.Console)}";
    }
}
