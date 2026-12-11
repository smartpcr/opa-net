// -----------------------------------------------------------------------
// <copyright file="h2-case-switch-onSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

using System.Collections;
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
/// Actions H2", Stage 3.5 H2 Case Switch On). The gate scenarios share one run of the real gate per test run: the built
/// <c>OpaNet.Acceptance.MsTest</c> with its own filter and <c>AcceptanceGuardTests</c>, as child
/// <c>dotnet test --no-build</c> processes with the TRX logger and the journal in a <see cref="TempDirFixture"/>, then
/// <c>scripts/verify-acceptance-run.ps1</c>. The ledger scenario runs the built <c>suiterun</c> and <c>LedgerTests</c> over
/// the checkout and reads the suites through the binding loaded by <see cref="AcceptanceBinding"/>. The provenance scenario
/// reads the committed H2 evidence record and, with git, the author's replay at <c>origin/main</c>. Nothing is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H2CaseSwitchOnSteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_h2_case_switch_on";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string GuardTests = "OpaNet.Acceptance.UnitTest.AcceptanceGuardTests";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string EvidenceRecord = "tests/Features/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2/h2-case-switch-on.pr-evidence.md";
    private const string ReplayBegin = "<!-- baseline-replay:begin -->";
    private const string ReplayEnd = "<!-- baseline-replay:end -->";

    private static readonly Regex FailedAction = new(@"\((?<action>[a-z]+(?:\.[A-Za-z]+)+)\)(?=: | row \d+)", RegexOptions.CultureInvariant);
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(15);

    private static Lazy<Task<GateRun>> gate = NewGate();

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<ProcessRun> suiteruns = [];

    private List<LedgerCaseInfo> selected = [];
    private GateRun? run;
    private Dictionary<string, string>? treeBefore;
    private ProcessRun? ledgerTestsRun;
    private XDocument? ledgerTestsTrx;
    private string? record;
    private string? committedEvidence;
    private string? entry;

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
            gate.Value.Result.Root.Dispose();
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

    [When("the gate runs the acceptance projects on this leg")]
    public async Task WhenTheGateRuns()
    {
        this.run = await gate.Value;
        this.output.WriteLine($"{this.run.MsTest.Command} -> exit {this.run.MsTest.ExitCode}");
        this.output.WriteLine($"{this.run.UnitTest.Command} -> exit {this.run.UnitTest.ExitCode}");
        this.run.MsTest.ExitCode.Should().Be(0, this.run.MsTest.Describe());
        this.run.UnitTest.ExitCode.Should().Be(0, this.run.UnitTest.Describe());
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
        this.run!.Verifier.ExitCode.Should().Be(0, this.run.Verifier.Describe());
        ((bool?)this.run.Verification!["passed"]).Should().BeTrue();
        JsonStrings(this.run.Verification["violations"]).Should().BeEmpty();
    }

    [Then("the verifier's {string} equals the number of {string}-tagged {string} cases, which is the {string} owes")]
    public void ThenLedgerCasesEqualsOwes(string field, string tag, string stages, string owesStages)
    {
        var ids = SplitList(stages);
        var cases = AllCases().Count(c => c.Tags.Contains(tag) && ids.Any(c.Tags.Contains));
        ((int)this.run!.Verification![field]!).Should().Be(cases, "the gate executed exactly the {0}-tagged {1} cases (D-19)", tag, stages);
        cases.Should().Be(SplitList(owesStages).Sum(id => Stage(id).Owes));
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

    [Then("{string} owes {int}")]
    public void ThenStageOwes(string stage, int owes) => Stage(stage).Owes.Should().Be(owes);

    [Then("the HC-23 moves out of {string} are exactly:")]
    public void ThenTheMovesAre(string stage, Table table)
    {
        var record = JsonNode.Parse(FencedJson(this.Record(), 0))!;
        var moved = record["movedCases"]!.AsArray().Where(m => (string?)m!["from"] == stage).ToList();
        moved.Select(m => (string)m!["id"]!).Should().BeEquivalentTo(table.Rows.Select(r => r["case"]), "the record lists every HC-23 move out of {0}", stage);
        var all = AllCases();
        foreach (var row in table.Rows)
        {
            var c = all.Where(x => x.File == row["suite"] && x.Tags.Contains(row["case"])).Should().ContainSingle().Subject;
            c.Tags.Should().Contain([row["stage"], "pending"]).And.NotContain(stage);
            Stage(row["stage"]).Cases.Should().Contain(row["case"]);
            moved.Single(m => (string)m!["id"]! == row["case"])!["to"]!.GetValue<string>().Should().Be(row["stage"]);
        }

        Stage(stage).Owes.Should().Be(all.Count(c => c.Tags.Contains(stage)), "{0} owes exactly the cases it still tags", stage);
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

    [Then("the H2 evidence record lists {string} in {string} from {string} to {string}")]
    public void ThenTheRecordListsTheMove(string id, string field, string from, string to)
    {
        var item = JsonNode.Parse(FencedJson(this.Record(), 0))![field]!.AsArray().Should().ContainSingle(m => (string?)m!["id"] == id).Subject!;
        ((string?)item["from"]).Should().Be(from);
        ((string?)item["to"]).Should().Be(to);
    }

    [Then("the H2 evidence record lists {string} in {string} with {string}")]
    public void ThenTheRecordListsTheDefect(string id, string field, string symptom)
    {
        var item = JsonNode.Parse(FencedJson(this.Record(), 0))![field]!.AsArray().Should().ContainSingle(m => (string?)m!["case"] == id).Subject!;
        ((string?)item["symptom"]).Should().Be(symptom);
    }

    [Then("no suiterun run changed a file under {string}")]
    public void ThenNothingChanged(string _) =>
        HashLedgerTree().Should().Equal(this.treeBefore!, "a ledger check writes nothing");

    // ---------------- provenance (D-34 (a), (b)) ----------------

    [Given("the H2 evidence record for {string}, the closedIn of {string}")]
    public void GivenTheRecord(string closedIn, string stage)
    {
        Stage(stage).ClosedIn.Should().Be(closedIn);
        ((string?)JsonNode.Parse(FencedJson(this.Record(), 0))!["closedIn"]).Should().Be(closedIn, "the record belongs to the closing candidate");
    }

    [Given("{string} at {string}")]
    public async Task GivenTheCommittedEvidence(string path, string reference)
    {
        var show = await Git("show", $"{reference}:{path}");
        show.ExitCode.Should().Be(0, "{0} is committed at {1} (the checkout has the full history).\n{2}", path, reference, show.Describe());
        this.committedEvidence = show.StdOut;
    }

    [When("the evaluator reads the {string} entry of {string}")]
    public void WhenTheEvaluatorReadsTheEntry(string move, string section)
    {
        var text = this.Record().Replace("\r\n", "\n", StringComparison.Ordinal);
        var sectionStart = text.IndexOf($"### {section}\n", StringComparison.Ordinal);
        sectionStart.Should().BeGreaterThanOrEqualTo(0, "the record has a {0} section", section);
        var heading = $"#### {move}\n";
        var start = text.IndexOf(heading, sectionStart, StringComparison.Ordinal);
        start.Should().BePositive("{0} has an entry for {1}", section, move);
        var body = start + heading.Length;
        var end = Regex.Match(text[body..], @"^#{1,4} ", RegexOptions.Multiline);
        this.entry = end.Success ? text[start..(body + end.Index)] : text[start..];
    }

    [Then("its {string} JSON equals the committed file's {string} JSON")]
    public void ThenAuthorReplayEquals(string field, string committedField)
    {
        var mine = JsonNode.Parse(JsonAfter(this.entry!, field))!;
        var theirs = JsonNode.Parse(JsonAfter(this.committedEvidence!, committedField))!;
        JsonNode.DeepEquals(mine, theirs).Should().BeTrue("the record copies {0} verbatim.\nrecord: {1}\ncommitted: {2}", field, mine.ToJsonString(), theirs.ToJsonString());
    }

    [Then("that JSON has verdict {string}, commit {string} and filesMatched {int} of {int}")]
    public void ThenTheReplayPassed(string verdict, string commit, int matched, int expected)
    {
        var replay = JsonNode.Parse(JsonAfter(this.entry!, "authorReplay"))!;
        ((string?)replay["verdict"]).Should().Be(verdict);
        var result = replay["results"]!.AsArray().Should().ContainSingle().Subject!;
        ((string?)result["verdict"]).Should().Be(verdict);
        ((string?)result["commit"]).Should().Be(commit);
        ((int)result["filesMatched"]!).Should().Be(matched);
        ((int)result["filesExpected"]!).Should().Be(expected);
        result["problems"]!.AsArray().Should().BeEmpty();
    }

    [Then("that commit equals every {string} in {string}")]
    public void ThenTheCommitIsTheCaptureCommit(string field, string metaPath)
    {
        var commit = (string)JsonNode.Parse(JsonAfter(this.entry!, "authorReplay"))!["results"]![0]!["commit"]!;
        var entries = JsonNode.Parse(File.ReadAllText(RepoPath(metaPath)))!["entries"]!.AsArray();
        entries.Should().HaveCount(3);
        entries.Select(e => (string?)e![field]).Should().OnlyContain(c => c == commit);
        this.entry.Should().Contain(commit, "the entry records capturedAtCommit");
    }

    [Then("the entry has exactly one {string} block, holding {string}")]
    public void ThenOneReplayBlock(string block, string content)
    {
        block.Should().Be("baseline-replay");
        Regex.Matches(this.Record(), Regex.Escape(ReplayBegin)).Should().ContainSingle("the whole record has one crew replay block");
        Regex.Matches(this.Record(), Regex.Escape(ReplayEnd)).Should().ContainSingle();
        this.entry.Should().Contain($"{ReplayBegin}{content}{ReplayEnd}");
    }

    [Then("the entry has no {string} value taken from {string}")]
    public void ThenNoReproducedByFromAuthor(string field, string source)
    {
        var lines = this.entry!.Split('\n').Where(line => line.StartsWith(field + ":", StringComparison.Ordinal)).ToList();
        lines.Should().ContainSingle().Which.Trim().Should().Be($"{field}: {ReplayBegin}pending-review{ReplayEnd}");
        var replay = JsonNode.Parse(JsonAfter(this.entry, source))!.AsObject();
        replay.ContainsKey(field).Should().BeFalse();
        Regex.Matches(this.entry, $"\"{Regex.Escape(field)}\"").Should().BeEmpty("no JSON in the entry carries {0}", field);
    }

    [Then("the record names the crew's replay command {string}")]
    public void ThenTheRecordNamesTheCommand(string command)
    {
        this.entry.Should().Contain($"`{command}`");
        var script = File.ReadAllText(RepoPath("scripts/replay-baseline-capture.ps1"));
        script.Should().Contain("$PreMoveCommit").And.Contain("$Directory");
    }

    [Then("{string} is the parent of the move's squash merge {string}")]
    public async Task ThenTheParentIs(string parent, string merge)
    {
        var rev = await Git("rev-parse", $"{merge}^");
        rev.ExitCode.Should().Be(0, rev.Describe());
        rev.StdOut.Trim().Should().Be(parent);
    }

    // ---------------- helpers ----------------

    private static Lazy<Task<GateRun>> NewGate() => new(RunGateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    // The gate on this leg: MsTest with its own filter, then AcceptanceGuardTests (which writes acceptance-expected.json
    // beside the journal), then the verifier over both.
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

            var info = TestStartInfo(RepoPath($"{BindingsDirectory}/{MsTestProject}/{MsTestProject}.csproj"), MsTestProject, results, null);
            info.Environment[JournalVariable] = journal;
            info.Environment[AcceptanceBinding.FsRootVariable] = fsRoot;
            var msTest = await RunAsync(info, ProcessTimeout);

            var unitInfo = TestStartInfo(RepoPath($"{BindingsDirectory}/{UnitTestProject}/{UnitTestProject}.csproj"), UnitTestProject, results, $"FullyQualifiedName~{GuardTests}.");
            unitInfo.Environment[JournalVariable] = journal;
            var unitTest = await RunAsync(unitInfo, ProcessTimeout);

            var verifierInfo = NewStartInfo("pwsh");
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/verify-acceptance-run.ps1"), "-ResultsDirectory", results })
            {
                verifierInfo.ArgumentList.Add(arg);
            }

            var verifier = await RunAsync(verifierInfo, ProcessTimeout);
            return new GateRun(root, msTest, unitTest, verifier, ParseLastJsonObject(verifier.StdOut)?.AsObject(), FindTrx(results, $"{MsTestProject}.dll"));
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    private string Record() => this.record ??= File.ReadAllText(RepoPath(EvidenceRecord));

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
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("core.quotepath=off");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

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

        // OpaNetRunE2E as an environment variable would become an MSBuild property of every child (D-28 (8) (c)).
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

    private T Own<T>(T disposable)
        where T : IDisposable
    {
        this.disposables.Add(disposable);
        return disposable;
    }

    private sealed record LedgerCaseInfo(string File, string Name, List<string> Tags, List<string> Actions);

    private sealed record StageInfo(bool IsClosed, string? ClosedIn, int Owes, List<string> Cases);

    private sealed record GateRun(TempDirFixture Root, ProcessRun MsTest, ProcessRun UnitTest, ProcessRun Verifier, JsonObject? Verification, XDocument MsTestTrx);

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }
}
