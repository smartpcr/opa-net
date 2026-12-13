// -----------------------------------------------------------------------
// <copyright file="h5-case-switch-onSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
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
/// Step definitions for <c>h5-case-switch-on.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Packed Tool Fuzz and
/// Repository Actions H5", Stage 6.9 H5 Case Switch On). The gate scenarios share one run of the real gate per test run:
/// the built <c>OpaNet.Acceptance.MsTest</c> and <c>OpaNet.Acceptance.UnitTest</c>, each with its own default filter, as
/// child <c>dotnet test --no-build</c> processes, then <c>scripts/verify-acceptance-run.ps1</c>. The ci-only scenarios
/// share one run of the <c>acceptance-process</c> job's steps from the checked-out <c>build.yml</c> in a scratch clone of
/// this commit: pack into <c>./packages</c>, publish the designer host, the ci-only selection wrapper and the ci-only
/// harness unit tests. The ledger scenarios run the built <c>suiterun</c> and <c>GuardRules</c> over the checkout
/// read-only. Nothing is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H5CaseSwitchOnSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_h5_case_switch_on";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string UnitTestNamespace = "OpaNet.Acceptance.UnitTest.";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string ManifestFile = "acceptance-expected.json";
    private const string SelectionStep = "Run ci-only acceptance selection";
    private const string CiOnlyResults = "TestResults/ci-only";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    // CPT-001 runs the whole conformance corpus in the ci-only selection, so a child gets more than the gate's budget.
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(45);

    // Step keys the suite runner consumes itself; they are never handler parameters.
    private static readonly HashSet<string> RunnerKeys = new(StringComparer.Ordinal)
    {
        "given", "when", "then", "and", "but", "action", "captureAs", "asserts", "timeoutSec",
    };

    private static Lazy<Task<GateRun>> gate = NewGate();
    private static Lazy<Task<CiRun>> ci = NewCi();
    private static Lazy<Task<UnitRun>> unit = NewUnit();

    private readonly IReqnrollOutputHelper output;
    private readonly List<(string Args, ProcessRun Run)> suiteruns = [];
    private readonly List<TempDirFixture> disposables = [];

    private List<LedgerCaseInfo> selected = [];
    private GateRun? run;
    private CiRun? ciRun;
    private UnitRun? unitRun;
    private Dictionary<string, string>? treeBefore;
    private Dictionary<string, string>? fuzzBefore;
    private string? offGateManifest;
    private object? acceptanceRun;
    private string? caseName;
    private object? capture;

    public H5CaseSwitchOnSteps(IReqnrollOutputHelper output) => this.output = output;

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(H5CaseSwitchOnSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterScenario]
    public void EndScenario()
    {
        if (this.acceptanceRun is not null && this.caseName is not null && ((IDictionary)AcceptanceBinding.Get(this.acceptanceRun, "Cases")!).Count > 0)
        {
            AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.acceptanceRun, this.caseName));
        }

        this.disposables.ForEach(d => d.Dispose());
    }

    [AfterFeature]
    public static void DisposeRuns()
    {
        if (gate.IsValueCreated && gate.Value.IsCompletedSuccessfully)
        {
            gate.Value.Result.Root.Dispose();
        }

        if (ci.IsValueCreated && ci.Value.IsCompletedSuccessfully)
        {
            ci.Value.Result.Root.Dispose();
        }

        gate = NewGate();
        ci = NewCi();
        unit = NewUnit();
    }

    // ---------------- case selection ----------------

    [Given("the active {string} {string} cases that use {string} are exactly {string}")]
    public void GivenTheRunnerCasesAreExactly(string stage, string runner, string actions, string catalogIds)
    {
        this.Select(stage, runner, actions);
        this.selected.Select(c => c.CatalogId).Should().BeEquivalentTo(SplitList(catalogIds), "the active {0} {1} cases that use {2}", stage, runner, actions);
    }

    [Given("the active {string} {string} cases that use {string}, including {string}")]
    public void GivenTheRunnerCasesIncluding(string stage, string runner, string actions, string catalogIds)
    {
        this.Select(stage, runner, actions);
        foreach (var action in SplitList(actions))
        {
            this.selected.Should().Contain(c => c.Actions.Contains(action), "some active {0} {1} case uses {2}", stage, runner, action);
        }

        this.selected.Select(c => c.CatalogId).Should().Contain(SplitList(catalogIds));
    }

    [Given("the active {string} cases that use {string} are exactly {string}, each tagged {string}")]
    public void GivenTheCasesAreExactlyEachTagged(string stage, string actions, string catalogIds, string tag)
    {
        this.Select(stage, null, actions);
        this.selected.Select(c => c.CatalogId).Should().BeEquivalentTo(SplitList(catalogIds));
        this.selected.Should().OnlyContain(c => c.Tags.Contains(tag) && !c.Tags.Contains("gate"), "each is a {0} case", tag);
    }

    [Given("{string} provides {string}")]
    public void GivenStageProvides(string stage, string actions)
    {
        var provides = Strings(AcceptanceBinding.Get(Ledger().Find(stage)!, "Provides"));
        foreach (var action in SplitList(actions))
        {
            provides.Should().Contain(action);
            Ledger().ProviderOf(action).Should().Be(stage, "{0} is an H5-provided action", action);
        }
    }

    [Given("{string} is {string} and tagged {string} and not {string}")]
    public void GivenCaseIsTagged(string catalogId, string state, string tags, string absent)
    {
        var c = CasesOf(catalogId).Should().ContainSingle().Subject;
        c.Tags.Should().Contain(state).And.Contain(SplitList(tags)).And.NotContain(absent);
    }

    [Given("{string} is tagged {string} and not {string}")]
    public void GivenCaseIsTaggedAndNot(string catalogId, string tag, string absent)
    {
        var cases = CasesOf(catalogId);
        cases.Should().NotBeEmpty();
        cases.Should().OnlyContain(c => c.Tags.Contains(tag) && !c.Tags.Contains(absent), "{0} is {1} and not {2}", catalogId, tag, absent);
    }

    [Given("{string} are each tagged {string} and not {string}")]
    public void GivenCasesAreEachTagged(string catalogIds, string tag, string absent)
    {
        foreach (var id in SplitList(catalogIds))
        {
            this.GivenCaseIsTaggedAndNot(id, tag, absent);
        }
    }

    [Given("every case tagged {string} is {string}")]
    public void GivenEveryCaseTaggedIs(string stage, string state)
    {
        var cases = AllCases().Where(c => c.Tags.Contains(stage)).ToList();
        cases.Should().NotBeEmpty();
        cases.Where(c => !c.Tags.Contains(state)).Select(c => c.Key).Should().BeEmpty("every {0} case is {1}", stage, state);
        this.output.WriteLine($"{cases.Count} case(s) tagged {stage}, all {state}");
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

    [Then("the acceptance TRX holds at least one test for each of those cases and every one of them is {string}")]
    public void ThenEachSelectedCasePasses(string outcome)
    {
        this.selected.Should().NotBeEmpty();
        var results = Results(this.run!.MsTestTrx);
        foreach (var c in this.selected)
        {
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().NotBeEmpty("the gate runs the active case {0}", c.Name);
            tests.Where(t => t.Outcome != outcome).Select(t => $"{t.Name}: {t.Outcome}: {t.Message}").Should().BeEmpty();
            this.output.WriteLine($"{c.CatalogId} {c.Name}: {tests.Count} test(s) {outcome}");
        }
    }

    [Then("every {string} test in the UnitTest TRX is {string}, including {string}")]
    public void ThenEveryClassTestPassesIncluding(string classes, string outcome, string method) =>
        this.ClassResults(this.run!.UnitTestTrx, classes, outcome).Select(r => r.Name).Should().Contain(method);

    [Then("every {string} test in the UnitTest TRX is {string}")]
    public void ThenEveryClassTestPasses(string classes, string outcome) => this.ClassResults(this.run!.UnitTestTrx, classes, outcome);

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
        ((string?)this.run.Verification["selection"]).Should().Be("gate");
        JsonStrings(this.run.Verification["violations"]).Should().BeEmpty();
    }

    [Then("the verifier's {string}, {string} and {string} lists are all empty")]
    public void ThenTheVerifierListsAreEmpty(string a, string b, string c)
    {
        foreach (var name in new[] { a, b, c })
        {
            VerifierList(this.run!.Verification!, name).Should().BeEmpty(name);
        }
    }

    [Then("no {string} row is in the gate's acceptance TRX or its manifest")]
    public void ThenNoRowIsOnTheGate(string catalogIds)
    {
        var manifest = ReadJson(Path.Combine(this.run!.Results, ManifestFile));
        ((string?)manifest["selection"]).Should().Be("gate");
        var rows = manifest["expectedCaseRows"]!.AsArray();
        rows.Should().NotBeEmpty("the gate manifest lists the active gate rows");
        var results = Results(this.run.MsTestTrx);
        foreach (var id in SplitList(catalogIds))
        {
            rows.Where(r => (string?)r!["catalogId"] == id).Should().BeEmpty("the gate manifest has no {0} row", id);
            var names = CasesOf(id).Select(c => c.Name).ToList();
            names.Should().NotBeEmpty();
            results.Where(r => names.Any(n => BelongsTo(r.Name, n))).Select(r => r.Name).Should().BeEmpty("the gate TRX has no {0} test", id);
        }

        this.output.WriteLine($"gate: {rows.Count} manifest row(s), {results.Count} TRX test(s), none of {catalogIds}");
    }

    // ---------------- SDK-016 apiBaseline in-process ----------------

    [Given("the checkout's {string} tree")]
    public void GivenTheTree(string relative)
    {
        this.fuzzBefore = HashTree(relative);
        this.fuzzBefore.Should().NotBeEmpty("{0} holds the committed seeds and regressions", relative);
    }

    [When("the {string} step with {string} of {string} runs through the real handler in a case of this process")]
    public void WhenTheSuiteStepRuns(string action, string line, string catalogId)
    {
        var c = CasesOf(catalogId).Should().ContainSingle(x => x.Tags.Contains("active")).Subject;
        var parameters = CaseStepParameters(c.File, c.Name).Where(p => Regex.IsMatch(p, $"^action:\\s*{Regex.Escape(action)}\\s*$", RegexOptions.Multiline))
            .Select(p => string.Join('\n', p.Split('\n').Where(l => !l.StartsWith("action:", StringComparison.Ordinal))))
            .Where(p => p.Split('\n').Contains(line))
            .Should().ContainSingle("{0} has one {1} step with {2}", c.Key, action, line).Subject;
        this.output.WriteLine($"{c.Key} {action}:\n{parameters}");

        this.acceptanceRun = AcceptanceBinding.StartRun(variable => variable == AcceptanceBinding.FsRootVariable ? Environment.GetEnvironmentVariable(variable) : null);
        this.caseName = $"h5-switch-on-{c.Name}";
        AcceptanceBinding.Handler("case.begin", AcceptanceBinding.FakeRequest("case.begin", string.Empty, this.acceptanceRun, this.caseName));
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        var request = AcceptanceBinding.FakeRequest(action, parameters, this.acceptanceRun, this.caseName);
        this.capture = AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", "RepositoryCheck", request)!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, this.capture);
    }

    [Then("its capture has ok true and findingCount 0")]
    public void ThenTheCaptureIsClean()
    {
        var findings = AcceptanceBinding.Call(this.capture!, "Value", "findings");
        AcceptanceBinding.Call(this.capture!, "Value", "ok").Should().Be(true, "findings: {0}", JsonSerializer.Serialize(findings));
        Convert.ToInt64(AcceptanceBinding.Call(this.capture!, "Value", "findingCount"), System.Globalization.CultureInfo.InvariantCulture).Should().Be(0);
        this.output.WriteLine("apiBaseline: ok true, findingCount 0");
    }

    [Then("the checkout's {string} tree is unchanged")]
    public void ThenTheTreeIsUnchanged(string relative) =>
        HashTree(relative).Should().Equal(this.fuzzBefore!, "the gate's fuzz and repository cases read {0} only", relative);

    // ---------------- the acceptance-process job ----------------

    [When("the {string} job's ci-only selection runs in a scratch clone of this commit on this leg")]
    public async Task WhenTheCiOnlySelectionRuns(string job)
    {
        job.Should().Be(WorkflowGuard.AcceptanceProcessJob);
        this.ciRun = await ci.Value;
        this.output.WriteLine($"clone {this.ciRun.Repo} at {this.ciRun.Head}\n{this.ciRun.Wrapper.Command} -> exit {this.ciRun.Wrapper.ExitCode}\n{Tail(this.ciRun.Wrapper.StdOut, 16)}");
    }

    [Then("the wrapper exits 0 and reports {string}")]
    public void ThenTheWrapperVerifies(string verified)
    {
        this.ciRun!.Wrapper.ExitCode.Should().Be(0, this.ciRun.Wrapper.Describe());
        this.ciRun.Wrapper.StdOut.Should().Contain($"run-acceptance-selection [ci-only]: {verified}");
        var verification = this.ciRun.Verification;
        verification.Should().NotBeNull("the wrapper prints the verifier's JSON");
        ((string?)verification!["selection"]).Should().Be("ci-only");
        ((bool?)verification["passed"]).Should().BeTrue();
        ((string?)verification["headSha"]).Should().Be(this.ciRun.Head);
    }

    [Then("every expanded test of {string} in the ci-only TRX is {string}")]
    public void ThenEveryCiOnlyTestPasses(string catalogIds, string outcome)
    {
        var results = Results(this.CiTrx());
        foreach (var c in SplitList(catalogIds).SelectMany(CasesOf).Where(c => c.Tags.Contains("active")))
        {
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().NotBeEmpty("the ci-only selection runs {0}", c.Name);
            tests.Where(t => t.Outcome != outcome).Select(t => $"{t.Name}: {t.Outcome}: {t.Message}").Should().BeEmpty();
            this.output.WriteLine($"{c.CatalogId} {c.Name}: {tests.Count} ci-only test(s) {outcome}");
        }
    }

    [Then("no test of {string} is in the gate's acceptance TRX")]
    public void ThenNoGateTest(string catalogId)
    {
        var names = CasesOf(catalogId).Select(c => c.Name).ToList();
        Results(this.run!.MsTestTrx).Where(r => names.Any(n => BelongsTo(r.Name, n))).Select(r => r.Name)
            .Should().BeEmpty("{0} is ci-only, so the gate never runs it", catalogId);
    }

    [Then("the clone's {string} holds the job's packed set and its {string} holds {string}")]
    public void ThenTheJobPrerequisitesExist(string packages, string host, string dll)
    {
        var packed = Directory.GetFiles(this.ClonePath(packages), "*.nupkg").Select(Path.GetFileName).ToList();
        packed.Should().HaveCount(WorkflowGuard.PackageIds.Count);
        foreach (var id in WorkflowGuard.PackageIds)
        {
            packed.Should().Contain(p => p!.StartsWith(id + ".", StringComparison.Ordinal) && char.IsDigit(p[id.Length + 1]), "{0} is packed", id);
        }

        File.Exists(Path.Combine(this.ClonePath(host), dll)).Should().BeTrue();
        Path.GetFullPath(this.ciRun!.Environment["BDD_SUITE_OPTION_PACKAGES_DIR"]).Should().Be(this.ClonePath(packages));
        Path.GetFullPath(this.ciRun.Environment["OPANET_DESIGNER_HOST_DIR"]).Should().Be(this.ClonePath(host));
    }

    [Then("the ci-only manifest's case rows are exactly those of {string}")]
    public void ThenTheManifestRowsAre(string catalogIds)
    {
        var manifest = this.CiManifest();
        ((string?)manifest["selection"]).Should().Be("ci-only");
        var rows = manifest["expectedCaseRows"]!.AsArray();
        rows.Select(r => (string?)r!["catalogId"]).Distinct().Should().BeEquivalentTo(SplitList(catalogIds));
        ((int)manifest["ledgerCases"]!).Should().Be(SplitList(catalogIds).Count);
        manifest["expectedTrxTests"]!.AsArray().Should().HaveCount(rows.Count);
        this.output.WriteLine($"ci-only manifest: {rows.Count} row(s) of {catalogIds}");
    }

    [Then("the ci-only verifier reports {string} {int} and empty {string}, {string} and {string} lists")]
    public void ThenTheCiOnlyVerifierCounts(string counter, int value, string a, string b, string c)
    {
        var verification = this.ciRun!.Verification!;
        ((int)verification[counter]!).Should().Be(value, counter);
        foreach (var name in new[] { a, b, c })
        {
            VerifierList(verification, name).Should().BeEmpty(name);
        }
    }

    [Then("no {string} row is in the ci-only manifest or the ci-only TRX")]
    public void ThenNoCiOnlyRow(string catalogId)
    {
        var names = CasesOf(catalogId).Select(c => c.Name).ToList();
        names.Should().NotBeEmpty("{0} is in the suites", catalogId);
        var manifest = this.CiManifest();
        manifest["expectedCaseRows"]!.AsArray().Where(r => (string?)r!["catalogId"] == catalogId).Should().BeEmpty();
        manifest["expectedTrxTests"]!.ToJsonString().Should().NotContain(catalogId);
        Results(this.CiTrx()).Where(r => names.Any(n => BelongsTo(r.Name, n))).Select(r => r.Name).Should().BeEmpty();
    }

    [When("the job's {string} step runs in the clone with the job's env")]
    public async Task WhenTheUnitStepRuns(string name)
    {
        name.Should().Be(UnitStep(JobSteps()).Name);
        this.unitRun = await unit.Value;
        this.output.WriteLine($"{this.unitRun.Run.Command} -> exit {this.unitRun.Run.ExitCode}\n{Tail(this.unitRun.Run.StdOut, 8)}");
    }

    [Then("that step exits 0 and its TRX holds {string}, every test {string}")]
    public void ThenTheUnitStepPasses(string classes, string outcome)
    {
        this.unitRun!.Run.ExitCode.Should().Be(0, this.unitRun.Run.Describe());
        this.unitRun.Trx.Should().NotBeNull("the step writes a TRX into TestResults/ci-only-unit");
        this.ClassResults(this.unitRun.Trx!, classes, outcome);
    }

    [Then("that TRX's counters report notExecuted 0")]
    public void ThenNothingIsNotExecuted()
    {
        XNamespace ns = TrxNamespace;
        var counters = this.unitRun!.Trx!.Descendants(ns + "Counters").Should().ContainSingle().Subject;
        this.output.WriteLine(counters.ToString());
        ((int)counters.Attribute("notExecuted")!).Should().Be(0);
        ((int)counters.Attribute("failed")!).Should().Be(0);
        ((int)counters.Attribute("passed")!).Should().Be((int)counters.Attribute("total")!);
    }

    [Then("none of {string} is in the gate's UnitTest TRX")]
    public void ThenNoneIsOnTheGate(string classes)
    {
        var all = ResultsWithClass(this.run!.UnitTestTrx);
        all.Should().NotBeEmpty();
        foreach (var name in SplitList(classes))
        {
            all.Where(r => r.Class == UnitTestNamespace + name).Should().BeEmpty("TestCategory!=ci-only filters {0} off the gate", name);
        }
    }

    // ---------------- ledger ----------------

    [Given("the checkout's HEAD commit")]
    public async Task GivenTheHeadCommit()
    {
        var head = await RunAsync(StartInfo("git", RepoRoot, ["rev-parse", "HEAD"]), ProcessTimeout);
        head.ExitCode.Should().Be(0, head.Describe());
        head.StdOut.Trim().Should().MatchRegex("^[0-9a-f]{40}$");
        this.output.WriteLine($"HEAD {head.StdOut.Trim()}");
    }

    [Given("the checked-out {string} has {string} closed in {string} and owes {int}")]
    public void GivenStageClosedOwes(string stages, string stage, string closedIn, int owes)
    {
        File.Exists(RepoPath(stages)).Should().BeTrue();
        this.ThenStageOwes(stage, owes);
        var entry = Stage(stage);
        entry.IsClosed.Should().BeTrue("{0} is closed", stage);
        entry.ClosedIn.Should().Be(closedIn, "closedIn names the PR that closed {0} (D-14)", stage);
        this.output.WriteLine($"{stage}: closed in {entry.ClosedIn}, owes {entry.Owes}");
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
            this.output.WriteLine($"{action}: {users.Count} active {stage} case(s) ({string.Join(", ", users.Select(u => u.CatalogId))}), provided by {provider}");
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

    [Given("the checked-out {string} and suites")]
    public void GivenTheCheckout(string stages)
    {
        File.Exists(RepoPath(stages)).Should().BeTrue();
        this.treeBefore = HashTree("tests/bdd", RepoPath(BindingsDirectory));
        this.treeBefore.Should().NotBeEmpty();
    }

    [When("the built {string} runs over the checkout")]
    public Task WhenSuiterunRuns(string command) => this.RunSuiterunAsync(command.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [When("the built {string} projects the built {string}")]
    public Task WhenSuiterunProjects(string command, string assembly)
    {
        var dll = RepoPath($"{BindingsDirectory}/{MsTestProject}/bin/{BuildConfiguration}/{TargetFramework}/{assembly}");
        File.Exists(dll).Should().BeTrue("{0} is built in {1} by this project's build-order reference", assembly, BuildConfiguration);
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        this.offGateManifest = fixture.Combine("off-gate.json");
        return this.RunSuiterunAsync([.. command.Split(' ', StringSplitOptions.RemoveEmptyEntries), "--assembly", dll, "--out", this.offGateManifest]);
    }

    [Then("it exits {int} and prints {string}")]
    public void ThenItExitsAndPrints(int code, string text)
    {
        var last = this.suiteruns.Should().NotBeEmpty().And.Subject.Last().Run;
        last.ExitCode.Should().Be(code, last.Describe());
        last.StdOut.Should().Contain(text);
    }

    [Then("it exits 0 and every set of the off-gate manifest is empty")]
    public void ThenTheOffGateManifestIsEmpty()
    {
        var last = this.suiteruns.Should().NotBeEmpty().And.Subject.Last().Run;
        last.ExitCode.Should().Be(0, last.Describe());
        var manifest = ReadJson(this.offGateManifest!);
        this.output.WriteLine(manifest.ToJsonString());
        ((string?)manifest["selection"]).Should().Be("off-gate");
        ((int)manifest["ledgerCases"]!).Should().Be(0, "no active case is off-gate after FUZ-019's move");
        manifest["expectedCaseRows"]!.AsArray().Should().BeEmpty();
        manifest["expectedTrxTests"]!.AsArray().Should().BeEmpty();
        AllCases().Where(c => c.Tags.Contains("active") && c.Tags.Contains("off-gate")).Select(c => c.Key).Should().BeEmpty();
    }

    [Then("{string} in {string} carries {string} and not {string}")]
    public void ThenTheCaseCarries(string name, string suite, string tags, string absent)
    {
        var c = AllCases().Should().ContainSingle(x => x.File == suite && x.Name == name).Subject;
        c.Tags.Should().Contain(SplitList(tags)).And.NotContain(SplitList(absent));
        this.output.WriteLine($"{c.Key}: [{string.Join(", ", c.Tags)}]");
    }

    [Then("{string} owes {int}")]
    public void ThenStageOwes(string stage, int owes)
    {
        var entry = Stage(stage);
        entry.Owes.Should().Be(owes);
        AllCases().Count(c => c.Tags.Contains(stage)).Should().Be(owes, "{0} owes the number of cases tagged with it", stage);
    }

    [Then("{string} owes {int}, needs {string} and lists {string}")]
    public void ThenStageOwesNeedsLists(string stage, int owes, string needs, string catalogId)
    {
        this.ThenStageOwes(stage, owes);
        var entry = Stage(stage);
        entry.Needs.Should().Contain(needs);
        entry.Cases.Should().Contain(catalogId);
        entry.IsClosed.Should().BeFalse("{0} is a product stage still to come", stage);
    }

    [Then("the HC-23 move table of {string} has {int} rows and one starts {string}")]
    public void ThenTheMoveTableHasRows(string document, int rows, string row)
    {
        var lines = File.ReadAllText(RepoPath(document)).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        // The move table follows the paragraph that counts the moves against HC-23's cap; a later table with the same
        // header records the H0 re-derivation, which is not an HC-23 move.
        var lead = Array.FindIndex(lines, l => l.Contains("within HC-23's 20", StringComparison.Ordinal));
        lead.Should().BePositive("{0} counts the HC-23 moves against the cap", document);
        var header = Array.FindIndex(lines, lead, l => l.Trim() == "| Case | Was | Now | Cause |");
        header.Should().BeGreaterThan(lead, "{0} holds the HC-23 move table", document);
        var table = lines.Skip(header + 2).TakeWhile(l => l.StartsWith('|')).ToList();
        this.output.WriteLine($"HC-23 move table: {table.Count} row(s)");
        table.Should().HaveCount(rows);
        table.Should().ContainSingle(l => l.StartsWith(row, StringComparison.Ordinal));
    }

    [Then("no suiterun run changed a file under {string}")]
    public void ThenNothingChanged(string _)
    {
        this.suiteruns.Should().NotBeEmpty();
        HashTree("tests/bdd", RepoPath(BindingsDirectory)).Should().Equal(this.treeBefore!, "a ledger check and an expected projection write nothing");
    }

    // ---------------- helpers ----------------

    private static Lazy<Task<GateRun>> NewGate() => new(RunGateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<Task<CiRun>> NewCi() => new(RunCiAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<Task<UnitRun>> NewUnit() => new(RunUnitStepAsync, LazyThreadSafetyMode.ExecutionAndPublication);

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
            unitInfo.Environment[AcceptanceBinding.FsRootVariable] = fsRoot;
            var unitTest = await RunAsync(unitInfo, ProcessTimeout);

            var verifier = await RunAsync(StartInfo("pwsh", RepoRoot, ["-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/verify-acceptance-run.ps1"), "-ResultsDirectory", results]), ProcessTimeout);
            return new GateRun(root, results, msTest, unitTest, verifier, ParseLastJsonObject(verifier.StdOut)?.AsObject(),
                FindTrx(results, $"{MsTestProject}.dll"), FindTrx(results, $"{UnitTestProject}.dll"));
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    // The acceptance-process job in a scratch clone of HEAD: its pack step's projects packed --no-build from this build
    // into the clone's ./packages, the designer host published into its artifacts/designer-host, then its ci-only
    // selection step under GitHub's pwsh prologue with the job's and the step's env.
    private static async Task<CiRun> RunCiAsync()
    {
        var root = new TempDirFixture();
        try
        {
            var steps = JobSteps();
            var head = await RunAsync(StartInfo("git", RepoRoot, ["rev-parse", "HEAD"]), ProcessTimeout);
            head.ExitCode.Should().Be(0, head.Describe());
            var sha = head.StdOut.Trim();
            var clone = root.Combine("repo");
            foreach (var (directory, args) in new[]
                     {
                         (RepoRoot, new[] { "clone", "--quiet", "--shared", "--no-checkout", RepoRoot, clone }),
                         (clone, new[] { "checkout", "--quiet", "--detach", sha }),
                     })
            {
                var git = await RunAsync(StartInfo("git", directory, args), ProcessTimeout);
                git.ExitCode.Should().Be(0, git.Describe());
            }

            var yaml = WorkflowGuard.Normalize(File.ReadAllText(RepoPath(".github/workflows/build.yml")));
            var environment = EnvMap(WorkflowGuard.JobBlock(yaml, WorkflowGuard.AcceptanceProcessJob)!.TakeWhile(l => l.Trim() != "steps:").ToList(), clone);
            var selection = steps.Should().ContainSingle(s => s.Name == SelectionStep).Subject;
            foreach (var (key, value) in EnvMap(selection.Lines, clone))
            {
                environment[key] = value;
            }

            environment[WorkflowGuard.AcceptanceProcessVariable].Should().Be("1");
            await PackAsync(steps.Single(s => s.Code.Contains("dotnet pack", StringComparison.Ordinal)), Path.GetFullPath(environment["BDD_SUITE_OPTION_PACKAGES_DIR"]));

            var host = Path.GetFullPath(environment["OPANET_DESIGNER_HOST_DIR"]);
            var publish = await RunAsync(DotnetStartInfo(RepoRoot, ["publish", "src/OpaNet.Designer.Host", "-c", BuildConfiguration, "-o", host]), ProcessTimeout);
            publish.ExitCode.Should().Be(0, publish.Describe());

            var command = RunLine(selection);
            command.Should().Be($"pwsh {WorkflowGuard.CiOnlySelectionCommand} {WorkflowGuard.CiOnlySelectionConfiguration}");
            var wrapper = await RunCloneStepAsync(root, clone, sha, environment, command.Replace(WorkflowGuard.CiOnlySelectionConfiguration, "-Configuration " + BuildConfiguration, StringComparison.Ordinal));
            return new CiRun(root, clone, sha, environment, wrapper, ParseLastJsonObject(wrapper.StdOut)?.AsObject());
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    // The job's ci-only harness unit-test step, in the same clone and env, after the selection step.
    private static async Task<UnitRun> RunUnitStepAsync()
    {
        var job = await ci.Value;
        var command = RunLine(UnitStep(JobSteps()));
        command.Should().Contain($"--filter \"{WorkflowGuard.CiOnlyUnitFilter}\"").And.Contain(WorkflowGuard.CiOnlyUnitResults).And.Contain("-c Release");
        var run = await RunCloneStepAsync(job.Root, job.Repo, job.Head, job.Environment, command.Replace("-c Release", "-c " + BuildConfiguration, StringComparison.Ordinal));
        var results = Path.Combine(job.Repo, "TestResults", "ci-only-unit");
        var trx = Directory.Exists(results) ? Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories) : [];
        return new UnitRun(run, trx.Length == 1 ? XDocument.Load(trx[0]) : null);
    }

    private static async Task<ProcessRun> RunCloneStepAsync(TempDirFixture root, string clone, string head, IReadOnlyDictionary<string, string> environment, string command)
    {
        var script = Path.Combine(root.Path, $"step-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(script, "$ErrorActionPreference = 'stop'\n" + command + "\nif ((Test-Path -LiteralPath variable:\\LASTEXITCODE)) { exit $LASTEXITCODE }\n");
        var info = StartInfo("pwsh", clone, ["-NoProfile", "-NonInteractive", "-Command", $". '{script}'"]);
        StripBuildEnvironment(info);
        foreach (var name in new[]
                 {
                     AcceptanceBinding.FsRootVariable, JournalVariable, "OPANET_ACCEPTANCE_HOST_PATH", "BDD_SUITE_OPTION_PACKAGES_DIR",
                     "OPANET_DESIGNER_HOST_DIR", "BDD_SUITE_RECORD_PATH", "GITHUB_EVENT_NAME", "GITHUB_EVENT_PATH",
                 })
        {
            info.Environment.Remove(name);
        }

        foreach (var (key, value) in environment)
        {
            info.Environment[key] = value;
        }

        // No event, so suiterun expected and the verifier both stamp the clone's HEAD (D-12's GITHUB_SHA step).
        info.Environment["GITHUB_SHA"] = head;
        info.Environment["GITHUB_WORKSPACE"] = clone;
        info.Environment["UseSharedCompilation"] = "false";
        return await RunAsync(info, ProcessTimeout);
    }

    // The job's pack step over its own project list: this configuration's --no-build output into `target`.
    private static async Task PackAsync(WorkflowStep pack, string target)
    {
        var command = Regex.Replace(pack.Code, @"\\[ \t]*\n", " ");
        var args = Regex.Match(command, @"dotnet pack ""\$project""(?<args>[^\n]*)").Groups["args"].Value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        args.Should().Contain("--no-build", "the job packs the Build step's output");
        foreach (var (option, value) in new[] { ("--configuration", BuildConfiguration), ("--output", target) })
        {
            var index = args.IndexOf(option);
            index.Should().BeGreaterThanOrEqualTo(0, "the pack step passes {0}", option);
            args[index + 1] = value;
        }

        var ids = WorkflowGuard.PackedIds(pack.Code);
        ids.Should().HaveCount(WorkflowGuard.PackageIds.Count);
        foreach (var id in ids)
        {
            var run = await RunAsync(DotnetStartInfo(RepoRoot, ["pack", $"src/{id}/{id}.csproj", .. args]), ProcessTimeout);
            run.ExitCode.Should().Be(0, run.Describe());
        }
    }

    private static List<WorkflowStep> JobSteps()
    {
        var yaml = WorkflowGuard.Normalize(File.ReadAllText(RepoPath(".github/workflows/build.yml")));
        var block = WorkflowGuard.JobBlock(yaml, WorkflowGuard.AcceptanceProcessJob);
        block.Should().NotBeNull("build.yml has the '{0}' job", WorkflowGuard.AcceptanceProcessJob);
        return WorkflowGuard.SplitSteps(string.Join('\n', block!)).ToList();
    }

    private static WorkflowStep UnitStep(List<WorkflowStep> steps) =>
        steps.Should().ContainSingle(s => s.Code.Contains(WorkflowGuard.CiOnlyUnitFilter, StringComparison.Ordinal)
            && s.Code.Contains(WorkflowGuard.AcceptanceUnitTestProject, StringComparison.Ordinal)).Subject;

    // A one-line `run:` value as GitHub hands it to the shell.
    private static string RunLine(WorkflowStep step)
    {
        var line = step.Lines.Select(l => l.Trim()).Should().ContainSingle(l => l.StartsWith("run:", StringComparison.Ordinal)).Subject;
        var value = line["run:".Length..].Trim();
        new[] { "|", ">", ">-" }.Should().NotContain(value, "the step's command must be a one-line run: value");
        return value;
    }

    // The `env:` map of a job header or a step: the `KEY: value` lines under `env:`, unquoted, ${{ github.workspace }} resolved.
    private static Dictionary<string, string> EnvMap(IReadOnlyList<string> lines, string workspace)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var index = lines.ToList().FindIndex(l => l.Trim() == "env:");
        index.Should().BeGreaterThanOrEqualTo(0, "the block has an env: map");
        var indent = lines[index].Length - lines[index].TrimStart().Length;
        foreach (var line in lines.Skip(index + 1).TakeWhile(l => l.Trim().Length == 0 || l.Length - l.TrimStart().Length > indent))
        {
            var entry = line.Trim();
            if (entry.Length == 0 || entry.StartsWith('#'))
            {
                continue;
            }

            var colon = entry.IndexOf(':', StringComparison.Ordinal);
            map[entry[..colon]] = entry[(colon + 1)..].Trim().Trim('\'', '"').Replace("${{ github.workspace }}", workspace, StringComparison.Ordinal);
        }

        return map;
    }

    private void Select(string stage, string? runner, string actions)
    {
        var wanted = SplitList(actions);
        this.selected = ActiveStageCases(stage).Where(c => (runner is null || c.Tags.Contains(runner)) && c.Actions.Any(wanted.Contains)).ToList();
        this.output.WriteLine($"{this.selected.Count} active {stage} {runner} case(s) use {actions}: {string.Join(", ", this.selected.Select(c => $"{c.CatalogId} {c.Name}"))}");
        this.selected.Should().NotBeEmpty("{0} owes cases that use {1}", stage, actions);
    }

    private List<(string Class, string Name, string Outcome, string? Message)> ClassResults(XDocument trx, string classes, string outcome)
    {
        var all = ResultsWithClass(trx);
        var found = new List<(string Class, string Name, string Outcome, string? Message)>();
        foreach (var name in SplitList(classes))
        {
            var tests = all.Where(r => r.Class == UnitTestNamespace + name).ToList();
            tests.Should().NotBeEmpty("the TRX holds {0}", name);
            tests.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty("every {0} test is {1}", name, outcome);
            this.output.WriteLine($"{name}: {tests.Count} test(s) {outcome}");
            found.AddRange(tests);
        }

        return found;
    }

    private XDocument CiTrx() => FindTrx(this.ClonePath(CiOnlyResults), $"{MsTestProject}.dll");

    private JsonObject CiManifest() => ReadJson(Path.Combine(this.ClonePath(CiOnlyResults), ManifestFile));

    private string ClonePath(string relative) => Path.Combine([this.ciRun!.Repo, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private async Task RunSuiterunAsync(string[] args)
    {
        args[0].Should().Be("suiterun");
        this.treeBefore ??= HashTree("tests/bdd", RepoPath(BindingsDirectory));
        var dll = RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        var result = await RunAsync(StartInfo(DotnetCommand(), RepoRoot, [dll, .. args.Skip(1)]), ProcessTimeout);
        this.output.WriteLine(result.Describe());
        this.suiteruns.Add((string.Join(' ', args.Skip(1)), result));
    }

    /// <summary>The handler parameters of each step of a committed case: its own keys, dedented, without runner keys.</summary>
    private static List<string> CaseStepParameters(string suite, string caseName)
    {
        var lines = File.ReadAllText(RepoPath($"tests/bdd/suites/{suite}")).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, l => l == $"  - name: {caseName}");
        start.Should().BeGreaterThanOrEqualTo(0, "{0} declares {1}", suite, caseName);
        var blocks = new List<List<string>>();
        List<string>? current = null;
        for (var i = start + 1; i < lines.Length && !lines[i].StartsWith("  - ", StringComparison.Ordinal) && !(lines[i].Length > 0 && lines[i][0] != ' '); i++)
        {
            if (lines[i].StartsWith("      - ", StringComparison.Ordinal))
            {
                current = [lines[i][8..]];
                blocks.Add(current);
            }
            else if (current is not null && lines[i].StartsWith("        ", StringComparison.Ordinal))
            {
                current.Add(lines[i][8..]);
            }
            else
            {
                current = null;
            }
        }

        var steps = new List<string>();
        foreach (var block in blocks)
        {
            var kept = new List<string>();
            var keep = false;
            foreach (var line in block)
            {
                if (line.Length > 0 && line[0] != ' ' && line.Contains(':', StringComparison.Ordinal))
                {
                    var key = line[..line.IndexOf(':', StringComparison.Ordinal)];
                    keep = key == "action" || !RunnerKeys.Contains(key);
                }

                if (keep)
                {
                    kept.Add(line);
                }
            }

            steps.Add(string.Join('\n', kept));
        }

        return steps;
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
                var tags = AcceptanceBinding.Get(c, "Tags")!;
                cases.Add(new LedgerCaseInfo(
                    Path.GetFileName(path),
                    (string)AcceptanceBinding.Get(c, "Name")!,
                    (string?)AcceptanceBinding.Get(tags, "CatalogId"),
                    Strings(AcceptanceBinding.Get(tags, "Tags")),
                    Strings(AcceptanceBinding.Get(c, "AllActions"))));
            }
        }

        return cases;
    }

    private static List<LedgerCaseInfo> CasesOf(string catalogId) => AllCases().Where(c => c.CatalogId == catalogId).ToList();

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
            Strings(AcceptanceBinding.Get(entry!, "Needs")),
            Strings(AcceptanceBinding.Get(entry!, "Cases")));
    }

    private static bool BelongsTo(string testName, string caseName) =>
        testName == caseName || testName.StartsWith(caseName + " [", StringComparison.Ordinal);

    private static Dictionary<string, string> HashTree(string relative, string? excluded = null)
    {
        var root = RepoPath(relative);
        var skip = excluded is null ? null : excluded + Path.DirectorySeparatorChar;
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => skip is null || !path.StartsWith(skip, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(path => Path.GetRelativePath(root, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string> Strings(object? list) => ((IEnumerable)list!).Cast<object?>().Select(item => (string)item!).ToList();

    private static List<string> JsonStrings(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => array.Select(n => n is JsonValue ? n.ToString() : n!.ToJsonString()).ToList(),
        _ => [node.ToJsonString()],
    };

    // A verifier list: top-level (failed, violations) or under caseRows (missing, unexpected, duplicates).
    private static List<string> VerifierList(JsonObject verification, string name) =>
        JsonStrings(verification[name] is JsonArray top ? top : verification["caseRows"]![name]);

    private static JsonObject ReadJson(string path)
    {
        File.Exists(path).Should().BeTrue("{0} is written", path);
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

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
        Directory.Exists(results).Should().BeTrue("{0} holds the run's results", results);
        var found = Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories)
            .Select(XDocument.Load)
            .Where(trx => trx.Descendants(ns + "UnitTest")
                .Any(test => ((string?)test.Attribute("storage") ?? string.Empty).EndsWith(dll, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        found.Should().ContainSingle("the run writes one TRX for {0} in {1}", dll, results);
        return found[0];
    }

    // The JSON object printed last: the shortest run of lines from the last line starting with "{" that parses.
    private static JsonNode? ParseLastJsonObject(string stdout)
    {
        var lines = stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (!lines[i].StartsWith('{'))
            {
                continue;
            }

            for (var end = i; end < lines.Length; end++)
            {
                if (!lines[end].TrimEnd().EndsWith('}'))
                {
                    continue;
                }

                try
                {
                    return JsonNode.Parse(string.Join('\n', lines[i..(end + 1)]));
                }
                catch (JsonException)
                {
                }
            }
        }

        return null;
    }

    private static string Tail(string text, int count) =>
        string.Join('\n', text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd().Split('\n').TakeLast(count));

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static ProcessStartInfo StartInfo(string fileName, string directory, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = directory,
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

        return info;
    }

    private static ProcessStartInfo DotnetStartInfo(string directory, IEnumerable<string> args)
    {
        var info = StartInfo(DotnetCommand(), directory, args);
        StripBuildEnvironment(info);
        return info;
    }

    // OpaNetRunE2E as an environment variable would become an MSBuild property of every child (D-28 (8) (c)).
    private static void StripBuildEnvironment(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.Where(key =>
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals(WorkflowGuard.AcceptanceProcessVariable, StringComparison.OrdinalIgnoreCase) || key.Equals(WorkflowGuard.E2EProperty, StringComparison.OrdinalIgnoreCase) ||
                     key.Equals(WorkflowGuard.CaptureBaselinesVariable, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        var dotnet = DotnetCommand();
        if (Path.IsPathRooted(dotnet))
        {
            info.Environment["PATH"] = Path.GetDirectoryName(dotnet) + Path.PathSeparator + info.Environment["PATH"];
        }
    }

    // --no-build: built in this configuration by this project's build-order references. No --filter, so each project
    // runs its own default gate filter.
    private static ProcessStartInfo TestStartInfo(string projectFile, string trxName, string results)
    {
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);
        return DotnetStartInfo(RepoRoot,
        [
            "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
            "--logger", $"trx;LogFileName={trxName}.trx", "--results-directory", results, "-nodeReuse:false",
        ]);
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

    private sealed record LedgerCaseInfo(string File, string Name, string? CatalogId, List<string> Tags, List<string> Actions)
    {
        public string Key => $"{this.File}#{this.Name}";
    }

    private sealed record StageInfo(bool IsClosed, string? ClosedIn, int Owes, List<string> Needs, List<string> Cases);

    private sealed class LedgerView(object ledger)
    {
        public object? Find(string id) => AcceptanceBinding.Call(ledger, "Find", id);

        public string? ProviderOf(string action) =>
            AcceptanceBinding.Call(ledger, "ProviderOf", action) is { } entry ? (string?)AcceptanceBinding.Get(entry, "Id") : null;
    }

    private sealed record GateRun(
        TempDirFixture Root,
        string Results,
        ProcessRun MsTest,
        ProcessRun UnitTest,
        ProcessRun Verifier,
        JsonObject? Verification,
        XDocument MsTestTrx,
        XDocument UnitTestTrx);

    private sealed record CiRun(
        TempDirFixture Root,
        string Repo,
        string Head,
        IReadOnlyDictionary<string, string> Environment,
        ProcessRun Wrapper,
        JsonObject? Verification);

    private sealed record UnitRun(ProcessRun Run, XDocument? Trx);

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }
}
