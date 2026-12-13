// -----------------------------------------------------------------------
// <copyright file="ledger-tool-and-case-taggingSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>ledger-tool-and-case-tagging.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Harness Foundation H0", Stage 1.3 Ledger Tool and Case Tagging). The built <c>OpaNet.Acceptance</c> binding is
/// loaded from <c>OpaNet.Acceptance.MsTest</c>'s output folder in a separate <see cref="AssemblyLoadContext"/> (this
/// project keeps its YamlDotNet and JsonSchema.Net ranges out of its graph, NU1608) and driven through
/// <see cref="Acceptance"/>: the real <c>LedgerSuite</c>, <c>StageLedger</c>, <c>LedgerRules</c>, <c>LedgerReport</c> and
/// <c>LedgerCommand.Run</c> behind <c>suiterun ledger</c>. Only BCL types cross the context boundary.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class LedgerToolAndCaseTaggingSteps
{
    private const string FeatureTitle = "harness_foundation_h0_ledger_tool_and_case_tagging";

    /// <summary>
    /// The in-memory stage ledger: H0, H1 and H3 closed; H2, H4, H5 and H6 open; one product stage. The same shape as
    /// <c>tests/bdd/stages.yaml</c>, with provider lists cut to what the scenarios use.
    /// </summary>
    private const string StagesText = """
        stages:
          - id: stage-h0
            kind: harness
            status: closed
            closedIn: pr-1
            needs: []
            owes: 0
            provides: [core.*, wait, case.begin, case.end]
          - id: stage-h1
            kind: harness
            status: closed
            closedIn: pr-2
            needs: [stage-h0]
            owes: 0
            provides: [fixture.workspace, fixture.copy, engine.build, engine.eval, engine.inspect]
          - id: stage-h2
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h1]
            owes: 0
            provides: [conformance.run, golden.compare]
          - id: stage-h3
            kind: harness
            status: closed
            closedIn: pr-3
            needs: [stage-h1]
            owes: 0
            provides: [cli.run, bundle.write]
          - id: stage-h4
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h1]
            owes: 0
            provides: [host.start, host.request]
          - id: stage-h5
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h3]
            owes: 0
            provides: [tool.run]
          - id: stage-h6
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h1]
            owes: 0
            provides: []
            fixtures: [testdata/integration/]
          - id: stage-pg-19
            kind: product
            status: open
            closedIn: null
            needs: [stage-h3]
            owes: 0
            cases: [TST-001]
        """;

    private const string ProviderOpen = "provider-open";

    private readonly List<IDisposable> disposables = [];

    private object? ledger;
    private string? suiteText;
    private object? suite;
    private object? testCase;
    private string? rewritten;
    private string? spanCaseName;
    private List<string> rewriteErrors = [];
    private object? derivation;

    private object[] repoSuites = [];
    private object? repoLedger;
    private List<object> repoCases = [];
    private IReadOnlyDictionary<string, int>? stageCounts;
    private Dictionary<string, int>? preSplitTotals;
    private Dictionary<string, int>? postSplitTotals;

    /// <summary>The product stage each HC-23 move sent a case to; a split remainder moved later is owed there now.</summary>
    private readonly Dictionary<string, string> movedUnderHc23 = new(StringComparer.Ordinal);

    private HashSet<string>? implemented;
    private TempDirFixture? workspace;
    private int reportExit;
    private string reportOutput = string.Empty;
    private string reportError = string.Empty;
    private bool reportAssumeClosed;
    private string reportStage = string.Empty;
    private int reportStageCases;
    private IReadOnlyList<object> preflight = [];

    private static string RepoRoot { get; } = FindRepoRoot();

    [AfterScenario]
    public void DisposeScenarioResources()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Rewrite preserves every other byte ----------------

    [Given("an in-memory suite with CRLF line ends:")]
    public void GivenAnInMemorySuiteWithCrlf(string text)
    {
        this.suiteText = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n";
        HasBareLf(this.suiteText).Should().BeFalse();
        this.suiteText.Should().Contain("#").And.Contain("\r\n      cover]", "the first case's tags are a wrapped flow sequence");
    }

    [Given("the in-memory stage ledger")]
    public void GivenTheInMemoryStageLedger()
    {
        this.ledger = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Parse", StagesText);
    }

    [When("{string} rewrites the suite")]
    public void WhenLedgerApplyRewritesTheSuite(string verb)
    {
        verb.Should().Be("ledger apply");
        this.suite = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Parse", "sample", this.suiteText!);
        this.rewritten = this.Rewrite(this.suite!, this.rewriteErrors);
    }

    [Then("the rewrite reports no errors")]
    public void ThenTheRewriteReportsNoErrors()
    {
        this.rewriteErrors.Should().BeEmpty();
    }

    [Then("the output differs from the input only inside the tags span of case {string}")]
    public void ThenTheOutputDiffersOnlyInsideTheTagsSpan(string caseName)
    {
        var input = this.suiteText!;
        var output = this.rewritten!;
        this.spanCaseName = caseName;
        var (start, end) = Span(this.CaseNamed(this.suite!, caseName));
        output.Should().NotBe(input, "apply adds the ledger tags the case lacks");

        output[..start].Should().Be(input[..start], "every byte before the tags span is unchanged");
        output[^(input.Length - end)..].Should().Be(input[end..], "every byte after the tags span is unchanged");

        // The edit is confined to the span: the common prefix and suffix of the two texts reach into it.
        var prefix = 0;
        while (prefix < Math.Min(input.Length, output.Length) && input[prefix] == output[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < Math.Min(input.Length, output.Length) - prefix && input[^(suffix + 1)] == output[^(suffix + 1)])
        {
            suffix++;
        }

        prefix.Should().BeGreaterThanOrEqualTo(start);
        (input.Length - suffix).Should().BeLessThanOrEqualTo(end);
    }

    [Then("that tags span now reads {string}")]
    public void ThenThatTagsSpanNowReads(string expected)
    {
        this.spanCaseName.Should().NotBeNull("a preceding step names the case whose tags span is read");
        var (start, end) = Span(this.CaseNamed(this.suite!, this.spanCaseName!));
        var growth = this.rewritten!.Length - this.suiteText!.Length;
        this.rewritten.Substring(start, end - start + growth).Should().Be(Regex.Unescape(expected));
    }

    [Then("the output keeps every CRLF line end and has no bare LF")]
    public void ThenTheOutputKeepsEveryCrlf()
    {
        CountCrlf(this.rewritten!).Should().Be(CountCrlf(this.suiteText!));
        HasBareLf(this.rewritten!).Should().BeFalse();
    }

    [Then("a second {string} over the output changes nothing")]
    public void ThenASecondApplyChangesNothing(string verb)
    {
        verb.Should().Be("ledger apply");
        var errors = new List<string>();
        var again = this.Rewrite(Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Parse", "sample", this.rewritten!)!, errors);
        errors.Should().BeEmpty();
        again.Should().Be(this.rewritten, "apply is idempotent");
    }

    [Then("{string} over a TempDirFixture copy of the suite writes exactly the rewritten bytes")]
    public void ThenTheCommandWritesTheRewrittenBytes(string command)
    {
        command.Should().Be("suiterun ledger apply");
        var temp = this.Workspace();
        var suitePath = temp.WriteFile(Path.Combine("suites", "01-sample.yml"), this.suiteText!);
        var stagesPath = temp.WriteFile("stages.yaml", StagesText);
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = RunLedger(["apply", suitePath, "--suites", temp.Combine("suites"), "--stages", stagesPath], output, error, null);

        exit.Should().Be(0, "{0}{1}", output, error);
        error.ToString().Should().BeEmpty();
        output.ToString().Should().Contain("rewrote 01-sample.yml");
        File.ReadAllBytes(suitePath).Should().Equal(new UTF8Encoding(false).GetBytes(this.rewritten!));
        var owes = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", stagesPath)!;
        Owes(owes, "stage-h1").Should().Be(1, "apply refills owes: sto-001-first now carries stage-h1");
        Owes(owes, "stage-h3").Should().Be(1, "sto-003-third already carried stage-h3");
    }

    // ---------------- Stage derivation follows the latest provider ----------------

    [Given("an in-memory {string} case {string} gated {string} whose steps use {string}")]
    public void GivenAnInMemoryGatedCase(string vote, string catalogId, string gating, string actions)
    {
        this.SetCase(SuiteText(catalogId, vote, gating, SplitList(actions), stage: null));
    }

    [When("the stage of the case is derived")]
    public void WhenTheStageIsDerived()
    {
        this.derivation = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerRules", "Derive", this.testCase!, this.ledger!);
    }

    [Then("the derived stage is {string} with no errors")]
    public void ThenTheDerivedStageIs(string stage)
    {
        Strings(Acceptance.Get(this.derivation!, "Errors")).Should().BeEmpty();
        Acceptance.Get(this.derivation!, "StageId").Should().Be(stage);
    }

    [Then("{string} appends {string} to the case's tags")]
    public void ThenApplyAppendsToTheTags(string verb, string appended)
    {
        verb.Should().Be("ledger apply");
        var input = this.suiteText!;
        var (start, end) = Span(this.testCase!);
        var errors = new List<string>();

        var output = this.Rewrite(this.suite!, errors);

        errors.Should().BeEmpty();
        input[end - 1].Should().Be(']');
        output.Should().Be(string.Concat(input[..(end - 1)], ", ", appended, input[(end - 1)..]));
        start.Should().BeLessThan(end);
    }

    // ---------------- Committed suites / owed counts (repo tree) ----------------

    [Given("the checked-out suites {string} and stage ledger {string}")]
    public void GivenTheCheckedOutSuites(string suites, string stages)
    {
        var directory = Path.Combine(RepoRoot, Path.GetDirectoryName(suites)!);
        this.repoSuites = Directory.GetFiles(directory, Path.GetFileName(suites))
            .Order(StringComparer.Ordinal)
            .Select(path => Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", path)!)
            .ToArray();
        this.repoSuites.Should().NotBeEmpty();
        this.repoLedger = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", Path.Combine(RepoRoot, stages));
        this.repoCases = this.repoSuites.SelectMany(s => Objects(Acceptance.Get(s, "Cases"))).ToList();
    }

    [When("every case of every suite is parsed with its ledger tags")]
    public void WhenEveryCaseIsParsed()
    {
        this.repoCases.Should().NotBeEmpty();
        this.repoCases.Select(c => Acceptance.Get(c, "Tags")).Should().NotContainNulls();
    }

    [Then("the suites hold as many cases as the Total row of table 7.1 in {string}")]
    public void ThenTheSuitesHoldTheTotal(string document)
    {
        this.repoCases.Should().HaveCount(LoadTable71Total(document)[^1]);
    }

    [Then("each case has exactly one vote tag and exactly one switch tag, which is {string} when its stage tag names a closed stage and {string} otherwise")]
    public void ThenEachCaseHasOneVoteAndOneSwitch(string closedSwitch, string openSwitch)
    {
        var problems = new List<string>();
        foreach (var c in this.repoCases)
        {
            var tags = Acceptance.Get(c, "Tags")!;
            var votes = Objects(Acceptance.Get(tags, "Kinds")).Count(kind => kind.ToString() == "Vote");
            var switches = Strings(Acceptance.Get(tags, "Switches"));
            var stages = StagesOf(c);
            var closed = stages.Count == 1 && Acceptance.Call(this.repoLedger!, "Find", stages[0]) is { } stage && (bool)Acceptance.Get(stage, "IsClosed")!;
            if (votes != 1 || !switches.SequenceEqual([closed ? closedSwitch : openSwitch]))
            {
                problems.Add($"{Key(c)}: {votes} vote tag(s), switches [{string.Join(", ", switches)}]");
            }

            problems.AddRange(Strings(Acceptance.Call(tags, "Validate", Acceptance.Get(c, "Name"), true)).Select(e => $"{Key(c)}: {e}"));
        }

        problems.Should().BeEmpty();
    }

    [Then("every {string} or {string} case has exactly one stage tag, naming a stage of the stage ledger")]
    public void ThenEveryOwingCaseHasOneStageTag(string first, string second)
    {
        var owing = this.CasesWithVote(first, second);
        owing.Should().NotBeEmpty();
        var problems = new List<string>();
        foreach (var c in owing)
        {
            var stages = StagesOf(c);
            if (stages.Count != 1 || Acceptance.Call(this.repoLedger!, "Find", stages[0]) is null)
            {
                problems.Add($"{Key(c)}: stage tags [{string.Join(", ", stages)}]");
            }
        }

        problems.Should().BeEmpty();
    }

    [Then("every {string} or {string} case has no stage tag")]
    public void ThenEveryOtherCaseHasNoStageTag(string first, string second)
    {
        var other = this.CasesWithVote(first, second);
        other.Should().NotBeEmpty();
        other.Where(c => StagesOf(c).Count != 0).Select(Key).Should().BeEmpty();
        (other.Count + this.CasesWithVote("cover", "merge").Count).Should().Be(this.repoCases.Count, "every case has one of the four votes");
    }

    [Then("every case's stage tag is the stage derived from the actions it uses")]
    public void ThenEveryStageTagIsDerived()
    {
        var problems = new List<string>();
        foreach (var c in this.repoCases)
        {
            var derived = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerRules", "Derive", c, this.repoLedger!)!;
            var errors = Strings(Acceptance.Get(derived, "Errors"));
            var tagged = StagesOf(c).SingleOrDefault();
            var stage = (string?)Acceptance.Get(derived, "StageId");
            if (errors.Count > 0 || tagged != stage)
            {
                problems.Add($"{Key(c)}: tagged {tagged ?? "(none)"}, derives {stage ?? "(none)"} {string.Join("; ", errors)}");
            }
        }

        problems.Should().BeEmpty();
    }

    [Then("{string} over the checked-out repository exits 0 with no errors")]
    public void ThenLedgerCheckExitsZero(string command)
    {
        command.Should().Be("suiterun ledger check");
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = RunLedger(["check", "--repo", RepoRoot], output, error, null);

        exit.Should().Be(0, error.ToString());
        error.ToString().Should().BeEmpty();
        output.ToString().Should().Contain($"ledger check: {this.repoCases.Count} case(s) in {this.repoSuites.Length} suite(s), 0 error(s)");
        Strings(Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerReport", "Check", this.SuiteArray(this.repoSuites), this.repoLedger!))
            .Should().BeEmpty();
    }

    [When("the stage tags of every case are counted")]
    public void WhenTheStageTagsAreCounted()
    {
        this.stageCounts = (IReadOnlyDictionary<string, int>)Acceptance.CallStatic(
            "OpaNet.Acceptance.Ledger.LedgerReport", "StageCounts", this.SuiteArray(this.repoSuites))!;
        this.stageCounts.Should().NotBeEmpty();
    }

    [Then("each stage's {string} in the stage ledger equals the number of cases carrying its tag")]
    public void ThenEachStageOwesItsCount(string field)
    {
        field.Should().Be("owes");
        var stages = Objects(Acceptance.Get(this.repoLedger!, "Stages"));
        foreach (var stage in stages)
        {
            var id = (string)Acceptance.Get(stage, "Id")!;
            ((int)Acceptance.Get(stage, "Owes")!).Should().Be(this.stageCounts!.GetValueOrDefault(id), "{0} owes its tagged cases", id);
        }

        this.stageCounts!.Keys.Should().BeSubsetOf(stages.Select(s => (string)Acceptance.Get(s, "Id")!), "every stage tag names a ledger stage");
    }

    [Then("the harness stages H1 to H6 owe {string} after the split and the HC-23 moves")]
    public void ThenTheHarnessStagesOwe(string totals)
    {
        var expected = ParseTotals(totals);
        this.HarnessOwes().Should().Equal(expected);
        Enumerable.Range(1, 6).Select(h => this.stageCounts!.GetValueOrDefault($"stage-h{h}")).Should().Equal(expected);
    }

    [Then("those owes equal the H1 to H6 cells of the Total row of table 7.1 in {string}")]
    public void ThenThoseOwesEqualTable71(string document)
    {
        this.HarnessOwes().Should().Equal(LoadTable71Total(document)[..6]);
    }

    [Then("the post-split totals {string} reconcile to them through the HC-23 moves of table 7.1:")]
    public void ThenThePostSplitTotalsReconcile(string postSplit, Table moves)
    {
        var plan = File.ReadAllText(Path.Combine(RepoRoot, "docs", "test-scenarios", "implementation.md"));
        var current = string.Join("/", Enumerable.Range(1, 6).Select(h => this.stageCounts!.GetValueOrDefault($"stage-h{h}")));
        plan.Should().Contain($"{postSplit} ({current} after the Stage 2.4, 3.5, 4.4, 5.6, 6.9 and 7.4 moves", "table 7.1 states the post-split totals and the totals after the HC-23 moves");

        var totals = Enumerable.Range(1, 6).ToDictionary(h => $"stage-h{h}", h => this.stageCounts!.GetValueOrDefault($"stage-h{h}"));
        this.Reconcile(plan, totals, moves);
        foreach (var row in moves.Rows)
        {
            row["now"].Should().StartWith("stage-pg-", "an HC-23 move goes to the owning product stage");
            this.movedUnderHc23[row["cases"]] = row["now"];
            var stage = Acceptance.Call(this.repoLedger!, "Find", row["now"]);
            stage.Should().NotBeNull(row["now"]);
            Strings(Acceptance.Get(stage!, "Cases")).Should().Contain(row["cases"], "{0} lists its moved case", row["now"]);
        }

        Enumerable.Range(1, 6).Select(h => totals[$"stage-h{h}"]).Should().Equal(ParseTotals(postSplit));
        this.postSplitTotals = totals;
    }

    [Then("the pre-split totals {string} reconcile to the post-split totals through the split remainders of table 7.1:")]
    public void ThenThePreSplitTotalsReconcile(string preSplit, Table remainders)
    {
        var plan = File.ReadAllText(Path.Combine(RepoRoot, "docs", "test-scenarios", "implementation.md"));
        plan.Should().Contain($"pre-split harness totals ({preSplit})");
        this.postSplitTotals.Should().NotBeNull("the post-split totals are reconciled first");

        var totals = new Dictionary<string, int>(this.postSplitTotals!);
        this.Reconcile(plan, totals, remainders);
        remainders.Rows.SelectMany(r => SplitList(r["cases"])).Should().OnlyHaveUniqueItems().And.HaveCount(17, "ID-10 splits 17 of the 18 mixed cases; WASM-013 went back to the vote");
        foreach (var id in remainders.Rows.SelectMany(r => SplitList(r["cases"])))
        {
            var prefix = $"{id.ToLowerInvariant()}-";
            this.repoCases.Where(c => (string?)Acceptance.Get(Acceptance.Get(c, "Tags")!, "CatalogId") == id)
                .Select(c => (string)Acceptance.Get(c, "Name")!)
                .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith("-scope-gated", StringComparison.Ordinal))
                .Should().ContainSingle("{0} has one gated out case", id);
        }

        Enumerable.Range(1, 6).Select(h => totals[$"stage-h{h}"]).Should().Equal(ParseTotals(preSplit));
        this.preSplitTotals = totals;
    }

    [Then("the first-version totals {string} reconcile to the pre-split totals through the moves of table 7.1:")]
    public void ThenTheFirstVersionReconciles(string firstVersion, Table moves)
    {
        var plan = File.ReadAllText(Path.Combine(RepoRoot, "docs", "test-scenarios", "implementation.md"));
        plan.Should().Contain($"first version of this table ({firstVersion})");
        this.preSplitTotals.Should().NotBeNull("the pre-split totals are reconciled first");

        var totals = new Dictionary<string, int>(this.preSplitTotals!);
        this.Reconcile(plan, totals, moves);
        Enumerable.Range(1, 6).Select(h => totals[$"stage-h{h}"]).Should().Equal(ParseTotals(firstVersion));
    }

    private void Reconcile(string plan, Dictionary<string, int> totals, Table moves)
    {
        foreach (var row in moves.Rows)
        {
            var ids = SplitList(row["cases"]);
            var was = SplitList(row["was"]);
            var now = row["now"];
            was.Should().HaveSameCount(ids);
            plan.Should().Contain($"| {row["cases"]} (", "table 7.1 lists the move of {0}", row["cases"]);
            foreach (var id in ids)
            {
                // A split out case shares its remainder's catalog id but carries no stage tag (ID-10).
                var c = this.repoCases.Where(x => (string?)Acceptance.Get(Acceptance.Get(x, "Tags")!, "CatalogId") == id && StagesOf(x).Count != 0)
                    .Should().ContainSingle("{0} has one staged case", id).Subject;
                StagesOf(c).Should().Equal([this.movedUnderHc23.GetValueOrDefault(id, now)], "{0} now derives {1}, or the stage a later HC-23 move sent it to", id, now);
            }

            // Product stages are tracked too so a move between a product and a harness stage moves the harness count.
            foreach (var stage in Enumerable.Repeat(now, ids.Count))
            {
                totals[stage] = totals.GetValueOrDefault(stage) - 1;
            }

            foreach (var stage in was)
            {
                totals[stage] = totals.GetValueOrDefault(stage) + 1;
            }
        }
    }

    // ---------------- Pre-close report exempts only the stage under closure ----------------

    [Given("the in-memory stage ledger with {string} closed and {string} open")]
    public void GivenTheInMemoryLedgerWithStatuses(string closed, string open)
    {
        this.GivenTheInMemoryStageLedger();
        foreach (var id in SplitList(closed))
        {
            Acceptance.Get(Acceptance.Call(this.ledger!, "Find", id)!, "IsClosed").Should().Be(true, "{0} is closed", id);
        }

        foreach (var id in SplitList(open))
        {
            Acceptance.Get(Acceptance.Call(this.ledger!, "Find", id)!, "IsClosed").Should().Be(false, "{0} is open", id);
        }
    }

    [Given("an in-memory {string} case {string} whose steps use {string}")]
    public void GivenAnInMemoryStageCase(string stage, string catalogId, string actions)
    {
        this.SetCase(SuiteText(catalogId, "cover", "gate", SplitList(actions), stage));
        StagesOf(this.testCase!).Should().Equal(stage);
    }

    [Given("the providers of {string} are {string}")]
    public void GivenTheProvidersAre(string actions, string providers)
    {
        SplitList(actions).Select(a => (string?)Acceptance.Get(Acceptance.Call(this.ledger!, "ProviderOf", a)!, "Id"))
            .Should().Equal(SplitList(providers));
    }

    [Given("the implemented actions are OpaNetActions.Implemented plus {string}")]
    public void GivenTheImplementedActions(string actions)
    {
        var real = Strings(Acceptance.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null));
        real.Should().Contain(["case.begin", "case.end"]);
        this.implemented = new HashSet<string>(real.Concat(SplitList(actions)), StringComparer.Ordinal);
    }

    [When("{string} runs over the suite and stage ledger in a TempDirFixture")]
    public void WhenTheReportRuns(string command)
    {
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        words[0].Should().Be("ledger");
        var temp = this.Workspace();
        var suites = temp.Combine("suites");
        if (!Directory.Exists(suites))
        {
            temp.WriteFile(Path.Combine("suites", "01-s.yml"), this.suiteText!);
            temp.WriteFile("stages.yaml", StagesText);
        }

        var output = new StringWriter();
        var error = new StringWriter();
        this.reportExit = RunLedger([.. words[1..], "--suites", suites, "--stages", temp.Combine("stages.yaml")], output, error, this.implemented!);
        this.reportOutput = output.ToString();
        this.reportError = error.ToString();
        this.reportAssumeClosed = words.Contains("--assume-closed");

        var stageAt = Array.IndexOf(words, "--stage");
        stageAt.Should().BeGreaterThan(0, "the preflight report needs --stage <id>");
        var stage = words[stageAt + 1];
        this.reportStage = stage;
        this.reportStageCases = Objects(Acceptance.Get(this.suite!, "Cases")).Count(c => StagesOf(c).Contains(stage, StringComparer.Ordinal));
        this.preflight = Objects(Acceptance.CallStatic(
            "OpaNet.Acceptance.Ledger.LedgerReport",
            "Preflight",
            this.SuiteArray([this.suite!]),
            this.ledger!,
            stage,
            this.reportAssumeClosed,
            this.implemented!));
    }

    [Then("it exits {int} and reports exactly these violations:")]
    public void ThenItReportsExactly(int exit, Table expected)
    {
        var rows = expected.Rows.Select(r => (Action: r["action"], Reason: ProviderOpen, Provider: (string?)r["provider"])).ToList();
        var command = Acceptance.Type("OpaNet.Acceptance.Ledger.LedgerCommand");
        var expectedExit = (int)command.GetField(rows.Count == 0 ? "Success" : "Violations")!.GetValue(null)!;
        exit.Should().Be(expectedExit, "the feature's exit code must match {0} violation row(s)", rows.Count);
        this.reportExit.Should().Be(exit, "{0}{1}", this.reportOutput, this.reportError);
        this.reportError.Should().BeEmpty();

        this.preflight
            .Select(v => ((string)Acceptance.Get(v, "Action")!, (string)Acceptance.Get(v, "Reason")!, (string?)Acceptance.Get(v, "Provider")))
            .Should().Equal(rows);
        this.reportStageCases.Should().BePositive("{0} must tag at least one in-memory case", this.reportStage);

        var lines = this.reportOutput.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        lines.Should().NotBeEmpty();
        lines[0].Should().Be($"HC-26 preflight of {this.reportStage} ({this.reportStageCases} case(s)){(this.reportAssumeClosed ? ", assuming it alone is closed" : string.Empty)}:");
        lines.Skip(1).Should().Equal(
            rows.Zip(this.preflight, (r, v) => $"  {r.Action}: provider stage {r.Provider} is not closed ({Objects(Acceptance.Get(v, "Cases")).Count} case(s))")
                .Append(rows.Count == 0 ? "  no violations" : $"  {rows.Count} violation(s)"));
        this.preflight.Select(v => v.ToString()).Should().Equal(lines.Skip(1).SkipLast(1).Select(l => l.Trim()));
    }

    // ---------------- helpers ----------------

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static int[] ParseTotals(string value) =>
        value.Split('/').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    private static List<object> Objects(object? value) => ((IEnumerable)value!).Cast<object>().ToList();

    private static List<string> Strings(object? value) => ((IEnumerable)value!).Cast<string>().ToList();

    private static List<string> StagesOf(object testCase) => Strings(Acceptance.Get(Acceptance.Get(testCase, "Tags")!, "Stages"));

    private static string Key(object testCase) => $"{Acceptance.Get(testCase, "Suite")}/{Acceptance.Get(testCase, "Name")}";

    private static (int Start, int End) Span(object testCase)
    {
        var span = Acceptance.Get(testCase, "TagsSpan")!;
        return ((int)Acceptance.Get(span, "Start")!, (int)Acceptance.Get(span, "End")!);
    }

    private static int Owes(object ledger, string id) => (int)Acceptance.Get(Acceptance.Call(ledger, "Find", id)!, "Owes")!;

    private static int CountCrlf(string text) => Regex.Count(text, "\r\n");

    private static bool HasBareLf(string text) => Regex.IsMatch(text, "(?<!\r)\n");

    private static int RunLedger(string[] args, TextWriter output, TextWriter error, HashSet<string>? implemented) =>
        (int)(implemented is null
            ? Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerCommand", "Run", args, output, error)
            : Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerCommand", "Run", args, output, error, implemented))!;

    /// <summary>One suite with a <c>case.begin</c> hook and one case, in the layout of the committed suites.</summary>
    private static string SuiteText(string catalogId, string vote, string gating, IEnumerable<string> actions, string? stage)
    {
        var text = new StringBuilder("suite: s\nbeforeEach:\n  - action: case.begin\ntests:\n");
        text.Append(CultureInfo.InvariantCulture, $"  - name: {catalogId.ToLowerInvariant()}-x\n");
        text.Append(CultureInfo.InvariantCulture, $"    tags: [{catalogId}, p0, in-process, {gating}, existing, {vote}{(stage is null ? string.Empty : $", pending, {stage}")}]\n");
        text.Append("    steps:\n");
        foreach (var action in actions)
        {
            text.Append(CultureInfo.InvariantCulture, $"      - action: {action}\n");
        }

        return text.ToString();
    }

    /// <summary>Reads the Total row of table 7.1 of the source plan: H1 to H6, product, Defer, Out and Total.</summary>
    private static int[] LoadTable71Total(string document)
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot, document));
        var start = Array.FindIndex(lines, l => l.StartsWith("### 7.1 ", StringComparison.Ordinal));
        start.Should().BeGreaterThanOrEqualTo(0, "{0} has a section 7.1", document);
        var total = lines.Skip(start + 1).TakeWhile(l => !l.StartsWith('#')).Single(l => l.StartsWith("| **Total**", StringComparison.Ordinal));
        var cells = total.Trim().Trim('|').Split('|').Select(c => c.Trim().Trim('*')).Skip(1)
            .Select(c => int.Parse(c, CultureInfo.InvariantCulture)).ToArray();
        cells.Should().HaveCount(10, "table 7.1 has nine count columns and a total");
        return cells;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    private string Rewrite(object ledgerSuite, List<string> errors) =>
        (string)Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerRules", "Rewrite", ledgerSuite, this.ledger!, errors)!;

    private void SetCase(string text)
    {
        this.suiteText = text;
        this.suite = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Parse", "s", text);
        this.testCase = Objects(Acceptance.Get(this.suite!, "Cases")).Should().ContainSingle().Subject;
    }

    private object CaseNamed(object ledgerSuite, string name) =>
        Objects(Acceptance.Get(ledgerSuite, "Cases")).Should().ContainSingle(c => (string)Acceptance.Get(c, "Name")! == name).Subject;

    private List<object> CasesWithVote(params string[] votes) =>
        this.repoCases.Where(c => votes.Contains((string?)Acceptance.Get(Acceptance.Get(c, "Tags")!, "Vote"))).ToList();

    private int[] HarnessOwes() =>
        Enumerable.Range(1, 6).Select(h => Owes(this.repoLedger!, $"stage-h{h}")).ToArray();

    private Array SuiteArray(IReadOnlyList<object> suites)
    {
        var array = Array.CreateInstance(Acceptance.Type("OpaNet.Acceptance.Ledger.LedgerSuite"), suites.Count);
        for (var i = 0; i < suites.Count; i++)
        {
            array.SetValue(suites[i], i);
        }

        return array;
    }

    private TempDirFixture Workspace()
    {
        if (this.workspace is null)
        {
            this.workspace = new TempDirFixture();
            this.disposables.Add(this.workspace);
        }

        return this.workspace;
    }

    /// <summary>
    /// Late-bound access to the acceptance binding, loaded once per test run from <c>OpaNet.Acceptance.MsTest</c>'s
    /// output folder (built by this project's build-order reference in the same configuration). Reflection exceptions
    /// are unwrapped so the binding's own exception surfaces unchanged.
    /// </summary>
    private static class Acceptance
    {
        private const string HostAssemblyName = "OpaNet.Acceptance.MsTest";
        private static readonly Lazy<Assembly> Assembly = new(Load);

        public static Type Type(string fullName) =>
            Assembly.Value.GetType(fullName) ?? throw new InvalidOperationException($"{fullName} is not in {Assembly.Value.GetName().Name}.");

        public static object? Get(object target, string name) =>
            (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).GetValue(target);

        public static object? Call(object target, string name, params object?[] args) =>
            Invoke(target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name), target, args, name);

        public static object? CallStatic(string typeName, string name, params object?[] args) =>
            Invoke(Type(typeName).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name), null, args, $"{typeName}.{name}");

        private static object? Invoke(IEnumerable<MethodInfo> candidates, object? target, object?[] args, string what)
        {
            var method = candidates.FirstOrDefault(candidate =>
            {
                var parameters = candidate.GetParameters();
                return parameters.Length == args.Length &&
                    parameters.Zip(args).All(pair => pair.Second is null
                        ? !pair.First.ParameterType.IsValueType || Nullable.GetUnderlyingType(pair.First.ParameterType) is not null
                        : pair.First.ParameterType.IsInstanceOfType(pair.Second));
            }) ?? throw new MissingMethodException($"No overload of {what} takes ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}).");
            try
            {
                return method.Invoke(target, args);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        private static Assembly Load()
        {
            var configuration = typeof(LedgerToolAndCaseTaggingSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
                ?? throw new InvalidOperationException("The test assembly records no build configuration.");
            var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
            var path = Path.Combine(RepoRoot, "tests", "bdd", "bindings", "dotnet", HostAssemblyName, "bin", configuration, targetFramework, $"{HostAssemblyName}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", HostAssemblyName, configuration);
            return new BindingLoadContext(path).LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance"));
        }

        /// <summary>Resolves the binding's dependencies (Bdd.Suite, YamlDotNet 16, JsonSchema.Net 7) from the host's deps.json.</summary>
        private sealed class BindingLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.Ledger")
        {
            private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

            protected override Assembly? Load(AssemblyName assemblyName)
            {
                var path = this.resolver.ResolveAssemblyToPath(assemblyName);
                return path is null ? null : this.LoadFromAssemblyPath(path);
            }
        }
    }
}
