// -----------------------------------------------------------------------
// <copyright file="scope-gated-case-splitSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>scope-gated-case-split.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Harness
/// Foundation H0", Stage 1.4 Scope Gated Case Split). Every scenario reads the checked-out <c>tests/bdd</c> tree. The
/// built <c>OpaNet.Acceptance</c> binding (<c>LedgerSuite</c>, <c>StageLedger</c>, <c>LedgerRules</c>,
/// <c>LedgerReport</c>, <c>LedgerCommand.Run</c>) is loaded from <c>OpaNet.Acceptance.MsTest</c>'s output folder and the
/// real <c>LedgerTests</c> from <c>OpaNet.Acceptance.UnitTest</c>'s output folder, each in its own
/// <see cref="AssemblyLoadContext"/> (this project keeps their YamlDotNet and JsonSchema.Net ranges out of its graph,
/// NU1608). <c>suiterun lint</c> runs as a child process from <c>OpaNet.Acceptance.Cli</c>'s output folder.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class ScopeGatedCaseSplitSteps
{
    private const string FeatureTitle = "harness_foundation_h0_scope_gated_case_split";
    private const string SplitOutSuffix = "-scope-gated";
    private const string NoRemainder = "none";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string ProductPlan = "docs/test-scenarios/implementation.md";
    private const string StoryPlan = "docs/stories/harness-IMPLEMENT-E2E-USING/implementation-plan.md";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(5);

    private readonly List<IDisposable> disposables = [];

    private object[] suites = [];
    private object? ledger;
    private List<object> cases = [];
    private List<SplitId> splitIds = [];
    private Dictionary<string, List<object>> remainderCandidates = new(StringComparer.Ordinal);
    private List<object> gatedCases = [];

    private int checkExit;
    private string checkOutput = string.Empty;
    private string checkError = string.Empty;
    private IReadOnlyDictionary<string, int>? stageCounts;
    private int[]? preSplit;
    private List<string>? hc23Moves;

    private string? suiterun;
    private string? lintWorkingDirectory;
    private string[] lintArguments = [];
    private ProcessRun? lintText;
    private ProcessRun? lintJson;

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(ScopeGatedCaseSplitSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterScenario]
    public void DisposeScenarioResources()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Background ----------------

    [Given("the checked-out suites {string} and stage ledger {string}")]
    public void GivenTheCheckedOutSuites(string suitesGlob, string stages)
    {
        var directory = RepoPath(Path.GetDirectoryName(suitesGlob)!.Replace('\\', '/'));
        this.suites = Directory.GetFiles(directory, Path.GetFileName(suitesGlob))
            .Order(StringComparer.Ordinal)
            .Select(path => Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", path)!)
            .ToArray();
        this.suites.Should().NotBeEmpty("{0} matches the checked-out suites", suitesGlob);
        this.ledger = Acceptance.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath(stages));
        this.cases = this.suites.SelectMany(s => Objects(Acceptance.Get(s, "Cases"))).ToList();
        this.cases.Should().NotBeEmpty();
    }

    [Given("the {int} split case ids of ID-10, with the stage the plan provisionally gave each remainder and the stage it owes:")]
    public void GivenTheSplitCaseIds(int count, Table table)
    {
        this.splitIds = table.Rows
            .Select(r => new SplitId(r["case"], r["suite"], r["provisional"], r["remainder"] == NoRemainder ? null : r["remainder"]))
            .ToList();
        this.splitIds.Should().HaveCount(count).And.OnlyHaveUniqueItems(s => s.Id);
        foreach (var split in this.splitIds)
        {
            this.suites.Select(Name).Should().Contain(split.Suite, "{0} is in suite {1}", split.Id, split.Suite);
            this.Stage(split.Provisional).Should().NotBeNull("{0}'s provisional stage {1} is in the stage ledger", split.Id, split.Provisional);
            if (split.Remainder is not null)
            {
                this.Stage(split.Remainder).Should().NotBeNull("{0}'s remainder stage {1} is in the stage ledger", split.Id, split.Remainder);
            }
        }

        // Table 7.1 of the source plan lists the same split, row by row: the cases ID-10 split and where each moved.
        var plan = File.ReadAllText(RepoPath(ProductPlan));
        foreach (var split in this.splitIds.Where(s => s.Remainder is not null))
        {
            plan.Should().MatchRegex($@"\| [^|\n]*\b{Regex.Escape(split.Id)}\b[^|\n]* \([0-9]{{2}}\) \|[^\n]*\| {Regex.Escape(Short(split.Remainder!))} \|",
                "table 7.1 of {0} moves the {1} remainder to {2}", ProductPlan, split.Id, split.Remainder);
        }
    }

    // ---------------- No split remainder reaches an out-of-scope action ----------------

    [When("each split case id's remainder is found in its suite")]
    public void WhenEachRemainderIsFound()
    {
        this.remainderCandidates = this.splitIds.ToDictionary(
            s => s.Id,
            s => this.cases.Where(c => CatalogId(c) == s.Id && !Name(c).EndsWith(SplitOutSuffix, StringComparison.Ordinal)).ToList(),
            StringComparer.Ordinal);
    }

    [Then("every split case id with a remainder stage has exactly one remainder: its case in its suite without the {string} name suffix")]
    public void ThenEverySplitIdHasOneRemainder(string suffix)
    {
        suffix.Should().Be(SplitOutSuffix);
        var withRemainder = this.splitIds.Where(s => s.Remainder is not null).ToList();
        withRemainder.Should().HaveCount(17, "ID-10 split 17 of the 18 mixed cases");
        foreach (var split in withRemainder)
        {
            var remainder = this.remainderCandidates[split.Id].Should().ContainSingle("{0} keeps one in-scope remainder", split.Id).Subject;
            Suite(remainder).Should().Be(split.Suite, "{0}'s remainder stays in its suite", split.Id);
        }
    }

    [Then("no remainder's own steps or suite hooks use a {string}, {string} or {string} action, which only cases owing no stage still use")]
    public void ThenNoRemainderUsesAnOutOfScopeAction(string first, string second, string third)
    {
        string[] patterns = [first, second, third];
        bool OutOfScope(string action) => patterns.Any(p => p.EndsWith(".*", StringComparison.Ordinal)
            ? action.StartsWith(p[..^1], StringComparison.Ordinal)
            : string.Equals(action, p, StringComparison.Ordinal));

        var problems = this.Remainders()
            .SelectMany(r => AllActions(r).Where(OutOfScope).Select(a => $"{Key(r)} uses {a}"))
            .ToList();
        problems.Should().BeEmpty("no split remainder holds a gated step (IS-H0-5)");

        // The matcher is not vacuous: the suites still hold cases that call these actions, and none of them owes a stage.
        var users = this.cases.Where(c => AllActions(c).Any(OutOfScope)).ToList();
        users.Should().NotBeEmpty("some case of the suites still uses a gated action");
        users.Where(c => Vote(c) is "cover" or "merge" || Stages(c).Count > 0).Select(Key).Should().BeEmpty("no case owing a stage reaches a gated action");
    }

    [Then("no remainder carries the {string} coverage tag")]
    public void ThenNoRemainderIsScopeGated(string coverage)
    {
        this.Remainders().Where(r => Coverage(r).Contains(coverage)).Select(Key).Should().BeEmpty();
    }

    [Then("each remainder keeps a {string} or {string} vote, the switch {string} once its stage closes and {string} before, and exactly one stage tag, the remainder stage of its id")]
    public void ThenEachRemainderOwesItsStage(string firstVote, string secondVote, string closedSwitch, string openSwitch)
    {
        foreach (var split in this.splitIds.Where(s => s.Remainder is not null))
        {
            var remainder = this.remainderCandidates[split.Id].Single();
            var owedBy = this.OwingStage(split);
            var closed = this.Stage(owedBy) is { } stage && (bool)Acceptance.Get(stage, "IsClosed")!;
            Vote(remainder).Should().BeOneOf([firstVote, secondVote], "{0}'s remainder keeps its vote", split.Id);
            Switches(remainder).Should().Equal([closed ? closedSwitch : openSwitch], "{0}'s remainder is switched on exactly when {1} closes", split.Id, owedBy);
            Stages(remainder).Should().Equal([owedBy], "{0}'s remainder carries exactly one stage tag", split.Id);
        }
    }

    /// <summary>
    /// The stage a remainder owes now: its split stage, unless a later HC-23 move (D-17 (d)) listed the id in a product
    /// stage's <c>cases:</c>, as Stage 4.4 did for BND-010 (H3 to PG-21, D-23 (a)).
    /// </summary>
    private string OwingStage(SplitId split) =>
        this.LedgerStages().FirstOrDefault(s => !(bool)Acceptance.Get(s, "IsHarness")! && Strings(Acceptance.Get(s, "Cases")).Contains(split.Id)) is { } listing
            ? (string)Acceptance.Get(listing, "Id")!
            : split.Remainder!;

    [Then("each remainder's stage tag is the stage LedgerRules derives from its remaining actions, with no errors")]
    public void ThenEachRemainderStageIsDerived()
    {
        foreach (var remainder in this.Remainders())
        {
            var derived = this.Derive(remainder);
            Strings(Acceptance.Get(derived, "Errors")).Should().BeEmpty(Key(remainder));
            ((string?)Acceptance.Get(derived, "StageId")).Should().Be(Stages(remainder).Single(), "{0}'s stage tag is the derived one", Key(remainder));
        }
    }

    [Then("{string} has no remainder: its only case is {string}, tagged {string}, with no stage tag and a first step {string}")]
    public void ThenTheUnsplitCaseIsOut(string id, string vote, string coverage, string firstAction)
    {
        this.splitIds.Where(s => s.Remainder is null).Select(s => s.Id).Should().Equal([id], "only {0} kept nothing in scope", id);
        this.remainderCandidates[id].Should().ContainSingle("{0} is one case, not split", id);
        var only = this.cases.Where(c => CatalogId(c) == id).Should().ContainSingle("{0} has no split-off part", id).Subject;
        Name(only).Should().NotEndWith(SplitOutSuffix);
        Vote(only).Should().Be(vote, "{0} went back to the vote", id);
        Coverage(only).Should().Contain(coverage);
        Stages(only).Should().BeEmpty("no stage owes {0}", id);
        Actions(only).Should().StartWith([firstAction], "{0} is skipped from its first step", id);
    }

    [Then("LedgerTests {string} passes over the checked-out tree")]
    public void ThenLedgerTestsPasses(string method)
    {
        UnitTests.Run("LedgerTests", method);
    }

    // ---------------- Every gated part is a separate out case ----------------

    [When("the cases created by the split are found by their {string} name suffix")]
    public void WhenTheSplitCasesAreFound(string suffix)
    {
        suffix.Should().Be(SplitOutSuffix);
        this.gatedCases = this.cases.Where(c => Name(c).EndsWith(suffix, StringComparison.Ordinal)).ToList();
    }

    [Then("there is exactly one per split case id with a remainder stage, in the suite of that id, directly after its remainder")]
    public void ThenThereIsOnePerSplitId()
    {
        var withRemainder = this.splitIds.Where(s => s.Remainder is not null).ToList();
        this.gatedCases.Select(CatalogId).Should().BeEquivalentTo(withRemainder.Select(s => s.Id), "the split created one out case per split id");
        foreach (var gated in this.gatedCases)
        {
            var split = withRemainder.Single(s => s.Id == CatalogId(gated));
            Suite(gated).Should().Be(split.Suite, Key(gated));
            var remainderName = Name(gated)[..^SplitOutSuffix.Length];
            var remainder = this.cases.Should().ContainSingle(c => Suite(c) == split.Suite && Name(c) == remainderName, "{0} follows its remainder", Key(gated)).Subject;
            CatalogId(remainder).Should().Be(split.Id);
            Index(gated).Should().Be(Index(remainder) + 1, "{0} directly follows its remainder", Key(gated));
        }
    }

    [Then("each has vote {string}, no stage tag, the switch {string} and the {string} coverage tag")]
    public void ThenEachGatedCaseIsOut(string vote, string switchTag, string coverage)
    {
        this.gatedCases.Should().NotBeEmpty();
        foreach (var gated in this.gatedCases)
        {
            Vote(gated).Should().Be(vote, Key(gated));
            Stages(gated).Should().BeEmpty("{0} is owed by no stage", Key(gated));
            Switches(gated).Should().Equal([switchTag], Key(gated));
            Coverage(gated).Should().Contain(coverage, Key(gated));
        }
    }

    [Then("each one's first step is {string} with a message citing {string}, and every other step is a {string} action")]
    public void ThenEachGatedCaseSkipsFirst(string firstAction, string decision, string group)
    {
        var prefix = group.EndsWith(".*", StringComparison.Ordinal) ? group[..^1] : group;
        foreach (var gated in this.gatedCases)
        {
            var actions = Actions(gated);
            actions.Should().NotBeEmpty().And.StartWith([firstAction], "{0} skips first", Key(gated));
            actions.Should().OnlyContain(a => a.StartsWith(prefix, StringComparison.Ordinal), "{0} only skips and narrates", Key(gated));
            Strings(Acceptance.Get(gated, "Values"))
                .Should().Contain(v => v.Contains(decision, StringComparison.Ordinal) && v.Contains(CatalogId(gated)!, StringComparison.Ordinal),
                    "{0}'s skip message cites {1} and the split case", Key(gated), decision);
        }
    }

    [Then("LedgerRules derives no stage for any of them, so no stage owes them")]
    public void ThenNoStageOwesTheGatedCases()
    {
        foreach (var gated in this.gatedCases)
        {
            var derived = this.Derive(gated);
            ((string?)Acceptance.Get(derived, "StageId")).Should().BeNull(Key(gated));
            Strings(Acceptance.Get(derived, "Errors")).Should().BeEmpty(Key(gated));
        }

        var counts = this.StageCounts();
        counts.Values.Sum().Should().Be(this.cases.Count(c => Vote(c) is "cover" or "merge"), "only Cover/Merge cases count toward a stage");
    }

    // ---------------- Ledger totals after the split match stages.yaml ----------------

    [When("{string} runs over the checked-out repository and the stage tags are counted")]
    public void WhenLedgerCheckRuns(string command)
    {
        command.Should().Be("suiterun ledger check");
        var output = new StringWriter();
        var error = new StringWriter();
        this.checkExit = (int)Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerCommand", "Run", new[] { "check", "--repo", RepoRoot }, (TextWriter)output, (TextWriter)error)!;
        this.checkOutput = output.ToString();
        this.checkError = error.ToString();
        this.stageCounts = this.StageCounts();
    }

    [Then("the ledger check exits {int} with no errors")]
    public void ThenTheLedgerCheckExits(int exit)
    {
        this.checkExit.Should().Be(exit, this.checkError);
        this.checkError.Should().BeEmpty();
        this.checkOutput.Should().Contain($"ledger check: {this.cases.Count} case(s) in {this.suites.Length} suite(s), 0 error(s)");
        Strings(Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerReport", "Check", this.SuiteArray(), this.ledger!)).Should().BeEmpty();
    }

    [Then("each stage's {string} in the stage ledger equals the number of cases carrying its tag")]
    public void ThenEachStageOwesItsCount(string field)
    {
        field.Should().Be("owes");
        foreach (var stage in this.LedgerStages())
        {
            var id = (string)Acceptance.Get(stage, "Id")!;
            ((int)Acceptance.Get(stage, "Owes")!).Should().Be(this.stageCounts!.GetValueOrDefault(id), "{0} owes its tagged cases", id);
        }

        this.stageCounts!.Keys.Should().BeSubsetOf(this.LedgerStages().Select(s => (string)Acceptance.Get(s, "Id")!));
    }

    [Then("the harness stages' {string} sum to {int}, which equals the number of cases carrying a harness stage tag")]
    public void ThenTheHarnessOwesSum(string field, int total)
    {
        field.Should().Be("owes");
        var harness = this.LedgerStages().Where(s => (bool)Acceptance.Get(s, "IsHarness")!).ToList();
        harness.Sum(s => (int)Acceptance.Get(s, "Owes")!).Should().Be(total);
        harness.Sum(s => this.stageCounts!.GetValueOrDefault((string)Acceptance.Get(s, "Id")!)).Should().Be(total);
        this.cases.Count(c => Stages(c).Any(id => id.StartsWith("stage-h", StringComparison.Ordinal))).Should().Be(total);
    }

    [Then("the harness owes {string} are the pre-split owes {string} plus the remainder stages of the split ids, less the HC-23 moves {string} out of {string}")]
    public void ThenTheHarnessOwesReconcile(string owes, string preSplitOwes, string moves, string movedFrom) =>
        this.ReconcileHarnessOwes(owes, preSplitOwes, [(moves, movedFrom)]);

    [Then("the harness owes {string} are the pre-split owes {string} plus the remainder stages of the split ids, less the HC-23 moves {string} out of {string} and {string} out of {string}")]
    public void ThenTheHarnessOwesReconcileTwoStages(string owes, string preSplitOwes, string moves, string movedFrom, string moreMoves, string moreMovedFrom) =>
        this.ReconcileHarnessOwes(owes, preSplitOwes, [(moves, movedFrom), (moreMoves, moreMovedFrom)]);

    [Then("the harness owes {string} are the pre-split owes {string} plus the remainder stages of the split ids, less the HC-23 moves {string} out of {string}, {string} out of {string} and {string} out of {string}")]
    public void ThenTheHarnessOwesReconcileThreeStages(
        string owes, string preSplitOwes, string moves, string movedFrom, string moreMoves, string moreMovedFrom, string lastMoves, string lastMovedFrom) =>
        this.ReconcileHarnessOwes(owes, preSplitOwes, [(moves, movedFrom), (moreMoves, moreMovedFrom), (lastMoves, lastMovedFrom)]);

    [Then("the harness owes {string} are the pre-split owes {string} plus the remainder stages of the split ids, less the HC-23 moves {string} out of {string}, {string} out of {string}, {string} out of {string} and {string} out of {string}")]
    public void ThenTheHarnessOwesReconcileFourStages(
        string owes, string preSplitOwes, string moves, string movedFrom, string moreMoves, string moreMovedFrom, string thirdMoves, string thirdMovedFrom, string lastMoves, string lastMovedFrom) =>
        this.ReconcileHarnessOwes(owes, preSplitOwes, [(moves, movedFrom), (moreMoves, moreMovedFrom), (thirdMoves, thirdMovedFrom), (lastMoves, lastMovedFrom)]);

    [Then("the harness owes {string} are the pre-split owes {string} plus the remainder stages of the split ids, less the HC-23 moves {string} out of {string}, {string} out of {string}, {string} out of {string}, {string} out of {string} and {string} out of {string}")]
    public void ThenTheHarnessOwesReconcileFiveStages(
        string owes, string preSplitOwes, string moves, string movedFrom, string moreMoves, string moreMovedFrom, string thirdMoves, string thirdMovedFrom,
        string fourthMoves, string fourthMovedFrom, string lastMoves, string lastMovedFrom) =>
        this.ReconcileHarnessOwes(
            owes, preSplitOwes, [(moves, movedFrom), (moreMoves, moreMovedFrom), (thirdMoves, thirdMovedFrom), (fourthMoves, fourthMovedFrom), (lastMoves, lastMovedFrom)]);

    [Then("the harness owes {string} are the pre-split owes {string} plus the remainder stages of the split ids, less the HC-23 moves {string} out of {string}, {string} out of {string}, {string} out of {string}, {string} out of {string}, {string} out of {string} and {string} out of {string}")]
    public void ThenTheHarnessOwesReconcileSixStages(
        string owes, string preSplitOwes, string moves, string movedFrom, string moreMoves, string moreMovedFrom, string thirdMoves, string thirdMovedFrom,
        string fourthMoves, string fourthMovedFrom, string fifthMoves, string fifthMovedFrom, string lastMoves, string lastMovedFrom) =>
        this.ReconcileHarnessOwes(
            owes,
            preSplitOwes,
            [(moves, movedFrom), (moreMoves, moreMovedFrom), (thirdMoves, thirdMovedFrom), (fourthMoves, fourthMovedFrom), (fifthMoves, fifthMovedFrom), (lastMoves, lastMovedFrom)]);

    private void ReconcileHarnessOwes(string owes, string preSplitOwes, (string Moves, string From)[] groups)
    {
        var actual = this.HarnessOwes();
        actual.Should().Equal(ParseTotals(owes));
        this.preSplit = ParseTotals(preSplitOwes);
        var plan = File.ReadAllText(RepoPath(ProductPlan));
        plan.Should().Contain($"pre-split harness totals ({preSplitOwes})");
        var movedOutOf = groups.SelectMany(g => SplitList(g.Moves).Select(id => (Id: id, g.From))).ToList();
        this.hc23Moves = movedOutOf.Select(m => m.Id).ToList();
        foreach (var (id, movedFrom) in movedOutOf)
        {
            plan.Should().Contain($"| {id} (", "table 7.1 lists the HC-23 move of {0}", id);
            var owed = this.cases.Where(c => CatalogId(c) == id && Stages(c).Count > 0).Should().ContainSingle(id).Subject;
            var now = Stages(owed).Single();
            now.Should().StartWith("stage-pg-", "{0} moved from {1} to a product stage under HC-23", id, movedFrom);
            Strings(Acceptance.Get(this.Stage(now)!, "Cases")).Should().Contain(id, "{0} lists its moved case", now);
        }

        for (var h = 1; h <= 6; h++)
        {
            var moved = this.splitIds.Count(s => s.Remainder == $"stage-h{h}");
            var movedOut = movedOutOf.Count(m => m.From == $"stage-h{h}");
            actual[h - 1].Should().Be(this.preSplit[h - 1] + moved - movedOut, "stage-h{0} gained {1} split remainder(s) and lost {2} HC-23 move(s)", h, moved, movedOut);
        }
    }

    [Then("the plan's provisional owes {string} are the pre-split owes plus the provisional stages of the split ids, {int} in all")]
    public void ThenTheProvisionalOwesReconcile(string owes, int total)
    {
        this.preSplit.Should().NotBeNull("the pre-split owes are read first");
        var provisional = ParseTotals(owes);
        provisional.Sum().Should().Be(total);
        for (var h = 1; h <= 6; h++)
        {
            var moved = this.splitIds.Count(s => s.Provisional == $"stage-h{h}");
            provisional[h - 1].Should().Be(this.preSplit![h - 1] + moved, "the plan provisionally gave stage-h{0} {1} remainder(s)", h, moved);
        }

        var cells = string.Join(", ", provisional.Select((n, i) => $"H{i + 1} {n}"));
        // The plan may qualify the list after the last cell (", before the HC-23 moves of D-17 (d))"), so the cells end at ')' or ','.
        File.ReadAllText(RepoPath(StoryPlan)).Should().MatchRegex(
            System.Text.RegularExpressions.Regex.Escape($"({total} owed: {cells}") + "[),]",
            "the story plan states the provisional totals");
    }

    [Then("the {int} owed are the provisional {int} less the split ids without a remainder, {string}, which no stage owes, and less the HC-23 moves")]
    public void ThenTheOwedAreTheProvisionalLessTheUnsplit(int owed, int provisional, string ids)
    {
        this.hc23Moves.Should().NotBeNull("the HC-23 moves are read first");
        var unsplit = this.splitIds.Where(s => s.Remainder is null).ToList();
        unsplit.Select(s => s.Id).Should().Equal(SplitList(ids));
        var harnessOwes = this.HarnessOwes().Sum();
        harnessOwes.Should().Be(owed);
        (provisional - unsplit.Count(s => s.Provisional.StartsWith("stage-h", StringComparison.Ordinal)) - this.hc23Moves!.Count).Should().Be(owed);
        foreach (var id in unsplit.Select(s => s.Id))
        {
            this.cases.Where(c => CatalogId(c) == id).Should().OnlyContain(c => Stages(c).Count == 0, "no stage owes {0}", id);
            this.LedgerStages().Should().NotContain(s => Strings(Acceptance.Get(s, "Cases")).Contains(id), "no product stage lists {0}", id);
        }
    }

    [Then("the suites hold {int} cases, with {int} owed by product stages, {int} {string} and {int} {string}, the Total row of table 7.1 in {string}")]
    public void ThenTheSuitesHoldTheTotals(int total, int product, int defer, string deferVote, int outCount, string outVote, string document)
    {
        this.cases.Should().HaveCount(total);
        var productStages = this.LedgerStages().Where(s => !(bool)Acceptance.Get(s, "IsHarness")!).ToList();
        productStages.Sum(s => (int)Acceptance.Get(s, "Owes")!).Should().Be(product);
        productStages.Sum(s => this.stageCounts!.GetValueOrDefault((string)Acceptance.Get(s, "Id")!)).Should().Be(product);
        this.cases.Count(c => Vote(c) == deferVote).Should().Be(defer);
        this.cases.Count(c => Vote(c) == outVote).Should().Be(outCount);

        var row = LoadTable71Total(document);
        row[..6].Should().Equal(this.HarnessOwes(), "the H1..H6 cells of table 7.1 are the harness owes");
        row[6..].Should().Equal([product, defer, outCount, total]);
    }

    [Then("{string} stay in the stage ledger with {string} {int} and no cases")]
    public void ThenTheScopeGatedStagesStay(string ids, string field, int owes)
    {
        field.Should().Be("owes");
        foreach (var id in SplitList(ids))
        {
            var stage = this.Stage(id);
            stage.Should().NotBeNull("{0} stays in the stage ledger (D-9)", id);
            ((string)Acceptance.Get(stage!, "Kind")!).Should().Be("product", id);
            ((int)Acceptance.Get(stage!, "Owes")!).Should().Be(owes, id);
            Strings(Acceptance.Get(stage!, "Cases")).Should().BeEmpty(id);
            this.stageCounts!.GetValueOrDefault(id).Should().Be(0, "no case carries {0}", id);
        }
    }

    [Then("{string} lists {string} among its cases")]
    public void ThenTheStageListsTheCases(string id, string ids)
    {
        var stage = this.Stage(id);
        stage.Should().NotBeNull();
        Strings(Acceptance.Get(stage!, "Cases")).Should().Contain(SplitList(ids));
        foreach (var catalogId in SplitList(ids))
        {
            var owed = this.cases.Where(c => CatalogId(c) == catalogId && Stages(c).Count > 0).Should().ContainSingle(catalogId).Subject;
            Stages(owed).Should().Equal([id], "{0}'s remainder is owed by {1}", catalogId, id);
        }
    }

    // ---------------- Lint stays clean after the split ----------------

    [Given("{string} built from {string} in the configuration of this test run")]
    public void GivenSuiterunBuilt(string assemblyName, string project)
    {
        var path = RepoPath($"{BindingsDirectory}/{project}/bin/{BuildConfiguration}/{TargetFramework}/{assemblyName}.dll");
        File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference before the E2E tests run", project, BuildConfiguration);
        this.suiterun = path;
    }

    [When("{string} runs in {string}")]
    public void WhenSuiterunLintRuns(string command, string directory)
    {
        var tokens = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        tokens[0].Should().Be("suiterun");
        tokens[1].Should().Be("lint");
        this.lintArguments = tokens[1..];
        this.lintWorkingDirectory = RepoPath(directory);
        this.lintText = this.RunSuiterun(this.lintWorkingDirectory, this.lintArguments);
        this.lintJson = this.RunSuiterun(this.lintWorkingDirectory, [.. this.lintArguments, "--json"]);
    }

    [Then("it exits {int} and reports {int} errors and {int} warnings")]
    public void ThenLintReports(int exit, int errors, int warnings)
    {
        this.lintText!.ExitCode.Should().Be(exit, this.lintText.Describe());
        this.lintJson!.ExitCode.Should().Be(exit, this.lintJson.Describe());
        var findings = ParseFindings(this.lintJson);
        findings.Count(f => f.Severity == "error").Should().Be(errors, this.lintJson.Describe());
        findings.Count(f => f.Severity == "warning").Should().Be(warnings, this.lintJson.Describe());
        findings.Should().BeEmpty("--strict reports every finding, and none is left");
    }

    [Then("it reports {string}")]
    public void ThenLintSays(string summary)
    {
        this.lintText!.Stdout.Should().Contain(summary, this.lintText.Describe());
        var suiteFiles = Directory.GetFiles(Path.Combine(this.lintWorkingDirectory!, "suites"), "*.yml").Length;
        summary.Should().Contain($"{suiteFiles} suite file(s)", "every checked-out suite is linted");
    }

    [Then("the same lint over a TempDirFixture copy whose {string} case of {string} calls {string} instead of {string} exits {int} with one {string} error naming it")]
    public void ThenLintCatchesABrokenSplitCase(string suffix, string id, string bogus, string original, int exit, string code)
    {
        suffix.Should().Be(SplitOutSuffix);
        var split = this.splitIds.Single(s => s.Id == id);
        var gated = this.cases.Single(c => CatalogId(c) == id && Name(c).EndsWith(suffix, StringComparison.Ordinal));

        var workspace = new TempDirFixture();
        this.disposables.Add(workspace);
        CopyDirectory(Path.Combine(this.lintWorkingDirectory!, "suites"), Path.Combine(workspace.Path, "suites"));
        CopyDirectory(Path.Combine(this.lintWorkingDirectory!, "schema"), Path.Combine(workspace.Path, "schema"));

        var file = Path.Combine(workspace.Path, "suites", $"{split.Suite}.yml");
        var text = File.ReadAllText(file);
        var start = Regex.Match(text, $@"^  - name: {Regex.Escape(Name(gated))}\r?$", RegexOptions.Multiline);
        start.Success.Should().BeTrue("{0} is in {1}", Name(gated), file);
        var target = $"action: {original}";
        var at = text.IndexOf(target, start.Index, StringComparison.Ordinal);
        at.Should().BeGreaterThan(start.Index);
        var line = text[..at].Count(ch => ch == '\n') + 1;
        File.WriteAllText(file, string.Concat(text.AsSpan(0, at), $"action: {bogus}", text.AsSpan(at + target.Length)));

        var run = this.RunSuiterun(workspace.Path, [.. this.lintArguments, "--json"]);
        run.ExitCode.Should().Be(exit, run.Describe());
        var finding = ParseFindings(run).Should().ContainSingle(run.Describe()).Subject;
        finding.Code.Should().Be(code);
        finding.Severity.Should().Be("error");
        Path.GetFileName(finding.File).Should().Be($"{split.Suite}.yml");
        finding.Line.Should().Be(line, "the finding points at {0}'s first step", Name(gated));
        finding.Message.Should().Contain(bogus);
    }

    // ---------------- helpers ----------------

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static int[] ParseTotals(string value) =>
        value.Split('/').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>The way table 7.1 names a stage: <c>stage-h3</c> is H3 and <c>stage-pg-21</c> is PG-21.</summary>
    private static string Short(string stage) =>
        stage.StartsWith("stage-pg-", StringComparison.Ordinal) ? $"PG-{stage["stage-pg-".Length..]}" : $"H{stage["stage-h".Length..]}";

    private static List<object> Objects(object? value) => ((IEnumerable)value!).Cast<object>().ToList();

    private static List<string> Strings(object? value) => ((IEnumerable)value!).Cast<string>().ToList();

    private static object Tags(object testCase) => Acceptance.Get(testCase, "Tags")!;

    private static string Name(object value) => (string)Acceptance.Get(value, "Name")!;

    private static string Suite(object testCase) => (string)Acceptance.Get(testCase, "Suite")!;

    private static int Index(object testCase) => (int)Acceptance.Get(testCase, "Index")!;

    private static string? CatalogId(object testCase) => (string?)Acceptance.Get(Tags(testCase), "CatalogId");

    private static string? Vote(object testCase) => (string?)Acceptance.Get(Tags(testCase), "Vote");

    private static List<string> Stages(object testCase) => Strings(Acceptance.Get(Tags(testCase), "Stages"));

    private static List<string> Switches(object testCase) => Strings(Acceptance.Get(Tags(testCase), "Switches"));

    private static List<string> Coverage(object testCase) => Strings(Acceptance.Get(Tags(testCase), "Coverage"));

    private static List<string> Actions(object testCase) => Strings(Acceptance.Get(testCase, "Actions"));

    private static List<string> AllActions(object testCase) => Strings(Acceptance.Get(testCase, "AllActions"));

    private static string Key(object testCase) => $"{Suite(testCase)}/{Name(testCase)}";

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    /// <summary>Reads the Total row of table 7.1 of the source plan: H1 to H6, product, Defer, Out and Total.</summary>
    private static int[] LoadTable71Total(string document)
    {
        var lines = File.ReadAllLines(RepoPath(document));
        var start = Array.FindIndex(lines, l => l.StartsWith("### 7.1 ", StringComparison.Ordinal));
        start.Should().BeGreaterThanOrEqualTo(0, "{0} has a section 7.1", document);
        var total = lines.Skip(start + 1).TakeWhile(l => !l.StartsWith('#')).Single(l => l.StartsWith("| **Total**", StringComparison.Ordinal));
        var cells = total.Trim().Trim('|').Split('|').Select(c => c.Trim().Trim('*')).Skip(1)
            .Select(c => int.Parse(c, CultureInfo.InvariantCulture)).ToArray();
        cells.Should().HaveCount(10, "table 7.1 has nine count columns and a total");
        return cells;
    }

    private static List<LintFinding> ParseFindings(ProcessRun run)
    {
        using var document = JsonDocument.Parse(run.Stdout);
        document.RootElement.ValueKind.Should().Be(JsonValueKind.Array, run.Describe());
        return document.RootElement.EnumerateArray()
            .Select(f => new LintFinding(
                f.GetProperty("code").GetString()!,
                f.GetProperty("severity").GetString()!,
                f.GetProperty("file").GetString()!,
                f.GetProperty("line").GetInt32(),
                f.GetProperty("message").GetString()!))
            .ToList();
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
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

    private ProcessRun RunSuiterun(string workingDirectory, IEnumerable<string> args)
    {
        this.suiterun.Should().NotBeNull("suiterun is located first");
        var info = new ProcessStartInfo(DotnetCommand())
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(this.suiterun!);
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        // The child inherits MSBuild and VSTest variables from the outer `dotnet test`; it starts clean.
        foreach (var name in info.Environment.Keys.ToList())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || name.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";

        var command = $"suiterun {string.Join(' ', args)} (in {workingDirectory})";
        using var process = Process.Start(info) ?? throw new InvalidOperationException("dotnet did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ProcessTimeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{command} did not finish within {ProcessTimeout}.");
        }

        process.WaitForExit();
        return new ProcessRun(command, process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }

    private IEnumerable<object> Remainders() =>
        this.splitIds.Where(s => s.Remainder is not null).Select(s => this.remainderCandidates[s.Id].Single());

    private List<object> LedgerStages() => Objects(Acceptance.Get(this.ledger!, "Stages"));

    private object? Stage(string id) => Acceptance.Call(this.ledger!, "Find", id);

    private object Derive(object testCase) =>
        Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerRules", "Derive", testCase, this.ledger!)!;

    private int[] HarnessOwes() =>
        Enumerable.Range(1, 6).Select(h => (int)Acceptance.Get(this.Stage($"stage-h{h}")!, "Owes")!).ToArray();

    private IReadOnlyDictionary<string, int> StageCounts() =>
        (IReadOnlyDictionary<string, int>)Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerReport", "StageCounts", this.SuiteArray())!;

    private Array SuiteArray()
    {
        var array = Array.CreateInstance(Acceptance.Type("OpaNet.Acceptance.Ledger.LedgerSuite"), this.suites.Length);
        for (var i = 0; i < this.suites.Length; i++)
        {
            array.SetValue(this.suites[i], i);
        }

        return array;
    }

    private sealed record SplitId(string Id, string Suite, string Provisional, string? Remainder);

    private sealed record LintFinding(string Code, string Severity, string File, int Line, string Message);

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public string Describe() => $"{this.Command} -> exit {this.ExitCode}\nstdout:\n{Tail(this.Stdout)}\nstderr:\n{Tail(this.Stderr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];
    }

    /// <summary>Resolves an assembly's dependencies from its own deps.json, isolated from this test process.</summary>
    private sealed class IsolatedLoadContext(string name, string mainAssemblyPath) : AssemblyLoadContext(name)
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        public static Assembly LoadFrom(string name, string project, string assemblyName)
        {
            var path = RepoPath($"{BindingsDirectory}/{project}/bin/{BuildConfiguration}/{TargetFramework}/{project}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", project, BuildConfiguration);
            return new IsolatedLoadContext(name, path).LoadFromAssemblyName(new AssemblyName(assemblyName));
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }

    /// <summary>
    /// Late-bound access to the acceptance binding, loaded once per test run from <c>OpaNet.Acceptance.MsTest</c>'s
    /// output folder. Reflection exceptions are unwrapped so the binding's own exception surfaces unchanged.
    /// </summary>
    private static class Acceptance
    {
        private static readonly Lazy<Assembly> Assembly =
            new(() => IsolatedLoadContext.LoadFrom("OpaNet.Acceptance.ScopeGatedSplit", "OpaNet.Acceptance.MsTest", "OpaNet.Acceptance"));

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
    }

    /// <summary>
    /// The harness unit tests (<c>OpaNet.Acceptance.UnitTest</c>), loaded once per test run from their own output folder.
    /// A test method is run the way MSTest runs it: a fresh instance, then the method; its assertion failure surfaces
    /// unchanged.
    /// </summary>
    private static class UnitTests
    {
        private const string Project = "OpaNet.Acceptance.UnitTest";
        private static readonly Lazy<Assembly> Assembly =
            new(() => IsolatedLoadContext.LoadFrom("OpaNet.Acceptance.UnitTest.ScopeGatedSplit", Project, Project));

        public static void Run(string className, string methodName)
        {
            var type = Assembly.Value.GetType($"{Project}.{className}") ?? throw new InvalidOperationException($"{className} is not in {Project}.");
            type.GetCustomAttributes().Should().Contain(a => a.GetType().Name == "TestClassAttribute", "{0} is an MSTest class", className);
            var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
                ?? throw new MissingMethodException(className, methodName);
            method.GetCustomAttributes().Should().Contain(a => a.GetType().Name == "TestMethodAttribute", "{0}.{1} is a gate test", className, methodName);
            var instance = Activator.CreateInstance(type)!;
            try
            {
                if (method.Invoke(instance, null) is Task task)
                {
                    task.GetAwaiter().GetResult();
                }
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }
    }
}
