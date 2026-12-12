// -----------------------------------------------------------------------
// <copyright file="h2-case-switch-onSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>h2-case-switch-on.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Corpus and Golden
/// Actions H2", Stage 3.5 H2 Case Switch On). The gate scenarios share one replay per test run of the <c>build-and-test</c>
/// job of <c>.github/workflows/build.yml</c>: its Build, Test, Verify and Check-TRX steps, read from the workflow at HEAD and run
/// with this leg's configuration in a detached worktree of HEAD inside a <see cref="TempDirFixture"/> (so the job's build
/// never overwrites assemblies this test host loaded), the job's <c>TestResults</c> folder mapped into that fixture. The repo-tree scenarios read the checkout and git only (D-35): the ledger scenario runs the
/// built <c>suiterun</c> and <c>LedgerTests</c> and reads #167's HC-23 moves from its merge commit and first parent; the
/// provenance and audit-note scenarios read the committed author replay and the #167 audit note, and start no <c>gh</c>;
/// the PG-13 scenario reads line 60 of the H3 feature against <c>suiterun ledger report</c>. Nothing skips.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H2CaseSwitchOnSteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_h2_case_switch_on";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string BuildWorkflow = ".github/workflows/build.yml";
    private const string GateJob = "build-and-test";
    private const string FeatureDirectory = "tests/Features/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2";
    private const string MergeCommitCommand = "git log -1 --format=%H --grep";
    private const string ReplayBegin = "<!-- baseline-replay:begin -->";
    private const string ReplayEnd = "<!-- baseline-replay:end -->";

    private static readonly string[] GateSteps = ["Restore dependencies", "Build", "Test", "Verify acceptance run identity", "Check the acceptance TRX files"];
    private static readonly Regex FailedAction = new(@"\((?<action>[a-z]+(?:\.[A-Za-z]+)+)\)(?=: | row \d+)", RegexOptions.CultureInvariant);
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(15);

    // The executable of every process the steps start, in order.
    private static readonly ConcurrentQueue<string> Started = new();

    private static Lazy<Task<GateRun>> gate = NewGate();

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<ProcessRun> suiteruns = [];

    private List<LedgerCaseInfo> selected = [];
    private GateRun? run;
    private Dictionary<string, string>? treeBefore;
    private ProcessRun? ledgerTestsRun;
    private XDocument? ledgerTestsTrx;
    private string? mergeCommit;
    private string? parentTree;
    private int parentOwes;
    private string? movedFrom;
    private List<(string Id, string Suite, string Stage)>? moves;
    private string? committedPath;
    private string? committedEvidence;
    private JsonObject? authorReplay;
    private string? notePath;
    private string? note;
    private JsonObject? noteFacts;
    private int startedBefore;
    private string? line;

    public H2CaseSwitchOnSteps(IReqnrollOutputHelper output) => this.output = output;

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(H2CaseSwitchOnSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }
    }

    [AfterFeature]
    public static void DisposeGate()
    {
        if (gate.IsValueCreated && gate.Value.IsCompletedSuccessfully)
        {
            RemoveReplay(gate.Value.Result.Root, gate.Value.Result.Worktree);
        }

        gate = NewGate();
    }

    // ---------------- case selection ----------------

    [Given("the {string} cases tagged {string} that call {string}")]
    public void GivenTheCasesThatCall(string stage, string tag, string action)
    {
        this.selected = AllCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains(tag) && c.Actions.Contains(action)).ToList();
        this.output.WriteLine($"{this.selected.Count} {stage} case(s) calling {action}: {string.Join(", ", this.selected.Select(c => c.Name))}");
        this.selected.Should().NotBeEmpty("{0} owes {1} cases that call {2}", stage, tag, action);
    }

    [Given("the e2e workflow {string} runs these scenarios on {string} in {string}")]
    public void GivenTheWorkflowRunsOnAllLegs(string workflow, string oses, string configurations)
    {
        var text = File.ReadAllText(RepoPath(workflow));
        MatrixList(text, "os").Should().BeEquivalentTo(SplitList(oses));
        MatrixList(text, "configuration").Should().BeEquivalentTo(SplitList(configurations));
        text.Should().Contain("Category=e2e&TestCategory=phase-corpus-and-golden-actions-h2", "the workflow runs this phase's scenarios, this one included");
        text.Should().NotContain("continue-on-error", "a failing leg fails the workflow");
    }

    [Given("every {string} step of those cases captures its result and asserts that its {string} is true")]
    public void GivenEveryCompareAssertsMatch(string action, string field)
    {
        var steps = 0;
        foreach (var c in this.selected)
        {
            foreach (var step in StepBlocks(c).Where(s => Regex.IsMatch(s, $@"^\s*action: {Regex.Escape(action)}\s*$", RegexOptions.Multiline)))
            {
                steps++;
                var capture = Regex.Match(step, @"^\s*captureAs: (?<name>\S+)\s*$", RegexOptions.Multiline);
                capture.Success.Should().BeTrue("{0}: every {1} step names its capture:\n{2}", c.Name, action, step);
                var name = Regex.Escape(capture.Groups["name"].Value);
                step.Should().MatchRegex(
                    $@"- var: {name}\.{Regex.Escape(field)}\r?\n\s+(isTrue: true|equals: true)",
                    "{0}: a passing test proves {1} only if the step asserts {2} is true", c.Name, action, field);
            }
        }

        this.output.WriteLine($"{steps} {action} step(s) in {this.selected.Count} case(s), each asserting {field} is true");
        steps.Should().BeGreaterThanOrEqualTo(this.selected.Count);
    }

    [Given("every golden those steps compare is embedded and was generated by opa {string}")]
    public void GivenEveryGoldenIsEmbedded(string version)
    {
        var names = this.selected.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var refs = GoldenRefs().Where(r => names.Contains(r.Case)).ToList();
        refs.Select(r => r.Case).Distinct().Should().BeEquivalentTo(names, "every selected case compares a golden");
        var sets = new Dictionary<string, GoldenSet>(StringComparer.Ordinal);
        foreach (var (caseName, kind, name, _) in refs)
        {
            if (!sets.TryGetValue(kind, out var set))
            {
                set = sets[kind] = GoldenSet.Load(typeof(H2CaseSwitchOnSteps).Assembly, kind);
                set.Sidecar.Opa.Should().Be(version, "the {0} goldens come from opa {1}", kind, version);
                set.FindProblems().Should().BeEmpty("the {0} goldens are fresh", kind);
            }

            set.TryResolve(name, out _).Should().BeTrue("{0}: the {1} golden '{2}' is embedded", caseName, kind, name);
        }

        this.output.WriteLine($"{refs.Count} golden reference(s) of kinds {string.Join(", ", sets.Keys.Order(StringComparer.Ordinal))}");
    }

    // ---------------- the gate ----------------

    [When("the {string} job of {string} replays its {string}, {string}, {string}, {string} and {string} steps on this leg")]
    public async Task WhenTheJobReplays(string job, string workflow, string restore, string build, string test, string verify, string check)
    {
        job.Should().Be(GateJob);
        workflow.Should().Be(BuildWorkflow);
        new[] { restore, build, test, verify, check }.Should().Equal(GateSteps, "the replay runs these build.yml steps, in this order");
        this.run = await gate.Value;
        foreach (var (name, step) in this.run.Steps)
        {
            this.output.WriteLine($"{name}: {step.Command} -> exit {step.ExitCode}");
        }

        foreach (var name in new[] { restore, build, test })
        {
            this.run.Steps[name].ExitCode.Should().Be(0, this.run.Steps[name].Describe());
        }
    }

    [When("its {string} step runs {string} over the job's TestResults")]
    public void WhenTheVerifyStepRuns(string stepName, string script)
    {
        this.run.Should().NotBeNull("the job replayed first");
        File.Exists(RepoPath(script)).Should().BeTrue("{0} is committed", script);
        var verifier = this.run!.Steps[stepName];
        verifier.Command.Should().Contain(script).And.Contain(this.run.Results, "the step reads the replayed job's TestResults");
        this.run.Verification.Should().NotBeNull("the script prints a RunVerification JSON object.\n{0}", verifier.Describe());
        this.output.WriteLine(this.run.Verification!.ToJsonString());
    }

    [Then("its {string} step exits 0 and prints {string}")]
    public void ThenTheJobStepPasses(string stepName, string text)
    {
        var step = this.run!.Steps[stepName];
        step.ExitCode.Should().Be(0, step.Describe());
        step.StdOut.Should().Contain(text);
    }

    [Then("the acceptance TRX holds at least one test for each of those cases and every one of them is {string}")]
    public void ThenEachSelectedCasePasses(string outcome)
    {
        var results = Results(this.run!.MsTestTrx);
        var expanded = 0;
        foreach (var c in this.selected)
        {
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().NotBeEmpty("the gate runs the active case {0}", c.Name);
            tests.Where(t => t.Outcome != outcome).Select(t => $"{t.Name}: {t.Outcome}: {t.Message}")
                .Should().BeEmpty("every expanded test of {0} is {1}", c.Name, outcome);
            expanded += tests.Count;
        }

        this.output.WriteLine($"{expanded} expanded test(s) of {this.selected.Count} case(s), all {outcome}");
    }

    [Then("no test of those cases failed at {string}")]
    public void ThenNoFailureAt(string action) =>
        Results(this.run!.MsTestTrx)
            .Where(r => this.selected.Any(c => BelongsTo(r.Name, c.Name)) && r.Outcome != "Passed" &&
                (FailedAction.Match(r.Message ?? string.Empty).Groups["action"].Value == action || (r.Message ?? string.Empty).Contains(action, StringComparison.Ordinal)))
            .Select(r => $"{r.Name}: {r.Message}")
            .Should().BeEmpty();

    [Then("the verifier exits 0 with no violation")]
    public void ThenTheVerifierPasses()
    {
        var verifier = this.run!.Steps[GateSteps[3]];
        verifier.ExitCode.Should().Be(0, verifier.Describe());
        ((bool?)this.run.Verification!["passed"]).Should().BeTrue();
        JsonStrings(this.run.Verification["violations"]).Should().BeEmpty();
    }

    [Then("the verifier's {string} equals the number of {string}-tagged {string} cases, which is the {string} owes less their {int} active cases off the gate")]
    public void ThenLedgerCasesEqualsOwes(string field, string tag, string stages, string owesStages, int offGate)
    {
        var ids = SplitList(stages);
        var cases = AllCases().Count(c => c.Tags.Contains(tag) && ids.Any(c.Tags.Contains));
        ((int)this.run!.Verification![field]!).Should().Be(cases, "the gate executed exactly the {0}-tagged {1} cases (D-19)", tag, stages);
        AllCases().Count(c => c.Tags.Contains("active") && !c.Tags.Contains(tag) && ids.Any(c.Tags.Contains))
            .Should().Be(offGate, "the ci-only and off-gate cases of {0} are active but not {1}-tagged", stages, tag);
        cases.Should().Be(SplitList(owesStages).Sum(id => Stage(id).Owes) - offGate);
        this.output.WriteLine($"{field}: {cases}");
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

    [Then("every test in the {string} TRX belongs to an {string} case of {string}")]
    public void ThenEveryTestBelongsToTheStages(string dll, string tag, string stages)
    {
        dll.Should().Be($"{MsTestProject}.dll");
        var ids = SplitList(stages);
        var cases = AllCases().Where(c => c.Tags.Contains(tag) && ids.Any(c.Tags.Contains)).ToList();
        Results(this.run!.MsTestTrx).Where(r => !cases.Any(c => BelongsTo(r.Name, c.Name))).Select(r => r.Name)
            .Should().BeEmpty("the gate runs only the active {0} cases", stages);
    }

    // ---------------- ledger ----------------

    [Given("the checked-out {string} has {string} closed with a closedIn matching {string} and owes {int}")]
    public void GivenTheStageIsClosed(string _, string stage, string pattern, int owes)
    {
        var entry = Stage(stage);
        entry.IsClosed.Should().BeTrue("{0} is closed", stage);
        entry.ClosedIn.Should().MatchRegex(pattern);
        entry.Owes.Should().Be(owes);
    }

    [Given("the checked-out {string} has {string} closed with a closedIn matching {string} and owes every case still tagged {string}")]
    public void GivenTheStageIsClosedOwingItsTags(string _, string stage, string pattern, string tag)
    {
        tag.Should().Be(stage);
        var entry = Stage(stage);
        entry.IsClosed.Should().BeTrue("{0} is closed", stage);
        entry.ClosedIn.Should().MatchRegex(pattern);
        entry.Owes.Should().Be(AllCases().Count(c => c.Tags.Contains(stage)));
        this.output.WriteLine($"{stage}: closedIn {entry.ClosedIn}, owes {entry.Owes}");
    }

    [Given("every case tagged {string} carries one of {string}")]
    public void GivenEveryActiveCaseCarries(string tag, string stages)
    {
        var ids = SplitList(stages);
        AllCases().Where(c => c.Tags.Contains(tag) && !ids.Any(c.Tags.Contains)).Select(c => c.Name).Should().BeEmpty();
        ids.Should().OnlyContain(id => Stage(id).IsClosed, "the active set is the cases of the closed stages (D-19)");
    }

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
        var result = await Suiterun(args[1..]);
        this.output.WriteLine(result.Describe());
        this.suiteruns.Add(result);
    }

    [When("OpaNet.Acceptance.UnitTest's {string} run over the checkout")]
    public async Task WhenLedgerTestsRun(string testClass)
    {
        var results = this.Own(new TempDirFixture()).Path;
        var info = TestStartInfo(RepoPath($"{BindingsDirectory}/{UnitTestProject}/{UnitTestProject}.csproj"), UnitTestProject, results, $"FullyQualifiedName~{UnitTestProject}.{testClass}.");
        info.Environment.Remove(JournalVariable);
        this.ledgerTestsRun = await RunAsync(info, ProcessTimeout);
        this.output.WriteLine($"{this.ledgerTestsRun.Command} -> exit {this.ledgerTestsRun.ExitCode}");
        this.ledgerTestsTrx = FindTrx(results, $"{UnitTestProject}.dll");
    }

    [Then("the suiterun run exits {int} and prints {string}")]
    public void ThenSuiterunExitsAndPrints(int exitCode, string text)
    {
        var last = this.suiteruns.Should().ContainSingle().Subject;
        last.ExitCode.Should().Be(exitCode, last.Describe());
        last.StdOut.Should().Contain(text);
    }

    [Then("every {string} test is {string}, including {string}")]
    public void ThenEveryLedgerTestPasses(string testClass, string outcome, string name)
    {
        this.ledgerTestsRun!.ExitCode.Should().Be(0, this.ledgerTestsRun.Describe());
        var results = ResultsWithClass(this.ledgerTestsTrx!);
        results.Should().NotBeEmpty();
        results.Select(r => r.Class).Distinct().Should().Equal([$"{UnitTestProject}.{testClass}"], "the filter keeps the run to {0}", testClass);
        results.Select(r => r.Name).Should().Contain(name);
        results.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty();
        this.output.WriteLine($"{results.Count} {testClass} test(s) {outcome}");
    }

    [Then("that test still asserts the {string} kinds equal {string} and an empty {string} list")]
    public void ThenTheTestAssertsTheKinds(string stage, string kinds, string list)
    {
        var source = File.ReadAllText(RepoPath($"{BindingsDirectory}/{UnitTestProject}/LedgerTests.cs"));
        var start = source.IndexOf("public void StageH2GoldenCompareNames_ResolveInTheEmbeddedGoldenSet()", StringComparison.Ordinal);
        start.Should().BePositive();
        var end = source.IndexOf("[TestMethod]", start, StringComparison.Ordinal);
        var body = source[start..(end < 0 ? source.Length : end)];
        body.Should().Contain($"c.Tags.Stages.Contains(\"{stage}\"");
        var expected = string.Join(", ", SplitList(kinds).Select(k => $"\"{k}\""));
        body.Should().Contain($".Distinct().Should().BeEquivalentTo([{expected}]").And.NotContain("\"capabilities\"]");
        body.Should().Contain($"{list}.Should().BeEmpty(");
    }

    [Then("the {string} kinds of the {string} cases are exactly {string} and every name resolves in the embedded golden set")]
    public void ThenTheStageKindsAre(string action, string stage, string kinds)
    {
        action.Should().Be("golden.compare");
        var names = AllCases().Where(c => c.Tags.Contains(stage)).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var refs = GoldenRefs().Where(r => names.Contains(r.Case)).ToList();
        refs.Select(r => r.Kind).Distinct().Should().BeEquivalentTo(SplitList(kinds));
        var missing = new List<string>();
        foreach (var group in refs.GroupBy(r => r.Kind))
        {
            var set = GoldenSet.Load(typeof(H2CaseSwitchOnSteps).Assembly, group.Key);
            missing.AddRange(group.Where(r => !set.TryResolve(r.Name, out _) || set.Sidecar.InputsOf(r.Name) is null).Select(r => $"{r.Case}: {r.Kind}/{r.Name}"));
        }

        missing.Should().BeEmpty();
        this.output.WriteLine($"{refs.Count} {stage} golden reference(s), kinds {kinds}, none missing");
    }

    [Then("{string} in {string} carries {string} and {string} and not {string}")]
    public void ThenCaseCarries(string caseName, string suite, string stage, string tag, string absent)
    {
        var c = AllCases().Where(x => x.File == suite && x.Name == caseName).Should().ContainSingle().Subject;
        c.Tags.Should().Contain([stage, tag]).And.NotContain(absent);
    }

    [Then("{string} lists {string} in its cases")]
    public void ThenStageListsCase(string stage, string catalogId) => Stage(stage).Cases.Should().Contain(catalogId);

    // ---------------- #167 and its HC-23 moves (D-35 (c)) ----------------

    // The plan's command finds #167's squash merge; the first commit that wrote "closedIn: pr-167" must be that commit.
    [Given("the commit {string} finds for {string} is the one that set {string}'s closedIn")]
    public async Task GivenTheMergeCommit(string command, string grep, string stage)
    {
        command.Should().Be(MergeCommitCommand);
        this.mergeCommit = await MergeCommit(grep);
        var closedIn = $"pr-{Regex.Match(grep, @"#(\d+)").Groups[1].Value}";
        var log = await Git("log", "--reverse", "--format=%H", $"-SclosedIn: {closedIn}", "HEAD", "--", "tests/bdd/stages.yaml");
        log.ExitCode.Should().Be(0, log.Describe());
        Lines(log.StdOut).FirstOrDefault().Should().Be(this.mergeCommit, "{0} set {1}'s closedIn: {2}", grep, stage, closedIn);
        Block(await GitShow($"{this.mergeCommit}:tests/bdd/stages.yaml"), $"\n  - id: {stage}\n", "\n  - id: ").Should().Contain($"\n    closedIn: {closedIn}\n");
        this.output.WriteLine($"{grep}: {this.mergeCommit}");
    }

    [Then("at that commit's first parent {string} is open and owes {int}, the number of cases carrying its tag")]
    public async Task ThenTheFirstParentOwes(string stage, int owes)
    {
        this.parentTree = await this.LedgerAt($"{this.mergeCommit}^1");
        (await this.ReportRow(this.parentTree, stage)).Should().Be($"| {stage} | open | {owes} | {owes} |");
        AllCases(Path.Combine(this.parentTree, "suites")).Count(c => c.Tags.Contains(stage)).Should().Be(owes);
        this.parentOwes = owes;
    }

    [Then("the cases tagged {string} at that commit's first parent and not at that commit are exactly:")]
    public async Task ThenTheMovedCasesAre(string stage, Table table)
    {
        var merged = AllCases(Path.Combine(await this.LedgerAt(this.mergeCommit!), "suites"));
        var after = merged.Where(c => c.Tags.Contains(stage)).Select(c => (c.File, c.Name)).ToHashSet();
        var moved = AllCases(Path.Combine(this.parentTree!, "suites")).Where(c => c.Tags.Contains(stage) && !after.Contains((c.File, c.Name))).ToList();
        moved.Select(c => $"{CatalogId(c)} {c.File}").Should().BeEquivalentTo(table.Rows.Select(r => $"{r["case"]} {r["suite"]}"), "git shows which cases left {0} in {1}", stage, this.mergeCommit);
        this.movedFrom = stage;
        this.moves = table.Rows.Select(r => (r["case"], r["suite"], r["stage"])).ToList();
        foreach (var (id, suite, to) in this.moves)
        {
            merged.Single(c => c.File == suite && c.Tags.Contains(id)).Tags.Should().Contain([to, "pending"], "{0} moved {1} to {2}", this.mergeCommit, id, to);
        }

        this.output.WriteLine($"{stage} at {this.mergeCommit}^1 less at {this.mergeCommit}: {string.Join(", ", this.moves.Select(m => $"{m.Id} -> {m.Stage}"))}");
    }

    [Then("in the checkout each of them is {string} under its product stage, which lists it and owes exactly the cases carrying its tag")]
    public async Task ThenEachMoveIsPending(string tag)
    {
        var all = AllCases();
        var report = await Suiterun("ledger", "report");
        report.ExitCode.Should().Be(0, report.Describe());
        foreach (var (id, suite, to) in this.moves!)
        {
            all.Where(c => c.File == suite && c.Tags.Contains(id)).Should().ContainSingle().Which.Tags.Should().Contain([to, tag]).And.NotContain(this.movedFrom);
            var stage = Stage(to);
            stage.Cases.Should().Contain(id);
            var tagged = all.Count(c => c.Tags.Contains(to));
            stage.Owes.Should().Be(tagged, "{0} owes the cases carrying its tag", to);
            var row = ReportColumns(report.StdOut, to);
            row.Owes.Should().Be(tagged);
            row.Tagged.Should().Be(tagged);
            this.output.WriteLine($"{id}: {tag} under {to}, | {to} | {row.Status} | {row.Owes} | {row.Tagged} |");
        }
    }

    [Then("{string} owes {int}, which is {int} minus those {int} cases and the number of cases still carrying its tag")]
    public void ThenTheStageOwes(string stage, int owes, int parent, int moved)
    {
        parent.Should().Be(this.parentOwes);
        moved.Should().Be(this.moves!.Count);
        owes.Should().Be(parent - moved);
        Stage(stage).Owes.Should().Be(owes);
        AllCases().Count(c => c.Tags.Contains(stage)).Should().Be(owes);
        this.output.WriteLine($"{stage}: {parent} - {moved} = {owes}");
    }

    [Then("the last step of {string} is {string} with kind {string} and actual {string}")]
    public void ThenTheLastStepIs(string caseName, string action, string kind, string actual)
    {
        var c = AllCases().Should().ContainSingle(x => x.Name == caseName).Subject;
        var last = StepBlocks(c).Last();
        last.Should().MatchRegex($@"(?m)^\s*action: {Regex.Escape(action)}\s*$");
        last.Should().MatchRegex($@"(?m)^\s*kind: {Regex.Escape(kind)}\s*$");
        last.Should().MatchRegex($@"(?m)^\s*actual: {Regex.Escape(actual)}\s*$");
        this.output.WriteLine(last);
    }

    [Then("no suiterun run changed a file under {string}")]
    public void ThenNothingChanged(string _) =>
        HashLedgerTree().Should().Equal(this.treeBefore!, "a ledger check or report writes nothing");

    // ---------------- provenance (D-34 (a), D-35 (d)) ----------------

    [Given("the checked-out {string} and the #167 audit note {string} beside this feature")]
    public void GivenTheEvidenceFiles(string committed, string note)
    {
        this.committedPath = $"{FeatureDirectory}/{committed}";
        this.notePath = $"{FeatureDirectory}/{note}";
        File.Exists(RepoPath(this.committedPath)).Should().BeTrue();
        File.Exists(RepoPath(this.notePath)).Should().BeTrue();
    }

    [When("the E2E step reads them")]
    public void WhenTheStepReadsThem()
    {
        this.committedEvidence = ReadText(this.committedPath!);
        this.note = ReadText(this.notePath!);
    }

    [Then("the committed {string} JSON has verdict {string}, commit {string} and filesMatched {int} of {int}")]
    public void ThenTheReplayPassed(string field, string verdict, string commit, int matched, int expected)
    {
        this.authorReplay = JsonNode.Parse(JsonAfter(this.committedEvidence!, field))!.AsObject();
        ((string?)this.authorReplay["verdict"]).Should().Be(verdict);
        var result = this.authorReplay["results"]!.AsArray().Should().ContainSingle().Subject!;
        ((string?)result["verdict"]).Should().Be(verdict);
        ((string?)result["commit"]).Should().Be(commit);
        ((int)result["filesMatched"]!).Should().Be(matched);
        ((int)result["filesExpected"]!).Should().Be(expected);
        result["problems"]!.AsArray().Should().BeEmpty();
    }

    [Then("that commit equals every {string} in {string}")]
    public void ThenTheCommitIsTheCaptureCommit(string field, string metaPath)
    {
        var commit = (string)this.authorReplay!["results"]![0]!["commit"]!;
        var entries = JsonNode.Parse(File.ReadAllText(RepoPath(metaPath)))!["entries"]!.AsArray();
        entries.Should().HaveCount(3);
        entries.Select(e => (string?)e![field]).Should().OnlyContain(c => c == commit);
    }

    // The committed file's only reproducedBy is the crew's pending placeholder; the audit note has none and no copy of
    // the author's replay.
    [Then("neither file has a {string} value taken from {string}")]
    public void ThenNoReproducedByFromAuthor(string field, string source)
    {
        this.authorReplay!.ContainsKey(field).Should().BeFalse();
        var schema = (string)this.authorReplay["schema"]!;
        foreach (var (path, text) in new[] { (this.committedPath!, this.committedEvidence!), (this.notePath!, this.note!) })
        {
            Regex.Matches(text, $"\"{Regex.Escape(field)}\"").Should().BeEmpty("no JSON in {0} carries {1}", path, field);
            foreach (var line in text.Split('\n').Where(l => l.TrimStart().StartsWith(field + ":", StringComparison.Ordinal)))
            {
                line.Trim().Should().Be($"{field}: {ReplayBegin}pending-review{ReplayEnd}", "the only {0} in {1} waits for the crew, not {2}", field, path, source);
            }
        }

        this.note.Should().NotContain(field, "the audit note carries no {0} (D-35 (a))", field).And.NotContain(schema, "the audit note copies no {0} JSON", source);
    }

    [Then("the audit note has no {string} block")]
    public void ThenNoReplayBlock(string block)
    {
        this.note.Should().NotContain($"<!-- {block}:").And.NotContain("pending-review", "the crew's verdict belongs to Stage 3.6's PR (D-35 (d))");
    }

    // ---------------- the #167 audit note (D-35 (a)) ----------------

    [Given("the checked-out #167 audit note {string} beside this feature")]
    public void GivenTheAuditNote(string note)
    {
        this.notePath = $"{FeatureDirectory}/{note}";
        File.Exists(RepoPath(this.notePath)).Should().BeTrue();
        this.startedBefore = Started.Count;
    }

    [When("the E2E step reads it and runs git log -1 --format=%H --grep {string}")]
    public async Task WhenTheStepReadsTheNote(string grep)
    {
        this.note = ReadText(this.notePath!);
        this.noteFacts = JsonNode.Parse(FencedJson(this.note, 0))!.AsObject();
        this.mergeCommit = await MergeCommit(grep);
        this.output.WriteLine($"{MergeCommitCommand} \"{grep}\": {this.mergeCommit}");
    }

    [Then("its first line says it is not the H2 evidence record and names {string} as the record")]
    public void ThenTheFirstLine(string record)
    {
        var first = this.note!.Split('\n')[0].Trim();
        this.output.WriteLine(first);
        first.Should().StartWith("Supplemental audit note for #167.").And.Contain("This is not the H2 evidence record").And.EndWith($"the record is {record}.");
    }

    [Then("it has no {string} field")]
    public void ThenNoField(string field) => this.note.Should().NotContain(field);

    [Then("its {string} equals that commit and its {string} is {string}")]
    public void ThenTheCommits(string mergeField, string headField, string head)
    {
        ((string?)this.noteFacts![mergeField]).Should().Be(this.mergeCommit);
        ((string?)this.noteFacts[headField]).Should().Be(head);
    }

    [Then("it names the {string} run {word} on its headSha and the {string} run {word} on its mergeCommit")]
    public void ThenTheRuns(string prEvent, string prRun, string pushEvent, string pushRun)
    {
        var pr = this.NoteRun(prRun);
        ((string?)pr["event"]).Should().Be(prEvent);
        ((string?)pr["headSha"]).Should().Be((string?)this.noteFacts!["headSha"]);
        var push = this.NoteRun(pushRun);
        ((string?)push["event"]).Should().Be(pushEvent);
        ((string?)push["headSha"]).Should().Be(this.mergeCommit);
        foreach (var r in new[] { pr, push })
        {
            ((string?)r["url"]).Should().Be($"https://github.com/smartpcr/opa-net/actions/runs/{r["id"]}");
        }
    }

    [Then("run {word} has {int} {string} jobs, each {string}, and {int} {string} jobs, {string} being {string}")]
    public void ThenTheJobs(string id, int gates, string gateJob, string gateConclusion, int e2es, string e2eJob, string failed, string conclusion)
    {
        var workflow = File.ReadAllText(RepoPath(BuildWorkflow));
        var legs = MatrixList(workflow, "os").SelectMany(os => MatrixList(workflow, "configuration").Select(c => $"{os}, {c}")).ToList();
        var jobs = this.NoteRun(id)["jobs"]!.AsArray().Select(j => (Name: (string)j!["name"]!, Conclusion: (string)j["conclusion"]!, Url: (string)j["url"]!)).ToList();
        jobs.Should().OnlyContain(j => j.Url.StartsWith($"https://github.com/smartpcr/opa-net/actions/runs/{id}/job/", StringComparison.Ordinal));
        var gate = jobs.Where(j => j.Name.StartsWith(gateJob + " (", StringComparison.Ordinal)).ToList();
        gate.Should().HaveCount(gates);
        gate.Select(j => j.Name).Should().BeEquivalentTo(legs.Select(l => $"{gateJob} ({l})"));
        gate.Should().OnlyContain(j => j.Conclusion == gateConclusion);
        var e2e = jobs.Where(j => j.Name.StartsWith(e2eJob + " (", StringComparison.Ordinal)).ToList();
        e2e.Should().HaveCount(e2es);
        e2e.Select(j => j.Name).Should().BeEquivalentTo(legs.Select(l => $"{e2eJob} ({l})"));
        e2e.Should().ContainSingle(j => j.Name == failed).Which.Conclusion.Should().Be(conclusion);
        this.output.WriteLine($"run {id}: {string.Join("; ", gate.Concat(e2e).Select(j => $"{j.Name} {j.Conclusion}"))}");
    }

    [Then("it names the failing scenario {string}, which {string} declares")]
    public void ThenTheFailingScenario(string scenario, string feature)
    {
        var failing = this.noteFacts!["failingScenario"]!;
        ((string?)failing["scenario"]).Should().Be(scenario);
        var path = (string)failing["feature"]!;
        path.Should().EndWith("/" + feature);
        File.ReadAllText(RepoPath(path)).Should().Contain($"Scenario: {scenario}");
        this.note.Should().Contain(scenario);
    }

    [Then("no {string} job of those runs reads {string}")]
    public void ThenNoJobReads(string job, string conclusion) =>
        this.noteFacts!["runs"]!.AsArray().SelectMany(r => r!["jobs"]!.AsArray())
            .Where(j => ((string)j!["name"]!).StartsWith(job + " (", StringComparison.Ordinal))
            .Should().NotBeEmpty().And.OnlyContain(j => (string)j!["conclusion"]! != conclusion);

    [Then("the steps read no PR body and started no {string} process")]
    public void ThenNoGh(string tool)
    {
        var started = Started.Skip(this.startedBefore).ToList();
        started.Should().NotBeEmpty().And.OnlyContain(name => name == "git", "the note and git are the only sources; {0} is never started", tool);
    }

    // ---------------- the PG-13 line of the H3 feature (D-35 (b)) ----------------

    [When("the E2E step reads line {int} of {string}")]
    public void WhenTheStepReadsLine(int number, string path)
    {
        this.line = File.ReadAllLines(RepoPath(path))[number - 1];
        this.output.WriteLine($"{path}:{number}: {this.line.Trim()}");
    }

    [Then("the line reads {string}")]
    public void ThenTheLineReads(string text) => this.line.Should().MatchRegex($@"(?<![\w-]){Regex.Escape(text)}(?!\d)");

    [Then("that count equals {string}'s owes and the report row's tagged count, both {int}")]
    public void ThenTheCountEqualsTheLedger(string stage, int count)
    {
        int.Parse(Regex.Match(this.line!, $"\"{Regex.Escape(stage)}\" owes (\\d+)").Groups[1].Value).Should().Be(count);
        Stage(stage).Owes.Should().Be(count);
        var report = this.suiteruns.Should().ContainSingle().Subject;
        report.ExitCode.Should().Be(0, report.Describe());
        var row = ReportColumns(report.StdOut, stage);
        row.Owes.Should().Be(count);
        row.Tagged.Should().Be(count);
        this.output.WriteLine($"| {stage} | {row.Status} | {row.Owes} | {row.Tagged} |");
    }

    [Then("the cases tagged {string} are exactly {string}")]
    public void ThenTheTaggedCasesAre(string stage, string ids) =>
        AllCases().Where(c => c.Tags.Contains(stage)).Select(CatalogId).Should().BeEquivalentTo(SplitList(ids));

    [Then("{string} carries {string} and {string}")]
    public void ThenTheCaseCarries(string id, string stage, string tag) =>
        AllCases().Where(c => c.Tags.Contains(id)).Should().ContainSingle().Which.Tags.Should().Contain([stage, tag]);

    // ---------------- helpers ----------------

    private static Lazy<Task<GateRun>> NewGate() => new(RunGateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    // The build-and-test job of build.yml on this leg, read from the workflow: its Build, Test, Verify and Check-TRX steps,
    // in order, each run even when an earlier one failed (as the job's always() steps do). Steps run from the repository
    // root, as the job does; only the job's TestResults folder moves into a temp folder, so the checkout stays clean.
    private static async Task<GateRun> RunGateAsync()
    {
        var root = new TempDirFixture();
        ReplayWorktree? worktree = null;
        try
        {
            // The job builds its checkout's commit. The replay checks HEAD out into a detached worktree of its own, so its
            // bin and obj folders are never the ones whose assemblies this test host has loaded (Windows locks those).
            var head = (await Git("rev-parse", "HEAD")).StdOut.Trim();
            head.Should().MatchRegex("^[0-9a-f]{40}$");
            var dirty = await Git("status", "--porcelain", "--untracked-files=no");
            if (dirty.StdOut.Trim().Length > 0)
            {
                Console.WriteLine($"build-and-test replay: builds HEAD {head}; uncommitted changes in the checkout are not part of it:\n{dirty.StdOut}");
            }

            // core.longpaths: the replay's build output under the OS temp dir passes 260 characters on Windows (D-37 (c)).
            worktree = ReplayWorktree.Add(RepoRoot, root.Combine("s"), head);
            var checkout = worktree.Path;
            var results = root.Combine("TestResults");
            results.Should().NotContainAny([" ", "\t", "'", "\""], "the replay substitutes the folder into the steps' command lines unquoted");
            var job = WorkflowJob(File.ReadAllText(Path.Combine(checkout, ".github", "workflows", "build.yml")), GateJob);
            var variables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["env.SOLUTION_FILE"] = Regex.Match(job, @"^    env:\n(?:      .*\n)*?      SOLUTION_FILE: (?<v>\S+)$", RegexOptions.Multiline).Groups["v"].Value,
                ["matrix.configuration"] = BuildConfiguration,
            };
            variables["env.SOLUTION_FILE"].Should().NotBeEmpty("the {0} job sets SOLUTION_FILE", GateJob);
            string Expand(string text) => Regex.Replace(
                Regex.Replace(text, @"\$\{\{\s*(?<name>[\w.]+)\s*\}\}", m => variables.TryGetValue(m.Groups["name"].Value, out var v) ? v : throw new InvalidOperationException($"{GateJob}: no value for {m.Value}")),
                @"(?<=^|[\s'""])TestResults(?=$|[\s/'""])",
                results.Replace("$", "$$", StringComparison.Ordinal),
                RegexOptions.Multiline);

            var steps = new Dictionary<string, ProcessRun>(StringComparer.Ordinal);
            foreach (var name in GateSteps)
            {
                var step = WorkflowStep(job, name);
                ProcessStartInfo info;
                if (step.Run.Contains('\n'))
                {
                    step.Shell.Should().Be("pwsh", "{0}: a multi-line step of the replay is a pwsh script", name);
                    var script = root.Combine($"step-{steps.Count + 1}.ps1");
                    File.WriteAllText(script, $"$ErrorActionPreference = 'stop'\n{Expand(step.Run)}\nif ((Test-Path -LiteralPath variable:\\LASTEXITCODE)) {{ exit $LASTEXITCODE }}\n");
                    info = NewStartInfo("pwsh");
                    foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", script })
                    {
                        info.ArgumentList.Add(arg);
                    }
                }
                else
                {
                    var words = Expand(step.Run).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    words.Should().NotContain(w => w.Contains('"') || w.Contains('\''), "{0}: a one-line step of the replay has no quoting", name);
                    info = NewStartInfo(words[0] == "dotnet" ? DotnetCommand() : words[0]);
                    foreach (var arg in words.Skip(1))
                    {
                        info.ArgumentList.Add(arg);
                    }
                }

                info.WorkingDirectory = checkout;
                StripRunnerEnvironment(info);
                info.Environment.Remove(AcceptanceBinding.FsRootVariable);
                // No MSBuild node outlives its step holding files of the worktree that RemoveReplay deletes.
                info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
                foreach (var (key, value) in step.Env)
                {
                    // A github.* or secrets.* value (the restore's NuGet credentials) is the runner's own: inherited.
                    if (!Regex.IsMatch(value, @"\$\{\{\s*(github|secrets)\."))
                    {
                        info.Environment[key] = Expand(value);
                    }
                }

                steps[name] = await RunAsync(info, ProcessTimeout);
            }

            return new GateRun(root, worktree, results, steps, ParseLastJsonObject(steps[GateSteps[3]].StdOut)?.AsObject(), FindTrx(results, $"{MsTestProject}.dll"));
        }
        catch (Exception original)
        {
            try
            {
                RemoveReplay(root, worktree);
            }
            catch (Exception cleanup)
            {
                // A failed cleanup must not replace the replay failure that caused it.
                throw new AggregateException("The gate replay failed and its cleanup failed too.", original, cleanup);
            }

            throw;
        }
    }

    // ReplayWorktree.Remove falls back to deleting the directory and pruning, and throws while git still lists it.
    private static void RemoveReplay(TempDirFixture root, ReplayWorktree? worktree)
    {
        try
        {
            worktree?.Remove();
        }
        finally
        {
            root.Dispose();
        }
    }

    // The block of a top-level job of a workflow, line endings normalized.
    private static string WorkflowJob(string workflow, string job)
    {
        var text = workflow.Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = Regex.Match(text, $@"^  {Regex.Escape(job)}:\n", RegexOptions.Multiline);
        start.Success.Should().BeTrue("{0} declares the {1} job", BuildWorkflow, job);
        var end = Regex.Match(text[(start.Index + start.Length)..], @"^  \S", RegexOptions.Multiline);
        return end.Success ? text.Substring(start.Index, start.Length + end.Index) : text[start.Index..];
    }

    // The run text, shell and env of the job step with this name.
    private static (string Run, string? Shell, Dictionary<string, string> Env) WorkflowStep(string job, string name)
    {
        var start = Regex.Match(job, $@"^      - name: {Regex.Escape(name)}\n", RegexOptions.Multiline);
        start.Success.Should().BeTrue("the {0} job has a '{1}' step", GateJob, name);
        var body = job[(start.Index + start.Length)..];
        var end = Regex.Match(body, @"^ {0,6}\S", RegexOptions.Multiline);
        body = end.Success ? body[..end.Index] : body;
        var run = Regex.Match(body, @"^        run: (?<line>.+)$", RegexOptions.Multiline);
        run.Success.Should().BeTrue("the '{0}' step runs a command", name);
        var text = run.Groups["line"].Value.Trim();
        if (text == "|")
        {
            var lines = body[(run.Index + run.Length + 1)..].Split('\n').TakeWhile(l => l.Length == 0 || l.StartsWith("          ", StringComparison.Ordinal));
            text = string.Join('\n', lines.Select(l => l.Length == 0 ? l : l[10..])).TrimEnd();
        }

        var shell = Regex.Match(body, @"^        shell: (?<shell>\S+)$", RegexOptions.Multiline);
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var envBlock = Regex.Match(body, @"^        env:\n(?<vars>(?:          .*\n)+)", RegexOptions.Multiline);
        foreach (Match variable in Regex.Matches(envBlock.Groups["vars"].Value, @"^          (?<key>\w+): (?<value>.+)$", RegexOptions.Multiline))
        {
            env[variable.Groups["key"].Value] = variable.Groups["value"].Value.Trim();
        }

        return (text, shell.Success ? shell.Groups["shell"].Value : null, env);
    }

    private static async Task<string> MergeCommit(string grep)
    {
        var log = await Git("log", "-1", "--format=%H", "--grep", grep);
        log.ExitCode.Should().Be(0, log.Describe());
        var sha = log.StdOut.Trim();
        sha.Should().MatchRegex("^[0-9a-f]{40}$", "a commit subject carries {0} (the checkout has the full history)", grep);
        return sha;
    }

    // The ledger (stages.yaml and suites/*.yml) at a commit, written into a scratch directory.
    private async Task<string> LedgerAt(string commit)
    {
        var tree = this.Own(new TempDirFixture()).Path;
        var suites = Path.Combine(tree, "suites");
        Directory.CreateDirectory(suites);
        var files = await Git("ls-tree", "--name-only", commit, "tests/bdd/suites/");
        files.ExitCode.Should().Be(0, files.Describe());
        foreach (var file in Lines(files.StdOut).Where(f => f.EndsWith(".yml", StringComparison.Ordinal)))
        {
            File.WriteAllText(Path.Combine(suites, Path.GetFileName(file)), await GitShow($"{commit}:{file}"));
        }

        File.WriteAllText(Path.Combine(tree, "stages.yaml"), await GitShow($"{commit}:tests/bdd/stages.yaml"));
        return tree;
    }

    private JsonNode NoteRun(string id) =>
        this.noteFacts!["runs"]!.AsArray().Should().ContainSingle(r => r!["id"]!.ToJsonString() == id, "the note names run {0}", id).Subject!;

    private static string ReadText(string relative) => File.ReadAllText(RepoPath(relative)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static List<string> Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string CatalogId(LedgerCaseInfo c) =>
        c.Tags.Where(t => Regex.IsMatch(t, "^[A-Z][A-Z0-9]*-[0-9]+$")).Should().ContainSingle("{0} carries one catalog id", c.Name).Subject;

    private static Task<ProcessRun> Suiterun(params string[] args)
    {
        var dll = RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        var info = NewStartInfo(DotnetCommand());
        info.ArgumentList.Add(dll);
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return RunAsync(info, ProcessTimeout);
    }

    // The "| <stage> | <status> | <owes> | <tagged> |" row of 'suiterun ledger report' over a scratch ledger.
    private async Task<string> ReportRow(string tree, string stage)
    {
        var report = await Suiterun("ledger", "report", "--suites", Path.Combine(tree, "suites"), "--stages", Path.Combine(tree, "stages.yaml"));
        report.ExitCode.Should().Be(0, report.Describe());
        var row = Row(report.StdOut, stage);
        this.output.WriteLine(row);
        return row;
    }

    private static string Row(string report, string stage) =>
        report.Split('\n').Select(l => l.Trim()).Should().ContainSingle(l => l.StartsWith($"| {stage} |", StringComparison.Ordinal)).Subject;

    private static (string Status, int Owes, int Tagged) ReportColumns(string report, string stage)
    {
        var cells = Row(report, stage).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        cells.Should().HaveCount(4, "a report row is Stage | Status | Owes | Tagged");
        return (cells[1], int.Parse(cells[2], System.Globalization.CultureInfo.InvariantCulture), int.Parse(cells[3], System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<string> GitShow(string spec)
    {
        var show = await Git("show", spec);
        show.ExitCode.Should().Be(0, show.Describe());
        return show.StdOut.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    // The text from the line "start" opens up to the next "next" (or the end).
    private static string Block(string text, string start, string next)
    {
        var at = text.IndexOf(start, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0, "the text has {0}", start.Trim());
        var end = text.IndexOf(next, at + 1, StringComparison.Ordinal);
        return text[at..(end < 0 ? text.Length : end)];
    }

    // The n-th fenced ```json block of a markdown text.
    private static string FencedJson(string text, int index)
    {
        var blocks = Regex.Matches(text.Replace("\r\n", "\n", StringComparison.Ordinal), "^```json\n(?<json>.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline);
        blocks.Count.Should().BeGreaterThan(index, "the record has a JSON block #{0}", index);
        return blocks[index].Groups["json"].Value;
    }

    // The first fenced ```json block after the first line that starts with "<field>".
    private static string JsonAfter(string text, string field)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var at = Regex.Match(normalized, $"^{Regex.Escape(field)}\\b", RegexOptions.Multiline);
        at.Success.Should().BeTrue("the text has a line starting with {0}", field);
        return FencedJson(normalized[at.Index..], 0);
    }

    private static List<LedgerCaseInfo> AllCases(string? suitesDirectory = null)
    {
        var cases = new List<LedgerCaseInfo>();
        foreach (var path in Directory.GetFiles(suitesDirectory ?? RepoPath("tests/bdd/suites"), "*.yml").Order(StringComparer.Ordinal))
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

    // The golden.compare references of every suite, collected by the guard's own GuardRules.GoldenCompareRefs.
    private static List<(string Case, string Kind, string Name, string Step)> GoldenRefs()
    {
        var method = AcceptanceBinding.Type("OpaNet.Acceptance.UnitTest.GuardRules").GetMethod("GoldenCompareRefs", BindingFlags.Public | BindingFlags.Static)!;
        var selects = method.GetParameters()[1].ParameterType;
        var all = Expression.Lambda(selects, Expression.Constant(true), Expression.Parameter(selects.GetGenericArguments()[0])).Compile();
        return Directory.GetFiles(RepoPath("tests/bdd/suites"), "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(path => AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.GuardSuite", "Parse", Path.GetFileNameWithoutExtension(path), File.ReadAllText(path))!)
            .SelectMany(suite => ((IEnumerable)method.Invoke(null, [suite, all])!).Cast<object>())
            .Select(r => (
                (string)AcceptanceBinding.Get(AcceptanceBinding.Get(r, "Case")!, "Name")!,
                (string)AcceptanceBinding.Get(r, "Kind")!,
                (string)AcceptanceBinding.Get(r, "Name")!,
                (string)AcceptanceBinding.Get(r, "Step")!))
            .ToList();
    }

    // The setup and step items of a case, as text: each "      - " item of the case block in its suite file.
    private static List<string> StepBlocks(LedgerCaseInfo c)
    {
        var text = File.ReadAllText(RepoPath($"tests/bdd/suites/{c.File}")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = text.IndexOf($"\n  - name: {c.Name}\n", StringComparison.Ordinal);
        start.Should().BePositive("{0} declares {1}", c.File, c.Name);
        var end = text.IndexOf("\n  - name: ", start + 1, StringComparison.Ordinal);
        var block = text[start..(end < 0 ? text.Length : end)];
        return Regex.Split(block, @"\n(?=      - )").Skip(1).ToList();
    }

    private static StageInfo Stage(string id)
    {
        var ledger = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath("tests/bdd/stages.yaml"))!;
        var entry = AcceptanceBinding.Call(ledger, "Find", id);
        entry.Should().NotBeNull("stages.yaml declares {0}", id);
        return new StageInfo(
            (bool)AcceptanceBinding.Get(entry!, "IsClosed")!,
            (string?)AcceptanceBinding.Get(entry!, "ClosedIn"),
            (int)AcceptanceBinding.Get(entry!, "Owes")!,
            ((IEnumerable)AcceptanceBinding.Get(entry!, "Cases")!).Cast<string>().ToList());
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

    private static List<string> MatrixList(string workflow, string key)
    {
        var match = Regex.Match(workflow, $@"^\s*{key}:\s*\[(?<list>[^\]]*)\]", RegexOptions.Multiline);
        match.Success.Should().BeTrue("the workflow has a {0} matrix", key);
        return SplitList(match.Groups["list"].Value);
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string> JsonStrings(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => array.Select(n => n is JsonValue ? n.ToString() : n!.ToJsonString()).ToList(),
        _ => [node.ToJsonString()],
    };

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
        found.Should().ContainSingle("one TRX for {0} in {1}", dll, results);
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
                catch (System.Text.Json.JsonException)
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

    private static Task<ProcessRun> Git(params string[] args)
    {
        var info = NewStartInfo("git");
        info.StandardOutputEncoding = new System.Text.UTF8Encoding(false);
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("core.quotepath=off");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        // Git reads the checkout only; no GitHub token reaches it (D-35 (a)).
        info.Environment.Remove("GH_TOKEN");
        info.Environment.Remove("GITHUB_TOKEN");
        return RunAsync(info, ProcessTimeout);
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

    // --no-build: built in this configuration by this project's build-order references. A filter with a positive
    // TestCategory predicate replaces the project's default filter; any other filter is ANDed with it.
    private static ProcessStartInfo TestStartInfo(string projectFile, string trxName, string results, string? filter)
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

        if (filter is not null)
        {
            info.ArgumentList.Add("--filter");
            info.ArgumentList.Add(filter);
        }

        StripRunnerEnvironment(info);
        return info;
    }

    // OpaNetRunE2E as an environment variable would become an MSBuild property of every child (D-28 (8) (c)); the outer
    // test host's MSBuild and VSTest variables, and the ci-only and capture switches, are not the build-and-test job's.
    private static void StripRunnerEnvironment(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.Where(key =>
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase) || key.Equals("OPANET_CAPTURE_BASELINES", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OpaNetRunE2E", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info, TimeSpan limit)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";
        Started.Enqueue(Path.GetFileNameWithoutExtension(info.FileName));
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

    private T Own<T>(T disposable)
        where T : IDisposable
    {
        this.disposables.Add(disposable);
        return disposable;
    }

    private sealed record LedgerCaseInfo(string File, string Name, List<string> Tags, List<string> Actions);

    private sealed record StageInfo(bool IsClosed, string? ClosedIn, int Owes, List<string> Cases);

    private sealed record GateRun(TempDirFixture Root, ReplayWorktree Worktree, string Results, IReadOnlyDictionary<string, ProcessRun> Steps, JsonObject? Verification, XDocument MsTestTrx);

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }
}
