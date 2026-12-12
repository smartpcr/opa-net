// -----------------------------------------------------------------------
// <copyright file="h4-case-switch-onSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>h4-case-switch-on.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Network Host Telemetry
/// and Store Actions H4", Stage 5.6 H4 Case Switch On). The gate scenarios share one run of the real gate per test run:
/// the built <c>OpaNet.Acceptance.MsTest</c> and <c>OpaNet.Acceptance.UnitTest</c>, each with its own default filter, as
/// child <c>dotnet test --no-build</c> processes with the TRX logger, the journal and <c>OPANET_E2E_FS_ROOT</c> under the
/// OS temp directory, then <c>scripts/verify-acceptance-run.ps1</c>. The stub and fake-deadline scenarios also run the
/// real <c>httpstub.*</c> and <c>host.*</c> handlers in this process, with steps read from the committed suites. The
/// ledger scenarios run the built <c>suiterun</c> and the guard's <c>GuardRules</c> over the checkout read-only. Nothing
/// is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H4CaseSwitchOnSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_h4_case_switch_on";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string UnitTestNamespace = "OpaNet.Acceptance.UnitTest.";
    private const string HostDriverType = "OpaNet.Acceptance.Drivers.HostDriver";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(20);

    /// <summary>Bounds every in-process handler call, so a hung stub or host fails the step instead of the run.</summary>
    private static readonly TimeSpan StepBudget = TimeSpan.FromMinutes(2);

    /// <summary>The <c>OpaNetActions</c> method behind each action this feature drives in-process.</summary>
    private static readonly Dictionary<string, string> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = "CaseBegin",
        ["case.end"] = "CaseEnd",
        ["httpstub.start"] = "HttpStubStart",
        ["httpstub.requests"] = "HttpStubRequests",
        ["host.start"] = "HostStart",
        ["host.request"] = "HostRequest",
        ["host.stop"] = "HostStop",
    };

    // Step keys the suite runner consumes itself; they are never handler parameters.
    private static readonly HashSet<string> RunnerKeys = new(StringComparer.Ordinal)
    {
        "given", "when", "then", "and", "but", "action", "captureAs", "asserts", "timeoutSec",
    };

    private static Lazy<Task<GateRun>> gate = NewGate();

    private readonly IReqnrollOutputHelper output;
    private readonly List<(string Args, ProcessRun Run)> suiteruns = [];

    private List<LedgerCaseInfo> selected = [];
    private bool emptySelectionDeclared;
    private GateRun? run;
    private Dictionary<string, string>? treeBefore;
    private List<(string Case, string Suite, string Stage, string Catalog)> moves = [];

    private object? acceptanceRun;
    private string? caseName;
    private SuiteStep? stubStep;
    private Uri? stubUrl;
    private object? endCapture;
    private SuiteStep? hostStartStep;
    private SuiteStep? hostRequestStep;
    private object? requestCapture;
    private object? controlCapture;
    private TimeSpan clockMoved;

    public H4CaseSwitchOnSteps(IReqnrollOutputHelper output) => this.output = output;

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(H4CaseSwitchOnSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still stops its stub or host.</summary>
    [AfterScenario]
    public void EndOpenCases()
    {
        if (this.acceptanceRun is not null && this.caseName is not null && ((IDictionary)AcceptanceBinding.Get(this.acceptanceRun, "Cases")!).Count > 0)
        {
            AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.acceptanceRun, this.caseName));
        }
    }

    [AfterFeature]
    public static void DisposeGate()
    {
        if (gate.IsValueCreated && gate.Value.IsCompletedSuccessfully)
        {
            gate.Value.Result.Root.Dispose();
        }

        gate = NewGate();
    }

    // ---------------- case selection ----------------

    [Given("exactly {int} active {string} cases start {string} routes")]
    public void GivenTheStubCases(int expected, string stage, string action)
    {
        Ledger().ProviderOf(action).Should().Be(stage, "{0} is an H4-provided action", action);
        AllCases().Should().Contain(c => c.Actions.Contains(action), "the case reader reports {0} steps", action);
        this.selected = ActiveStageCases(stage).Where(c => c.Actions.Contains(action)).ToList();
        this.output.WriteLine($"{this.selected.Count} active {stage} case(s) start {action} routes: {string.Join(", ", this.selected.Select(c => c.Name))}");
        this.selected.Should().HaveCount(expected, "the feature declares {0} active {1} case(s) that start {2}: [{3}]",
            expected, stage, action, string.Join(", ", this.selected.Select(c => c.Key)));
        this.emptySelectionDeclared = expected == 0;
    }

    [Given("every other case that starts {string} routes is {string} in a product stage or carries {string} or {string}")]
    public void GivenEveryOtherStubCaseWaits(string action, string pending, string defer, string outOfScope)
    {
        var others = AllCases().Where(c => c.Actions.Contains(action) && !this.selected.Contains(c)).ToList();
        others.Should().NotBeEmpty("the committed suites start {0} routes", action);
        foreach (var c in others)
        {
            c.Tags.Should().NotContain("active", "{0} is not switched on", c.Key);
            var waits = (c.Tags.Contains(pending) && c.Tags.Any(t => t.StartsWith("stage-pg-", StringComparison.Ordinal)))
                || c.Tags.Contains(defer) || c.Tags.Contains(outOfScope);
            waits.Should().BeTrue("{0} waits for a product stage or is {1}/{2}: [{3}]", c.Key, defer, outOfScope, string.Join(", ", c.Tags));
        }

        this.output.WriteLine($"{others.Count} other case(s) start {action}: " +
            string.Join(", ", others.Select(c => $"{c.Name} ({c.Tags.FirstOrDefault(t => t.StartsWith("stage-pg-", StringComparison.Ordinal)) ?? c.Tags.FirstOrDefault(t => t is "defer" or "out")})")));
    }

    [Given("the active {string} cases that use {string}, including {string}")]
    public void GivenTheCasesIncluding(string stage, string actions, string catalogIds)
    {
        this.GivenTheCasesThatUse(stage, actions);
        foreach (var id in SplitList(catalogIds))
        {
            this.selected.Should().Contain(c => c.Tags.Contains(id), "{0} is an active {1} case that uses {2}", id, stage, actions);
        }
    }

    [Given("the active {string} cases that use {string}")]
    public void GivenTheCasesThatUse(string stage, string actions)
    {
        var wanted = SplitList(actions);
        this.selected = ActiveStageCases(stage).Where(c => c.Actions.Any(wanted.Contains)).ToList();
        this.output.WriteLine($"{this.selected.Count} active {stage} case(s) use {actions}: {string.Join(", ", this.selected.Select(c => c.Name))}");
        this.selected.Should().NotBeEmpty("{0} owes cases that use {1}", stage, actions);
        foreach (var action in wanted)
        {
            this.selected.Should().Contain(c => c.Actions.Contains(action), "some active {0} case uses {1}", stage, action);
        }
    }

    [Given("every {string} step of those cases runs {string}")]
    public void GivenEveryStepRuns(string action, string modeLine)
    {
        var expected = modeLine.Split(':', 2, StringSplitOptions.TrimEntries)[1];
        var catalog = File.ReadAllText(RepoPath("tests/bdd/schema/actions.catalog.yaml")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var entry = catalog.IndexOf($"\n  - name: {action}\n", StringComparison.Ordinal);
        entry.Should().BePositive("the catalog declares {0}", action);
        var fallback = Regex.Match(catalog[entry..], @"\{ name: mode, [^}]*default: (?<d>\w+) \}");
        fallback.Success.Should().BeTrue("{0} declares a mode default", action);
        fallback.Groups["d"].Value.Should().Be(expected, "a {0} step without mode runs the catalog default", action);

        var steps = 0;
        foreach (var c in this.selected)
        {
            foreach (var step in CaseSteps(c.File, c.Name).Where(s => s.Action == action))
            {
                steps++;
                var mode = Regex.Match(step.Parameters, @"^mode:\s*(?<m>\S+)\s*$", RegexOptions.Multiline);
                (mode.Success ? mode.Groups["m"].Value : fallback.Groups["d"].Value)
                    .Should().Be(expected, "{0} starts its host on TestServer, never as a process", c.Key);
            }
        }

        this.output.WriteLine($"{steps} {action} step(s) in {this.selected.Count} case(s), each {modeLine}");
        steps.Should().BeGreaterThanOrEqualTo(this.selected.Count(c => c.Actions.Contains(action)));
    }

    // ---------------- the gate ----------------

    [When("the gate runs the acceptance projects on this leg")]
    public async Task WhenTheGateRuns()
    {
        this.run = await gate.Value;
        this.output.WriteLine($"{this.run.MsTest.Command} -> exit {this.run.MsTest.ExitCode}");
        this.output.WriteLine($"{this.run.UnitTest.Command} -> exit {this.run.UnitTest.ExitCode}");
        this.run.MsTest.ExitCode.Should().Be(0, this.run.MsTest.Describe());
        this.run.UnitTest.ExitCode.Should().Be(0, this.run.UnitTest.Describe());
    }

    [Then("every expanded test of those cases in the acceptance TRX is {string}")]
    public void ThenEveryExpandedTestPasses(string outcome)
    {
        if (this.selected.Count == 0)
        {
            this.emptySelectionDeclared.Should().BeTrue("an empty case selection checks no test unless the feature declares it");
        }

        var results = Results(this.run!.MsTestTrx);
        foreach (var c in this.selected)
        {
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().NotBeEmpty("the gate runs the active case {0}", c.Name);
            tests.Where(t => t.Outcome != outcome).Select(t => $"{t.Name}: {t.Outcome}: {t.Message}").Should().BeEmpty();
        }

        var waiting = AllCases().Where(c => !c.Tags.Contains("active") && c.Actions.Contains("httpstub.start")).Select(c => c.Name).ToList();
        results.Where(r => waiting.Any(name => BelongsTo(r.Name, name))).Select(r => r.Name)
            .Should().BeEmpty("the gate runs no pending, deferred or out-of-scope stub case");
        this.output.WriteLine($"{this.selected.Count} selected case(s), {results.Count(r => this.selected.Any(c => BelongsTo(r.Name, c.Name)))} expanded test(s), all {outcome}");
    }

    [Then("the acceptance TRX holds at least one test for each of those cases and every one of them is {string}")]
    public void ThenEachSelectedCasePasses(string outcome)
    {
        this.selected.Should().NotBeEmpty();
        this.ThenEveryExpandedTestPasses(outcome);
    }

    [Then("every expanded test of {string} in the acceptance TRX is {string}")]
    public void ThenEveryTestOfCatalogIdPasses(string catalogId, string outcome)
    {
        var cases = AllCases().Where(c => c.Tags.Contains(catalogId) && c.Tags.Contains("active")).ToList();
        cases.Should().NotBeEmpty("{0} has an active case", catalogId);
        var results = Results(this.run!.MsTestTrx);
        foreach (var c in cases)
        {
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().NotBeEmpty("the gate runs {0}", c.Name);
            tests.Where(t => t.Outcome != outcome).Select(t => $"{t.Name}: {t.Outcome}: {t.Message}").Should().BeEmpty();
            this.output.WriteLine($"{c.Name}: {tests.Count} test(s) {outcome}");
        }
    }

    [Then("every {string} test in the UnitTest TRX is {string}, including {string}")]
    public void ThenEveryClassTestPassesIncluding(string classes, string outcome, string method)
    {
        var tests = this.ClassResults(classes, outcome);
        tests.Select(r => r.Name).Should().Contain(method);
    }

    [Then("every {string} test in the UnitTest TRX is {string}")]
    public void ThenEveryClassTestPasses(string classes, string outcome) => this.ClassResults(classes, outcome);

    // ---------------- stub routes in-process ----------------

    [When("the routes of the first {string} step of {string} in {string} start through {string} in a case of this process")]
    public void WhenTheRoutesStart(string action, string name, string suite, string handlerAction)
    {
        handlerAction.Should().Be(action);
        this.stubStep = CaseSteps(suite, name).First(s => s.Action == action);
        this.output.WriteLine($"{suite}#{name} {action}:\n{this.stubStep.Parameters}");
        this.stubStep.Parameters.Should().NotContain("${", "the step is template-free").And.NotContainEquivalentOf("port:", "the OS assigns the port");

        this.BeginCase($"h4-stub-{name}");
        var started = this.Step(action, this.stubStep.Parameters);
        var stubName = Regex.Match(this.stubStep.Parameters, @"^name:\s*(?<n>\S+)", RegexOptions.Multiline) is { Success: true } m ? m.Groups["n"].Value : "stub";
        Value(started, "name").Should().Be(stubName);
        this.stubUrl = new Uri((string)Value(started, "url")!);
        this.output.WriteLine($"{action} captured url {this.stubUrl}");
    }

    [Then("the captured url is {string} on {string} with an OS-assigned port and only {string} listens on it")]
    public void ThenTheCapturedUrl(string scheme, string host, string address)
    {
        this.stubUrl!.Scheme.Should().Be(scheme);
        this.stubUrl.Host.Should().Be(host);
        IPAddress.IsLoopback(IPAddress.Parse(this.stubUrl.Host)).Should().BeTrue();
        this.stubUrl.IsDefaultPort.Should().BeFalse("the url carries the port the OS assigned");
        var listeners = this.ListenersOnStubPort();
        listeners.Should().NotBeEmpty("the stub listens on port {0}", this.stubUrl.Port);
        listeners.Select(l => l.Address).Should().AllBeEquivalentTo(IPAddress.Parse(address), "the fixture binds 127.0.0.1 only");
    }

    [Then("every route of that step answers its status, headers and body over loopback")]
    public async Task ThenEveryRouteAnswers()
    {
        var routes = ParseRoutes(this.stubStep!.Parameters);
        routes.Should().NotBeEmpty();
        using var budget = new CancellationTokenSource(StepBudget);
        using var client = new HttpClient();
        foreach (var route in routes)
        {
            using var message = new HttpRequestMessage(new HttpMethod(route.Method), new Uri(this.stubUrl!, route.Path));
            using var response = await client.SendAsync(message, budget.Token);
            var body = await response.Content.ReadAsStringAsync(budget.Token);
            ((int)response.StatusCode).Should().Be(route.Status, "{0} {1}: {2}", route.Method, route.Path, body);
            foreach (var (header, value) in route.Headers)
            {
                if (header.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    response.Content.Headers.ContentType?.MediaType.Should().Be(value, "{0} {1} answers its media type", route.Method, route.Path);
                    continue;
                }

                var values = response.Headers.TryGetValues(header, out var h) ? h : response.Content.Headers.TryGetValues(header, out var ch) ? ch : [];
                string.Join(", ", values).Should().Be(value, "{0} {1} answers header {2}", route.Method, route.Path, header);
            }

            if (route.Body is not null)
            {
                body.Should().Be(route.Body, "{0} {1} answers its body byte for byte", route.Method, route.Path);
            }

            if (route.Json.Count > 0)
            {
                var json = JsonNode.Parse(body)!.AsObject();
                json.Select(p => p.Key).Should().BeEquivalentTo(route.Json.Keys);
                foreach (var (key, value) in route.Json)
                {
                    json[key]!.ToString().Should().Be(value, "{0} {1} answers {2}: {3}", route.Method, route.Path, key, value);
                }
            }
        }

        var journal = this.Step("httpstub.requests", string.Empty);
        Value(journal, "count").Should().Be((long)routes.Count, "the stub journaled each request once");
        this.output.WriteLine($"{routes.Count} route(s) answered over {this.stubUrl}");
    }

    [When("{string} runs")]
    public void WhenActionRuns(string action)
    {
        action.Should().Be("case.end");
        this.endCapture = this.Step(action, string.Empty);
    }

    [Then("it reports no leaks")]
    public void ThenItReportsNoLeaks()
    {
        Strings(Value(this.endCapture!, "leaks")).Should().BeEmpty("nothing is still running at case end (HC-11)");
        ((IDictionary)AcceptanceBinding.Get(this.acceptanceRun!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
    }

    [Then("a new TCP connection to the stub's port is refused")]
    public async Task ThenAConnectionIsRefused()
    {
        using var budget = new CancellationTokenSource(StepBudget);
        using var probe = new TcpClient();
        var act = async () => await probe.ConnectAsync(IPAddress.Loopback, this.stubUrl!.Port, budget.Token);
        (await act.Should().ThrowAsync<SocketException>()).Which.SocketErrorCode.Should().Be(SocketError.ConnectionRefused);
    }

    [Then("no TCP listener remains on the stub's port")]
    public void ThenNoListenerRemains() =>
        this.ListenersOnStubPort().Should().BeEmpty("case.end released port {0}", this.stubUrl!.Port);

    // ---------------- fake deadline in-process ----------------

    [Given("the {string} step of {string} in {string} with {string} and services {string} and {string}")]
    public void GivenTheHostStartStep(string action, string name, string suite, string mode, string clock, string advance)
    {
        var c = AllCases().Where(x => x.File == suite && x.Name == name).Should().ContainSingle().Subject;
        c.Tags.Should().Contain(["active", "stage-h4", "gate"]);
        this.hostStartStep = CaseSteps(suite, name).First(s => s.Action == action);
        this.output.WriteLine($"{action}:\n{this.hostStartStep.Parameters}");
        foreach (var expected in new[] { mode, clock, advance })
        {
            this.hostStartStep.Parameters.Should().Contain(expected);
        }
    }

    [Given("its {string} step that posts {string} with the query {string}, {string} and {string}")]
    public void GivenItsRequestStep(string action, string path, string query, string timeoutMs, string timeoutSec)
    {
        var steps = CaseSteps(this.hostStartStep!.Suite, this.hostStartStep.Case);
        this.hostRequestStep = steps.Where(s => s.Action == action && s.Parameters.Contains($"query: {query}", StringComparison.Ordinal))
            .Should().ContainSingle("{0} posts the CPU-bound query once", this.hostStartStep.Case).Subject;
        this.output.WriteLine($"{action} (timeoutSec {this.hostRequestStep.TimeoutSec}):\n{this.hostRequestStep.Parameters}");
        this.hostRequestStep.Parameters.Should().Contain("method: POST").And.Contain($"path: {path}").And.Contain(timeoutMs);
        this.hostRequestStep.TimeoutSec.Should().Be(int.Parse(timeoutSec.Split(':')[1].Trim(), CultureInfo.InvariantCulture));
    }

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action)
    {
        action.Should().Be("case.begin");
        this.BeginCase(name);
    }

    [When("{string} runs that step in this process")]
    public void WhenHostStartRuns(string action)
    {
        action.Should().Be("host.start");
        var started = this.Step(action, this.hostStartStep!.Parameters);
        Value(started, "started").Should().Be(true, (string?)Value(started, "error"));
        var entry = this.HostEntry();
        AcceptanceBinding.Get(entry, "AdvancingClock").Should().NotBeNull("autoAdvanceMs makes the host's fake clock advance while a request is in flight");
        AcceptanceBinding.Get(entry, "AdvanceStep").Should().Be(TimeSpan.FromMilliseconds(100));
    }

    [When("{string} runs that step in this process within its {string} of wall time")]
    public void WhenHostRequestRuns(string action, string key)
    {
        action.Should().Be("host.request");
        key.Should().Be("timeoutSec");
        var limit = TimeSpan.FromSeconds(this.hostRequestStep!.TimeoutSec!.Value);
        var clock = AcceptanceBinding.Get(this.HostEntry(), "AdvancingClock")!;
        var before = (DateTimeOffset)AcceptanceBinding.Call(clock, "GetUtcNow")!;
        var watch = Stopwatch.StartNew();
        this.requestCapture = this.Step(action, this.hostRequestStep.Parameters, limit);
        watch.Stop();
        this.clockMoved = (DateTimeOffset)AcceptanceBinding.Call(clock, "GetUtcNow")! - before;
        this.output.WriteLine($"{action} returned {Value(this.requestCapture, "status")} after {watch.Elapsed.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture)}s of wall time; fake time moved {this.clockMoved.TotalMilliseconds} ms");
        watch.Elapsed.Should().BeLessThan(limit, "the deadline fires within the step's timeoutSec (D-46 (b))");
    }

    [Then("the capture has status {int} and a body containing {string}")]
    public void ThenTheCaptureHasStatus(int status, string text)
    {
        var body = (string?)Value(this.requestCapture!, "body");
        Value(this.requestCapture!, "status").Should().Be((long)status, body);
        body.Should().Contain(text);
    }

    [Then("the host's fake clock moved forward by at least {int} ms while the request was in flight")]
    public void ThenTheClockMoved(int ms) =>
        this.clockMoved.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(ms), "host.request advanced fake time so the deadline fired");

    [When("{string} runs again with services {string} only, after {string}")]
    public void WhenHostStartsAgain(string action, string services, string stop)
    {
        this.Step(stop, string.Empty);
        var started = this.Step(action, $"mode: testServer\nservices: {{ {services} }}");
        Value(started, "started").Should().Be(true, (string?)Value(started, "error"));
        AcceptanceBinding.Get(this.HostEntry(), "AdvancingClock").Should().BeNull("a host without autoAdvanceMs advances nothing");
    }

    [When("{string} runs the same request with {string}")]
    public void WhenTheSameRequestRuns(string action, string extra)
    {
        this.controlCapture = this.Step(action, this.hostRequestStep!.Parameters + "\n" + extra);
        this.output.WriteLine($"control {action}: cancelled={Value(this.controlCapture, "cancelled")} status={Value(this.controlCapture, "status")}");
    }

    [Then("that capture is cancelled, because fake time that never moves never fires the deadline")]
    public void ThenTheControlIsCancelled() =>
        Value(this.controlCapture!, "cancelled").Should().Be(true, "only the step's own cancelAfterMs cut the request");

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        this.WhenActionRuns(action);
        this.ThenItReportsNoLeaks();
    }

    // ---------------- provider closure ----------------

    [Given("the checkout's HEAD commit")]
    public async Task GivenTheHeadCommit()
    {
        var info = NewStartInfo("git");
        foreach (var arg in new[] { "rev-parse", "HEAD" })
        {
            info.ArgumentList.Add(arg);
        }

        var git = await RunAsync(info, ProcessTimeout);
        git.ExitCode.Should().Be(0, git.Describe());
        var sha = git.StdOut.Trim();
        sha.Should().MatchRegex("^[0-9a-f]{40}$");
        this.output.WriteLine($"headSha {sha}");
    }

    [Given("the checked-out {string} has {string} closed with a closedIn matching {string} and owes {int}")]
    public void GivenTheStageIsClosedAndOwes(string stages, string stage, string pattern, int owes)
    {
        File.Exists(RepoPath(stages)).Should().BeTrue();
        this.ThenStageIsClosed(stage, pattern, owes);
    }

    [Given("the checked-out {string} has {string} closed with a closedIn matching {string}")]
    public void GivenTheStagesAreClosed(string stages, string ids, string pattern)
    {
        File.Exists(RepoPath(stages)).Should().BeTrue();
        foreach (var id in SplitList(ids))
        {
            var entry = Stage(id);
            entry.IsClosed.Should().BeTrue("{0} is closed", id);
            entry.ClosedIn.Should().MatchRegex(pattern);
            this.output.WriteLine($"{id}: closed in {entry.ClosedIn}, owes {entry.Owes}");
        }
    }

    [Given("{string} provides {string}")]
    public void GivenTheStageProvides(string stage, string actions)
    {
        var ledger = Ledger();
        foreach (var action in SplitList(actions))
        {
            ledger.ProviderOf(action).Should().Be(stage, "{0} provides {1}", stage, action);
        }
    }

    [Then("the guard's HC-26 rule over the checked-out suites and ledger reports 0 violations")]
    public void ThenHc26Holds()
    {
        var errors = ActiveProvidersClosed(AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath("tests/bdd/stages.yaml"))!);
        errors.Should().BeEmpty("every action an active case reaches is provided by a closed stage (HC-26)");
        this.output.WriteLine($"HC-26: 0 violation(s) over {AllCases().Count(c => c.Tags.Contains("active"))} active case(s)");
    }

    [Then("active {string} cases reach {string}, each provided by {string}")]
    public void ThenActiveCasesReach(string stage, string actions, string provider)
    {
        var cases = ActiveStageCases(stage);
        foreach (var action in SplitList(actions))
        {
            var users = cases.Where(c => c.Actions.Contains(action)).ToList();
            users.Should().NotBeEmpty("an active {0} case reaches {1}", stage, action);
            Ledger().ProviderOf(action).Should().Be(provider);
            this.output.WriteLine($"{action}: {users.Count} active {stage} case(s), provided by {provider}");
        }
    }

    [Then("with {string} reopened in memory the HC-26 rule reports each active {string} case's {string} as provided by a stage that is not closed")]
    public void ThenReopenedStageViolatesHc26(string stage, string caseStage, string action)
    {
        var loaded = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath("tests/bdd/stages.yaml"))!;
        var reopened = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Parse", (string)AcceptanceBinding.Call(loaded, "WithReopened", stage)!)!;
        var errors = ActiveProvidersClosed(reopened);
        var users = ActiveStageCases(caseStage).Where(c => c.Actions.Contains(action)).ToList();
        users.Should().NotBeEmpty();
        foreach (var c in users)
        {
            errors.Should().Contain(e => e.Contains($" {c.Name}: '{action}' is provided by {stage}, which is not closed (HC-26)", StringComparison.Ordinal),
                "reopening {0} breaks HC-26 for {1}", stage, c.Key);
        }

        this.output.WriteLine($"{stage} reopened in memory: {errors.Count} HC-26 violation(s), e.g. {errors.FirstOrDefault()}");
    }

    // ---------------- gate exactly the active set ----------------

    [Given("every case tagged {string} carries one of {string}")]
    public void GivenEveryActiveCaseCarries(string tag, string stages)
    {
        var ids = SplitList(stages);
        AllCases().Where(c => c.Tags.Contains(tag) && !ids.Any(c.Tags.Contains)).Select(c => c.Key)
            .Should().BeEmpty("only closed harness stages have switched cases on");
    }

    [When("{string} verifies the gate's results directory")]
    public void WhenTheScriptVerifies(string script)
    {
        this.run.Should().NotBeNull("the gate ran first");
        File.Exists(RepoPath(script)).Should().BeTrue("{0} is committed", script);
        this.output.WriteLine($"{this.run!.Verifier.Command} -> exit {this.run.Verifier.ExitCode}");
        this.run.Verification.Should().NotBeNull("the script prints a RunVerification JSON object.\n{0}", this.run.Verifier.Describe());
        this.output.WriteLine(this.run.Verification!.ToJsonString());
    }

    [Then("the verifier exits 0 with no violation")]
    public void ThenTheVerifierPasses()
    {
        this.run!.Verifier.ExitCode.Should().Be(0, this.run.Verifier.Describe());
        ((bool?)this.run.Verification!["passed"]).Should().BeTrue();
        JsonStrings(this.run.Verification["violations"]).Should().BeEmpty();
    }

    [Then("the verifier's {string} equals the number of {string}-tagged {string} cases, at most the {string} owes")]
    public void ThenLedgerCasesEqualsGateCases(string field, string tag, string stages, string owesStages)
    {
        var ids = SplitList(stages);
        var cases = AllCases().Count(c => c.Tags.Contains(tag) && c.Tags.Contains("active") && ids.Any(c.Tags.Contains));
        var owes = SplitList(owesStages).Sum(id => Stage(id).Owes);
        this.output.WriteLine($"{field} {this.run!.Verification![field]}; {tag}-tagged active cases {cases}; owes {owes}");
        ((int)this.run.Verification![field]!).Should().Be(cases, "the gate executed exactly the {0}-tagged {1} cases (D-19)", tag, stages);
        cases.Should().BeLessThanOrEqualTo(owes);
    }

    [Then("the verifier's {string}, {string}, {string} and {string} lists are all empty")]
    public void ThenTheVerifierListsAreEmpty(string a, string b, string c, string d)
    {
        var rows = this.run!.Verification!["caseRows"]!.AsObject();
        foreach (var name in new[] { a, b, c })
        {
            JsonStrings(rows[name]).Should().BeEmpty("caseRows.{0}", name);
        }

        JsonStrings(this.run.Verification[d]).Should().BeEmpty(d);
    }

    [Then("every test in the acceptance TRX belongs to an {string} case of {string}")]
    public void ThenEveryTestBelongsToAnActiveCase(string tag, string stages)
    {
        var ids = SplitList(stages);
        var names = AllCases().Where(c => c.Tags.Contains(tag) && ids.Any(c.Tags.Contains)).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var results = Results(this.run!.MsTestTrx);
        results.Should().NotBeEmpty();
        results.Where(r => !names.Contains(CaseOf(r.Name))).Select(r => r.Name).Should().BeEmpty("the gate runs nothing but the active set");
        this.output.WriteLine($"{results.Count} TRX test(s) over {results.Select(r => CaseOf(r.Name)).Distinct().Count()} active case(s)");
    }

    // ---------------- ledger ----------------

    [Given("the checked-out {string} and suites")]
    public void GivenTheCheckout(string stages)
    {
        File.Exists(RepoPath(stages)).Should().BeTrue();
        this.treeBefore = HashLedgerTree();
        this.treeBefore.Should().NotBeEmpty();
    }

    [When("the built {string} runs over the checkout")]
    public async Task WhenSuiterunRuns(string command)
    {
        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        args[0].Should().Be("suiterun");
        this.treeBefore ??= HashLedgerTree();
        var dll = RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        var info = NewStartInfo(DotnetCommand());
        info.ArgumentList.Add(dll);
        foreach (var arg in args.Skip(1))
        {
            info.ArgumentList.Add(arg);
        }

        var result = await RunAsync(info, ProcessTimeout);
        this.output.WriteLine(result.Describe());
        this.suiteruns.Add((string.Join(' ', args.Skip(1)), result));
    }

    [Then("it exits {int} and prints {string}")]
    public void ThenItExitsAndPrints(int code, string text)
    {
        var last = this.suiteruns.Should().NotBeEmpty().And.Subject.Last().Run;
        last.ExitCode.Should().Be(code, last.Describe());
        last.StdOut.Should().Contain(text);
    }

    [Then("{string} is closed with a closedIn matching {string} and owes {int}")]
    public void ThenStageIsClosed(string stage, string pattern, int owes)
    {
        var entry = Stage(stage);
        entry.IsClosed.Should().BeTrue("{0} is closed", stage);
        entry.ClosedIn.Should().MatchRegex(pattern);
        entry.Owes.Should().Be(owes);
        this.output.WriteLine($"{stage}: closed in {entry.ClosedIn}, owes {entry.Owes}");
    }

    [Then("these cases carry their product stage and {string} and not {string}:")]
    public void ThenTheseCasesCarry(string tag, string absent, Table table)
    {
        this.moves = table.Rows.Select(r => (r["case"], r["suite"], r["stage"], r["catalog"])).ToList();
        this.moves.Should().HaveCount(5, "D-47 (a) moves five H4 cases");
        var all = AllCases();
        foreach (var (name, suite, stage, catalog) in this.moves)
        {
            var c = all.Where(x => x.File == suite && x.Name == name).Should().ContainSingle("{0} declares {1}", suite, name).Subject;
            c.Tags.Should().Contain([catalog, stage, tag]).And.NotContain(absent).And.NotContain("active");
            Stage(stage).Cases.Should().Contain(catalog, "{0} lists {1}", stage, catalog);
            Stage(stage).IsClosed.Should().BeFalse("{0} is a product stage still to come", stage);
        }
    }

    [Then("each of {string} owes the number of cases tagged with it")]
    public void ThenEachStageOwesItsTagCount(string stages)
    {
        var all = AllCases();
        foreach (var id in SplitList(stages))
        {
            var count = all.Count(c => c.Tags.Contains(id));
            Stage(id).Owes.Should().Be(count, "{0} owes its tag count", id);
            this.output.WriteLine($"{id}: owes {count}");
        }
    }

    [Then("the HC-23 move table of {string} has {int} rows, at most {int}, and lists each of those moves from {string}")]
    public void ThenTheMoveTableHasRows(string document, int rows, int cap, string from)
    {
        var lines = File.ReadAllText(RepoPath(document)).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        // The move table follows the paragraph that counts the moves against HC-23's cap; a later table with the same
        // header records the H0 re-derivation, which is not an HC-23 move.
        var lead = Array.FindIndex(lines, l => l.Contains("within HC-23's 20", StringComparison.Ordinal));
        lead.Should().BePositive("{0} counts the HC-23 moves against the cap", document);
        var header = Array.FindIndex(lines, lead, l => l.Trim() == "| Case | Was | Now | Cause |");
        header.Should().BeGreaterThan(lead, "{0} holds the HC-23 move table", document);
        lines[header + 1].Should().StartWith("| ---");
        var table = lines.Skip(header + 2).TakeWhile(l => l.StartsWith('|')).ToList();
        this.output.WriteLine($"HC-23 move table: {table.Count} row(s), {table.Count(l => l.Contains($"| {from} |", StringComparison.Ordinal))} from {from}");
        table.Should().HaveCount(rows);
        table.Count.Should().BeLessThanOrEqualTo(cap, "D-11 caps HC-23 at {0} moves", cap);

        this.moves.Should().NotBeEmpty();
        foreach (var (_, suite, stage, catalog) in this.moves)
        {
            var row = $"| {catalog} ({suite[..2]}) | {from} | PG-{stage["stage-pg-".Length..]} |";
            table.Should().Contain(l => l.StartsWith(row, StringComparison.Ordinal), "the table records the D-47 (a) move of {0}", catalog);
        }

        table.Count(l => l.Contains($"| {from} |", StringComparison.Ordinal)).Should().Be(this.moves.Count, "{0} moved exactly these cases", from);
    }

    [Then("no suiterun run changed a file under {string}")]
    public void ThenNothingChanged(string _)
    {
        this.suiteruns.Should().NotBeEmpty();
        HashLedgerTree().Should().Equal(this.treeBefore!, "a ledger check writes nothing");
    }

    // ---------------- helpers ----------------

    private static Lazy<Task<GateRun>> NewGate() => new(RunGateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    // The gate on this leg: MsTest and UnitTest with their own default filters (UnitTest's AcceptanceGuardTests writes
    // acceptance-expected.json beside the journal), then the verifier over both.
    private static async Task<GateRun> RunGateAsync()
    {
        var root = new TempDirFixture();
        try
        {
            var results = root.Combine("results");
            var fsRoot = root.Combine("fsroot");
            Directory.CreateDirectory(results);
            Directory.CreateDirectory(fsRoot);
            var journal = Path.Combine(results, "acceptance-executed.jsonl");

            var info = TestStartInfo(RepoPath($"{BindingsDirectory}/{MsTestProject}/{MsTestProject}.csproj"), MsTestProject, results);
            info.Environment[JournalVariable] = journal;
            info.Environment[AcceptanceBinding.FsRootVariable] = fsRoot;
            var msTest = await RunAsync(info, ProcessTimeout);

            var unitInfo = TestStartInfo(RepoPath($"{BindingsDirectory}/{UnitTestProject}/{UnitTestProject}.csproj"), UnitTestProject, results);
            unitInfo.Environment[JournalVariable] = journal;
            var unitTest = await RunAsync(unitInfo, ProcessTimeout);

            var verifierInfo = NewStartInfo("pwsh");
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/verify-acceptance-run.ps1"), "-ResultsDirectory", results })
            {
                verifierInfo.ArgumentList.Add(arg);
            }

            var verifier = await RunAsync(verifierInfo, ProcessTimeout);
            return new GateRun(root, msTest, unitTest, verifier, ParseLastJsonObject(verifier.StdOut)?.AsObject(),
                FindTrx(results, $"{MsTestProject}.dll"), FindTrx(results, $"{UnitTestProject}.dll"));
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    private List<(string Class, string Name, string Outcome, string? Message)> ClassResults(string classes, string outcome)
    {
        var all = ResultsWithClass(this.run!.UnitTestTrx);
        var found = new List<(string Class, string Name, string Outcome, string? Message)>();
        foreach (var name in SplitList(classes))
        {
            var tests = all.Where(r => r.Class == UnitTestNamespace + name).ToList();
            tests.Should().NotBeEmpty("the gate's UnitTest run holds {0}", name);
            tests.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty("every {0} test is {1}", name, outcome);
            this.output.WriteLine($"{name}: {tests.Count} test(s) {outcome}");
            found.AddRange(tests);
        }

        return found;
    }

    private static List<string> ActiveProvidersClosed(object ledger)
    {
        var paths = Directory.GetFiles(RepoPath("tests/bdd/suites"), "*.yml").Order(StringComparer.Ordinal).ToList();
        var suites = Array.CreateInstance(AcceptanceBinding.Type("OpaNet.Acceptance.Ledger.LedgerSuite"), paths.Count);
        for (var i = 0; i < paths.Count; i++)
        {
            suites.SetValue(AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", paths[i]), i);
        }

        return ((IEnumerable)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.GuardRules", "ActiveProvidersClosed", suites, ledger)!)
            .Cast<string>().ToList();
    }

    private static LedgerView Ledger() =>
        new(AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath("tests/bdd/stages.yaml"))!);

    private static List<LedgerCaseInfo> AllCases()
    {
        var cases = new List<LedgerCaseInfo>();
        foreach (var path in Directory.GetFiles(RepoPath("tests/bdd/suites"), "*.yml").Order(StringComparer.Ordinal))
        {
            var suite = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", path)!;
            foreach (var c in (IEnumerable)AcceptanceBinding.Get(suite, "Cases")!)
            {
                cases.Add(new LedgerCaseInfo(
                    Path.GetFileName(path),
                    (string)AcceptanceBinding.Get(c, "Name")!,
                    ((IEnumerable)AcceptanceBinding.Get(AcceptanceBinding.Get(c, "Tags")!, "Tags")!).Cast<string>().ToList(),
                    ((IEnumerable)AcceptanceBinding.Get(c, "AllActions")!).Cast<string>().ToList()));
            }
        }

        return cases;
    }

    private static List<LedgerCaseInfo> ActiveStageCases(string stage) =>
        AllCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains("active")).ToList();

    private static StageInfo Stage(string id)
    {
        var entry = Ledger().Find(id);
        entry.Should().NotBeNull("stages.yaml declares {0}", id);
        return new StageInfo(
            (bool)AcceptanceBinding.Get(entry!, "IsClosed")!,
            (string?)AcceptanceBinding.Get(entry!, "ClosedIn"),
            (int)AcceptanceBinding.Get(entry!, "Owes")!,
            ((IEnumerable)AcceptanceBinding.Get(entry!, "Cases")!).Cast<string>().ToList());
    }

    /// <summary>
    /// The steps and cleanup steps of one committed case, read as text: each step's own keys, dedented, without the keys
    /// the suite runner consumes (sentence, action, captureAs, asserts, timeoutSec), which are never handler parameters.
    /// </summary>
    private static List<SuiteStep> CaseSteps(string suite, string caseName)
    {
        var lines = File.ReadAllText(RepoPath($"tests/bdd/suites/{suite}")).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, l => l == $"  - name: {caseName}");
        start.Should().BeGreaterThanOrEqualTo(0, "{0} declares {1}", suite, caseName);
        var end = start + 1;
        while (end < lines.Length && !lines[end].StartsWith("  - ", StringComparison.Ordinal) && !(lines[end].Length > 0 && lines[end][0] != ' '))
        {
            end++;
        }

        var blocks = new List<List<string>>();
        List<string>? current = null;
        for (var i = start + 1; i < end; i++)
        {
            var line = lines[i];
            if (line.StartsWith("      - ", StringComparison.Ordinal))
            {
                current = [line[8..]];
                blocks.Add(current);
            }
            else if (current is not null && (line.StartsWith("        ", StringComparison.Ordinal) || line.Trim().Length == 0))
            {
                current.Add(line.Length >= 8 ? line[8..] : string.Empty);
            }
            else
            {
                current = null;
            }
        }

        var steps = new List<SuiteStep>();
        foreach (var block in blocks)
        {
            string? action = null;
            int? timeoutSec = null;
            var kept = new List<string>();
            var keep = false;
            foreach (var line in block)
            {
                var key = Regex.Match(line, @"^(?<k>[A-Za-z_][\w-]*):(?:\s+(?<v>.*))?$");
                if (key.Success)
                {
                    var name = key.Groups["k"].Value;
                    keep = !RunnerKeys.Contains(name);
                    if (name == "action")
                    {
                        action = key.Groups["v"].Value.Trim();
                    }
                    else if (name == "timeoutSec")
                    {
                        timeoutSec = int.Parse(key.Groups["v"].Value.Trim(), CultureInfo.InvariantCulture);
                    }
                }

                if (keep && line.Trim().Length > 0)
                {
                    kept.Add(line);
                }
            }

            action.Should().NotBeNull("every step of {0} names its action", caseName);
            steps.Add(new SuiteStep(suite, caseName, action!, string.Join('\n', kept), timeoutSec));
        }

        return steps;
    }

    /// <summary>The routes of an <c>httpstub.start</c> step: method, path, status, headers and a flat json object.</summary>
    private static List<StubRoute> ParseRoutes(string parameters)
    {
        var routes = new List<StubRoute>();
        StubRoute? route = null;
        Dictionary<string, string>? block = null;
        foreach (var line in parameters.Split('\n'))
        {
            if (line.StartsWith("  - ", StringComparison.Ordinal))
            {
                route = new StubRoute();
                routes.Add(route);
                block = null;
            }

            if (route is null)
            {
                continue;
            }

            var field = Regex.Match(line, @"^(?:  - |    )(?<k>\w+):\s*(?<v>.*)$");
            var nested = Regex.Match(line, @"^      (?<k>[\w-]+):\s*(?<v>.+)$");
            if (field.Success)
            {
                var value = field.Groups["v"].Value.Trim();
                switch (field.Groups["k"].Value)
                {
                    case "method": route.Method = value; block = null; break;
                    case "path": route.Path = value; block = null; break;
                    case "status": route.Status = int.Parse(value, CultureInfo.InvariantCulture); block = null; break;
                    case "body": route.Body = Unquote(value); block = null; break;
                    case "headers": block = route.Headers; break;
                    case "json": block = route.Json; break;
                    default: throw new InvalidOperationException($"route key '{field.Groups["k"].Value}' is not read by this scenario");
                }
            }
            else if (nested.Success && block is not null)
            {
                block[nested.Groups["k"].Value] = Unquote(nested.Groups["v"].Value.Trim());
            }
        }

        return routes;
    }

    // A YAML plain or single-quoted scalar.
    private static string Unquote(string value) =>
        value.Length >= 2 && value[0] == '\'' && value[^1] == '\'' ? value[1..^1].Replace("''", "'", StringComparison.Ordinal) : value;

    private static string CaseOf(string testName)
    {
        var bracket = testName.IndexOf(" [", StringComparison.Ordinal);
        return bracket < 0 ? testName : testName[..bracket];
    }

    private static bool BelongsTo(string testName, string caseName) =>
        testName == caseName || testName.StartsWith(caseName + " [", StringComparison.Ordinal);

    private static Dictionary<string, string> HashLedgerTree()
    {
        var root = RepoPath("tests/bdd");
        var bindings = RepoPath(BindingsDirectory) + Path.DirectorySeparatorChar;
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !path.StartsWith(bindings, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(path => Path.GetRelativePath(root, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string> JsonStrings(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => array.Select(n => n is JsonValue ? n.ToString() : n!.ToJsonString()).ToList(),
        _ => [node.ToJsonString()],
    };

    private static object? Value(object capture, string key) => AcceptanceBinding.Call(capture, "Value", key);

    private static List<string> Strings(object? list) =>
        list.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Select(item => item.Should().BeOfType<string>().Which).ToList();

    private static List<(string Name, string Outcome, string? Message)> Results(XDocument trx) =>
        ResultsWithClass(trx).Select(r => (r.Name, r.Outcome, r.Message)).ToList();

    private static List<(string Class, string Name, string Outcome, string? Message)> ResultsWithClass(XDocument trx)
    {
        XNamespace ns = TrxNamespace;
        var classes = trx.Descendants(ns + "UnitTest").ToDictionary(
            test => (string)test.Attribute("id")!,
            test => (string?)test.Element(ns + "TestMethod")?.Attribute("className") ?? string.Empty);
        return trx.Descendants(ns + "UnitTestResult")
            .Select(result => (
                classes.GetValueOrDefault((string)result.Attribute("testId")!, string.Empty),
                (string)result.Attribute("testName")!,
                (string)result.Attribute("outcome")!,
                (string?)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message")))
            .ToList();
    }

    private static XDocument FindTrx(string results, string dll)
    {
        XNamespace ns = TrxNamespace;
        var found = Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories)
            .Select(XDocument.Load)
            .Where(trx => trx.Descendants(ns + "UnitTest")
                .Any(test => ((string?)test.Attribute("storage") ?? string.Empty).EndsWith(dll, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        found.Should().ContainSingle("the gate writes one TRX for {0} in {1}", dll, results);
        return found[0];
    }

    // The JSON object printed last: from the last line that starts with "{".
    private static JsonNode? ParseLastJsonObject(string stdout)
    {
        var lines = stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (lines[i].StartsWith('{'))
            {
                try
                {
                    return JsonNode.Parse(string.Join('\n', lines[i..]));
                }
                catch (JsonException)
                {
                }
            }
        }

        return null;
    }

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static ProcessStartInfo NewStartInfo(string fileName) => new(fileName)
    {
        WorkingDirectory = RepoRoot,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        RedirectStandardInput = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    // --no-build: built in this configuration by this project's build-order references. No --filter, so each project
    // runs its own default gate filter.
    private static ProcessStartInfo TestStartInfo(string projectFile, string trxName, string results)
    {
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in new[]
                 {
                     "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
                     "--logger", $"trx;LogFileName={trxName}.trx", "--results-directory", results, "-nodeReuse:false",
                 })
        {
            info.ArgumentList.Add(arg);
        }

        // OpaNetRunE2E as an environment variable would become an MSBuild property of every child (D-28 (8) (c)).
        foreach (var name in info.Environment.Keys.Where(key =>
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase) || key.Equals("OpaNetRunE2E", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_CAPTURE_BASELINES", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        return info;
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info, TimeSpan limit)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";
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

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    private void BeginCase(string name)
    {
        this.acceptanceRun = AcceptanceBinding.StartRun(_ => null);
        AcceptanceBinding.Get(this.acceptanceRun, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        this.caseName = name;
        Value(this.Step("case.begin", string.Empty), "case").Should().Be($"fake/{name}");
    }

    private object HostEntry()
    {
        var context = ((IDictionary)AcceptanceBinding.Get(this.acceptanceRun!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;
        var items = (IDictionary)AcceptanceBinding.Get(context, "Items")!;
        var entry = items[AcceptanceBinding.Constant(HostDriverType, "ItemKey")!];
        entry.Should().NotBeNull("host.start registered the case's host");
        return entry!;
    }

    private List<IPEndPoint> ListenersOnStubPort() =>
        [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l => l.Port == this.stubUrl!.Port)];

    /// <summary>
    /// Runs a handler, which must be implemented, with a token cancelled after <paramref name="limit"/> (default
    /// <see cref="StepBudget"/>), fails the step when it has not returned by then, and checks its capture against the
    /// catalog (keys an open shape leaves out by design, such as pid on TestServer, are not shape problems).
    /// </summary>
    private object Step(string action, string yaml, TimeSpan? limit = null)
    {
        var budget = limit ?? StepBudget;
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        var cancel = new CancellationTokenSource(budget);
        var request = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, this.acceptanceRun!, this.caseName!, cancel.Token)!;
        var handler = Task.Run(() => AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", Handlers[action], request));
        var finished = Task.WhenAny(handler, Task.Delay(budget)).GetAwaiter().GetResult() == handler;
        _ = handler.ContinueWith(_ => cancel.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        finished.Should().BeTrue("{0} finished within {1}", action, budget);
        var capture = handler.GetAwaiter().GetResult()!;
        var problems = ((IEnumerable<string>)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", action, capture)!)
            .Where(p => !p.Contains("missing key", StringComparison.Ordinal));
        problems.Should().BeEmpty("the {0} capture matches the catalog", action);
        return capture;
    }

    private sealed record LedgerCaseInfo(string File, string Name, List<string> Tags, List<string> Actions)
    {
        public string Key => $"{this.File}#{this.Name}";
    }

    private sealed record StageInfo(bool IsClosed, string? ClosedIn, int Owes, List<string> Cases);

    private sealed record SuiteStep(string Suite, string Case, string Action, string Parameters, int? TimeoutSec);

    private sealed class StubRoute
    {
        public string Method { get; set; } = "GET";

        public string Path { get; set; } = "/";

        public int Status { get; set; } = 200;

        public string? Body { get; set; }

        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Json { get; } = new(StringComparer.Ordinal);
    }

    private sealed class LedgerView(object ledger)
    {
        public object? Find(string id) => AcceptanceBinding.Call(ledger, "Find", id);

        public string? ProviderOf(string action) =>
            AcceptanceBinding.Call(ledger, "ProviderOf", action) is { } entry ? (string?)AcceptanceBinding.Get(entry, "Id") : null;
    }

    private sealed record GateRun(
        TempDirFixture Root,
        ProcessRun MsTest,
        ProcessRun UnitTest,
        ProcessRun Verifier,
        JsonObject? Verification,
        XDocument MsTestTrx,
        XDocument UnitTestTrx);

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }
}
