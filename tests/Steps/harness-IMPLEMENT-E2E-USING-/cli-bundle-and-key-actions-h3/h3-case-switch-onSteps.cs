// -----------------------------------------------------------------------
// <copyright file="h3-case-switch-onSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.cli_bundle_and_key_actions_h3;

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.Rego;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Cli;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;
using Reqnroll;
using RegoDiagnostic = OpaNet.Rego.Diagnostic;
using RegoParser = OpaNet.Rego.Syntax.Parser;

/// <summary>
/// Step definitions for <c>h3-case-switch-on.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "CLI, Bundle and Key
/// Actions H3", Stage 4.4 H3 Case Switch On). The gate scenarios share one run of the real gate per test run: the built
/// <c>OpaNet.Acceptance.MsTest</c> filtered to the active stage-h3 gate cases, then <c>AcceptanceGuardTests</c> and
/// <c>LedgerTests</c>, as child <c>dotnet test --no-build</c> processes with the TRX logger, the journal and
/// <c>OPANET_E2E_FS_ROOT</c> on a watched TempDirFixture under the OS temp directory. The ledger scenarios run the built
/// <c>suiterun</c> over the checkout read-only. The product scenarios call CliApp.Run, the parser and BundleReader
/// in-process, and <c>fs.mutate</c> through the binding loaded by <see cref="AcceptanceBinding"/>. Nothing is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H3CaseSwitchOnSteps
{
    private const string FeatureTitle = "cli_bundle_and_key_actions_h3_h3_case_switch_on";
    private const string Stage3 = "stage-h3";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string GuardTests = "OpaNet.Acceptance.UnitTest.AcceptanceGuardTests";
    private const string LedgerTests = "OpaNet.Acceptance.UnitTest.LedgerTests";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(20);

    private static Lazy<Task<GateRun>> gate = NewGate();

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<(string Args, ProcessRun Run)> suiteruns = [];
    private readonly List<(string Kind, string Name, string Case)> expectedGoldens = [];
    private readonly List<(RegoVersion Version, IReadOnlyList<RegoDiagnostic> Diagnostics)> parses = [];

    private List<LedgerCaseInfo> selected = [];
    private List<(string Case, string Suite, string Stage, string Catalog)> moves = [];
    private GateRun? run;
    private Dictionary<string, string>? treeBefore;

    private string? packageLine;
    private string? lastRule;
    private string? firstError;
    private Dictionary<string, string> files = new(StringComparer.Ordinal);
    private StringConsole? console;
    private int exitCode = -1;

    private Dictionary<string, string>? bundleFiles;
    private Exception? readError;

    private object? acceptanceRun;
    private string? caseName;
    private string? workspace;
    private object? mutated;

    public H3CaseSwitchOnSteps(IReqnrollOutputHelper output) => this.output = output;

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(H3CaseSwitchOnSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterScenario]
    public void Cleanup()
    {
        if (this.caseName is not null)
        {
            this.EndCase();
        }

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

    [Given("the active {string} cases tagged {string} and not {string} that use {string}")]
    public void GivenTheTaggedCasesUsing(string stage, string tag, string absent, string action) =>
        this.Select(stage, c => c.Tags.Contains(tag) && !c.Tags.Contains(absent) && c.Actions.Contains(action));

    [Given("the active {string} cases tagged {string}")]
    public void GivenTheTaggedCases(string stage, string tag) => this.Select(stage, c => c.Tags.Contains(tag));

    [Given("the active {string} cases that use {string}")]
    public void GivenTheCasesUsing(string stage, string action) => this.Select(stage, c => c.Actions.Contains(action));

    [Given("the active {string} cases {string}")]
    public void GivenTheCatalogCases(string stage, string catalogIds)
    {
        var ids = SplitList(catalogIds);
        this.Select(stage, c => ids.Any(c.Tags.Contains));
        this.selected.Should().HaveCount(ids.Count, "each of {0} is one active {1} case", catalogIds, stage);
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
                AssertCapturesMatch(c, step, field);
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
        var unreached = this.selected.SelectMany(c => UnreachedGoldens(c).Select(n => (c.Name, n))).ToHashSet();
        this.output.WriteLine($"{unreached.Count} conditional compare(s) skipped by their row's ifCapture");
        ResolveGoldens(refs.Where(r => !unreached.Contains((r.Case, r.Name))).Select(r => (r.Kind, r.Name, r.Case)), version, this.output);
    }

    // GuardRules.GoldenCompareRefs expands a compare guarded by "ifCapture: expect.value.<kind>" for every row; the
    // rows whose kind differs never run it, so their golden need not exist.
    private static IEnumerable<string> UnreachedGoldens(LedgerCaseInfo c)
    {
        foreach (var step in StepBlocks(c).Where(s => Regex.IsMatch(s, @"(?m)^\s*action: golden\.compare\s*$")))
        {
            var guard = Regex.Match(step, @"(?m)^\s*ifCapture: (.+?)\s*$");
            if (!guard.Success)
            {
                continue;
            }

            var kind = Regex.Match(guard.Groups[1].Value, @"^expect\.value\.(\w+)$");
            var name = Regex.Match(step, @"(?m)^\s*name: \$\{row\.(\w+)\}(\S*)\s*$");
            kind.Success.Should().BeTrue("{0}: a conditional compare is guarded by the row's kind", c.Name);
            name.Success.Should().BeTrue("{0}: a conditional compare names its golden from a row column", c.Name);
            foreach (var row in ExampleRows(c).Where(r => r["kind"] != kind.Groups[1].Value))
            {
                yield return row[name.Groups[1].Value] + name.Groups[2].Value;
            }
        }
    }

    [Given("every {string} row of {string} compares its {string} golden with {string} and its {string} golden with {string}")]
    public void GivenEveryFailingRowComparesStdoutAndStderr(string kind, string catalogIds, string goldenKind, string stdout, string suffix, string stderr)
    {
        foreach (var c in this.SelectedByCatalog(catalogIds))
        {
            var steps = StepBlocks(c);
            var setup = string.Join('\n', steps);
            setup.Should().Contain("query: '{\"${row.kind}\": true}'", "{0}: capture 'expect' says which kind the row is", c.Name);

            var stdoutStep = CompareStep(c, steps, "${row.golden}", stdout, goldenKind);
            stdoutStep.Should().NotContain("ifCapture:", "{0}: every row compares stdout", c.Name);
            var stderrStep = CompareStep(c, steps, "${row.golden}" + suffix, stderr, goldenKind);
            stderrStep.Should().MatchRegex($@"(?m)^\s*ifCapture: expect\.value\.{Regex.Escape(kind)}\s*$", "{0}: only {1} rows compare stderr", c.Name, kind);

            var rows = ExampleRows(c);
            rows.Where(r => r["kind"] == kind).Should().NotBeEmpty("{0} has {1} rows", c.Name, kind);
            foreach (var row in rows)
            {
                this.expectedGoldens.Add((goldenKind, row["golden"], c.Name));
                if (row["kind"] == kind)
                {
                    this.expectedGoldens.Add((goldenKind, row["golden"] + suffix, c.Name));
                }
            }
        }
    }

    [Given("every row of {string} compares its {string} golden with {string}")]
    public void GivenEveryRowComparesCheckStderr(string catalogIds, string goldenKind, string actual)
    {
        foreach (var c in this.SelectedByCatalog(catalogIds))
        {
            var step = CompareStep(c, StepBlocks(c), "${row.set}.json", actual, goldenKind);
            step.Should().NotContain("ifCapture:", "{0}: every row compares check's stderr", c.Name);
            var rows = ExampleRows(c);
            rows.Should().NotBeEmpty();
            this.expectedGoldens.AddRange(rows.Select(r => (goldenKind, r["set"] + ".json", c.Name)));
        }
    }

    [Given("every golden those rows name is embedded and was generated by opa {string}")]
    public void GivenEveryRowGoldenIsEmbedded(string version)
    {
        this.expectedGoldens.Should().NotBeEmpty();
        var refs = GoldenRefs().Select(r => (r.Case, r.Kind, r.Name)).ToHashSet();
        this.expectedGoldens.Where(g => !refs.Contains((g.Case, g.Kind, g.Name))).Should()
            .BeEmpty("GuardRules.GoldenCompareRefs expands each row to the goldens it names");
        ResolveGoldens(this.expectedGoldens, version, this.output);
    }

    // ---------------- the gate ----------------

    [When("the gate runs the active {string} cases, AcceptanceGuardTests and LedgerTests on this leg")]
    public async Task WhenTheGateRuns(string stage)
    {
        stage.Should().Be(Stage3);
        this.run = await gate.Value;
        this.output.WriteLine($"{this.run.MsTest.Command} -> exit {this.run.MsTest.ExitCode}");
        this.output.WriteLine($"{this.run.UnitTest.Command} -> exit {this.run.UnitTest.ExitCode}");
        this.run.MsTest.ExitCode.Should().Be(0, this.run.MsTest.Describe());
        this.run.UnitTest.ExitCode.Should().Be(0, this.run.UnitTest.Describe());
    }

    [Then("the acceptance TRX holds at least one test for each of those cases and every one of them is {string}")]
    public void ThenEachSelectedCasePasses(string outcome)
    {
        var results = Results(this.run!.MsTestTrx);
        foreach (var c in this.selected)
        {
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().NotBeEmpty("the gate runs the active case {0}", c.Name);
            tests.Where(t => t.Outcome != outcome).Select(t => $"{t.Name}: {t.Outcome}: {t.Message}")
                .Should().BeEmpty("every expanded test of {0} is {1}", c.Name, outcome);
        }

        this.output.WriteLine($"{this.selected.Count} case(s), {results.Count(r => this.selected.Any(c => BelongsTo(r.Name, c.Name)))} test(s) {outcome}");
    }

    [Then("every test in the acceptance TRX belongs to an active {string} case")]
    public void ThenEveryTestBelongsToTheStage(string stage)
    {
        var cases = AllCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains("active")).ToList();
        cases.Should().HaveCount(Stage(stage).Owes, "every {0} case is active once the stage is closed", stage);
        var results = Results(this.run!.MsTestTrx);
        results.Where(r => !cases.Any(c => BelongsTo(r.Name, c.Name))).Select(r => r.Name).Should().BeEmpty();
        cases.Where(c => !results.Any(r => BelongsTo(r.Name, c.Name))).Select(c => c.Name)
            .Should().BeEmpty("the gate runs every active {0} case", stage);
    }

    [Then("the gate created at least one workspace under its TempDirFixture root for each expanded test of those cases")]
    public void ThenWorkspacesWereCreated()
    {
        var expanded = this.selected.Sum(c => Results(this.run!.MsTestTrx).Count(r => BelongsTo(r.Name, c.Name)));
        expanded.Should().BePositive();
        this.run!.FsRoot.Should().StartWith(Path.GetFullPath(Path.GetTempPath()), "the workspaces live under the OS temp directory");
        this.output.WriteLine($"{this.run.CreatedWorkspaces.Count} workspace(s) created under {this.run.FsRoot}; {expanded} test(s) of the selected cases");
        this.run.CreatedWorkspaces.Count.Should().BeGreaterThanOrEqualTo(expanded, "fixture.workspace creates each test's workspace under OPANET_E2E_FS_ROOT");
    }

    [Then("no workspace remains under that root afterwards")]
    public void ThenNoWorkspaceRemains() =>
        this.run!.RemainingAfterGate.Should().BeEmpty("case.end deletes every workspace its case registered");

    [Then("every {string} test in the UnitTest TRX is {string}, including {string}")]
    public void ThenEveryUnitTestPasses(string type, string outcome, string method)
    {
        var tests = ResultsWithClass(this.run!.UnitTestTrx).Where(r => r.Class.EndsWith("." + type, StringComparison.Ordinal)).ToList();
        tests.Select(r => r.Name).Should().Contain(method);
        tests.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty();
        this.output.WriteLine($"{tests.Count} {type} test(s) {outcome}");
    }

    [Then("every example row of those cases has one test in the acceptance TRX and it is {string}")]
    public void ThenEveryRowPasses(string outcome)
    {
        var results = Results(this.run!.MsTestTrx);
        foreach (var c in this.selected)
        {
            var rows = ExampleRows(c);
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().HaveCount(rows.Count, "{0} expands to one test per example row", c.Name);
            foreach (var row in rows)
            {
                var key = row.ContainsKey("golden") ? $"golden={row["golden"]}," : $"set={row["set"]},";
                var test = tests.Where(t => t.Name.Contains(key, StringComparison.Ordinal)).Should().ContainSingle("{0} row {1}", c.Name, key).Subject;
                test.Outcome.Should().Be(outcome, "{0}: {1}", test.Name, test.Message);
            }
        }
    }

    // ---------------- guard: no PG-21 step ----------------

    [Given("the checked-out suites under {string}")]
    public void GivenTheSuites(string directory)
    {
        Directory.GetFiles(RepoPath(directory), "*.yml").Should().NotBeEmpty();
        this.selected = AllCases().Where(c => c.Tags.Contains(Stage3) && c.Tags.Contains("active")).ToList();
        this.selected.Should().NotBeEmpty();
    }

    // Scoped to one stage: product stages such as stage-pg-21 legitimately activate signing cases when they close.
    [Then("no active {string} case has a step with action {string} or {string}")]
    public void ThenNoCaseUses(string stage, string first, string second)
    {
        var cases = AllCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains("active")).ToList();
        cases.Should().NotBeEmpty("{0} is closed and its cases are active", stage);
        cases.Where(c => c.Actions.Contains(first) || c.Actions.Contains(second)).Select(c => c.Name)
            .Should().BeEmpty("{0} and {1} are PG-21 stubs no active {2} case may reach", first, second, stage);
        foreach (var c in cases)
        {
            StepBlocks(c).Where(s => Regex.IsMatch(s, $@"(?m)^\s*action: ({Regex.Escape(first)}|{Regex.Escape(second)})\s*$"))
                .Should().BeEmpty("{0} has no {1} or {2} step", c.Name, first, second);
        }
    }

    [Then("no active {string} case has a {string} step with {string}")]
    public void ThenNoCaseUsesWith(string stage, string action, string parameter)
    {
        var steps = AllCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains("active") && c.Actions.Contains(action))
            .SelectMany(c => StepBlocks(c).Where(s => Regex.IsMatch(s, $@"(?m)^\s*action: {Regex.Escape(action)}\s*$")).Select(s => (c.Name, Step: s)))
            .ToList();
        this.output.WriteLine($"{steps.Count} {action} step(s) in active {stage} cases");
        steps.Should().NotBeEmpty("active {0} cases read bundles", stage);
        steps.Where(s => Regex.IsMatch(s.Step, $@"(?m)^\s*{Regex.Escape(parameter)}:")).Select(s => s.Name)
            .Should().BeEmpty("{0} with {1} is PG-21's signature verification", action, parameter);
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

    [Then("{string} in {string} carries {string} and {string} and not {string}")]
    public void ThenCaseCarries(string name, string suite, string stage, string tag, string absent)
    {
        var c = AllCases().Where(x => x.File == suite && x.Name == name).Should().ContainSingle("{0} declares {1}", suite, name).Subject;
        c.Tags.Should().Contain([stage, tag]).And.NotContain(absent);
    }

    [Then("{string} lists {string} and {string} in its cases and owes {int}")]
    public void ThenStageListsBothAndOwes(string stage, string first, string second, int owes)
    {
        Stage(stage).Cases.Should().Contain([first, second]);
        Stage(stage).Owes.Should().Be(owes);
    }

    [Then("{string} lists {string} in its cases and owes {int}")]
    public void ThenStageListsAndOwes(string stage, string catalogId, int owes)
    {
        Stage(stage).Cases.Should().Contain(catalogId);
        Stage(stage).Owes.Should().Be(owes);
    }

    [Then("{string} is closed with a closedIn matching {string} and owes {int}")]
    public void ThenStageIsClosed(string stage, string pattern, int owes)
    {
        var entry = Stage(stage);
        entry.IsClosed.Should().BeTrue();
        entry.ClosedIn.Should().MatchRegex(pattern);
        entry.Owes.Should().Be(owes);
    }

    [Then("these cases carry their product stage and {string} and not {string}:")]
    public void ThenTheseCasesCarry(string tag, string absent, Table table)
    {
        this.moves = table.Rows.Select(r => (r["case"], r["suite"], r["stage"], r["catalog"])).ToList();
        this.moves.Should().HaveCount(5, "D-36 moves five cases");
        var all = AllCases();
        foreach (var (name, suite, stage, catalog) in this.moves)
        {
            var c = all.Where(x => x.File == suite && x.Name == name).Should().ContainSingle("{0} declares {1}", suite, name).Subject;
            c.Tags.Should().Contain([catalog, stage, tag]).And.NotContain(absent);
            Stage(stage).Cases.Should().Contain(catalog);
        }
    }

    [Then("each of {string} owes the number of cases tagged with it")]
    public void ThenEachStageOwesItsTagCount(string stages)
    {
        var all = AllCases();
        foreach (var id in SplitList(stages))
        {
            Stage(id).Owes.Should().Be(all.Count(c => c.Tags.Contains(id)), "{0} owes its tag count", id);
        }
    }

    [Then("section 7.1 of {string} lists each of those moves from {string} and agrees with the ledger's {string} and product counts")]
    public void ThenSection71Agrees(string document, string from, string stage)
    {
        var text = File.ReadAllText(RepoPath(document)).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = text.IndexOf("\n### 7.1 ", StringComparison.Ordinal);
        var end = text.IndexOf("\n### 7.2 ", StringComparison.Ordinal);
        start.Should().BePositive();
        end.Should().BeGreaterThan(start);
        var section = text[start..end];
        var lines = section.Split('\n');

        static string[] Cells(string line) => line.Trim().Trim('|').Split('|').Select(c => c.Trim().Trim('*')).ToArray();
        var header = Cells(lines.First(l => l.StartsWith("| Suite |", StringComparison.Ordinal)));
        var h = Array.IndexOf(header, from);
        var p = Array.IndexOf(header, "Product stages");
        h.Should().BePositive();
        p.Should().BePositive();

        var all = AllCases();
        var productStages = all.SelectMany(c => c.Tags).Where(t => t.StartsWith("stage-pg-", StringComparison.Ordinal)).Distinct().ToList();
        foreach (var line in lines.Where(l => l.StartsWith("| [", StringComparison.Ordinal)))
        {
            var cells = Cells(line);
            var suite = Regex.Match(cells[0], @"^\[(?<s>[^\]]+)\]").Groups["s"].Value + ".yml";
            int.Parse(cells[h], System.Globalization.CultureInfo.InvariantCulture).Should()
                .Be(all.Count(c => c.File == suite && c.Tags.Contains(stage)), "7.1 {0} {1}", suite, from);
            int.Parse(cells[p], System.Globalization.CultureInfo.InvariantCulture).Should()
                .Be(all.Count(c => c.File == suite && c.Tags.Any(productStages.Contains)), "7.1 {0} product stages", suite);
        }

        var total = Cells(lines.Single(l => l.StartsWith("| **Total**", StringComparison.Ordinal)));
        int.Parse(total[h], System.Globalization.CultureInfo.InvariantCulture).Should().Be(Stage(stage).Owes);
        int.Parse(total[p], System.Globalization.CultureInfo.InvariantCulture).Should().Be(productStages.Sum(id => Stage(id).Owes));

        this.moves.Should().NotBeEmpty();
        foreach (var (_, suite, productStage, catalog) in this.moves)
        {
            var row = $"| {catalog} ({suite[..2]}) | {from} | PG-{productStage["stage-pg-".Length..]} |";
            section.Should().Contain(row, "7.1 records the D-36 move of {0}", catalog);
        }
    }

    [Then("no suiterun run changed a file under {string}")]
    public void ThenNothingChanged(string _)
    {
        this.suiteruns.Should().NotBeEmpty();
        HashLedgerTree().Should().Equal(this.treeBefore!, "a ledger check writes nothing");
    }

    // ---------------- in-process: parser and CLI ----------------

    [Given("an in-memory source {string} followed by {string} at row {int}")]
    public void GivenASource(string package, string rule, int row)
    {
        this.packageLine = package;
        this.lastRule = rule;
        this.Source(rule).Split('\n')[row - 1].Should().Be(rule);
    }

    [When("the parser parses it at V1 and at V2")]
    public void WhenTheParserParses() => this.ParseRule(null);

    [When("the rule is {string} and the parser parses it at V1 and at V2")]
    public void WhenTheRuleIsParsed(string rule) => this.ParseRule(rule);

    [Then("each baseline reports exactly one {string} {string} at row {int}, col {int}")]
    public void ThenEachBaselineReportsOne(string code, string message, int row, int col)
    {
        this.parses.Should().HaveCount(2);
        foreach (var (version, diagnostics) in this.parses)
        {
            var d = diagnostics.Should().ContainSingle("{0}", version).Subject;
            AssertDiagnostic(d, code, message, row, col);
        }

        this.firstError = message;
    }

    [Then("each baseline reports {string} as the second error at row {int}, col {int}")]
    public void ThenEachBaselineReportsSecond(string message, int row, int col)
    {
        foreach (var (version, diagnostics) in this.parses)
        {
            diagnostics.Should().HaveCount(2, "{0}", version);
            AssertDiagnostic(diagnostics[0], DiagnosticCodes.ParseError, this.firstError!, row, col);
            AssertDiagnostic(diagnostics[1], DiagnosticCodes.ParseError, message, row, col);
        }
    }

    [Then("each baseline reports no diagnostic")]
    public void ThenNoDiagnostic()
    {
        this.parses.Should().HaveCount(2);
        this.parses.SelectMany(p => p.Diagnostics).Should().BeEmpty();
    }

    [When("CliApp.Run runs {string} over the rule {string} in an in-memory file view")]
    public void WhenCliRunsOverTheRule(string args, string rule)
    {
        this.files = new(StringComparer.Ordinal) { ["p.rego"] = this.Source(rule) };
        this.RunCli(args);
    }

    [Given("a zero-byte {string} in an in-memory file view")]
    public void GivenAZeroByteFile(string name) => this.files = new(StringComparer.Ordinal) { [name] = string.Empty };

    [Given("the files {string} holding {string} and {string} in an in-memory file view")]
    public void GivenTheFiles(string name, string first, string second) =>
        this.files = new(StringComparer.Ordinal) { [name] = $"{first}\n\n{second}\n" };

    [Given("the files {string} holding {string} and {string} and {string} in an in-memory file view")]
    public void GivenTheThreePartFile(string name, string first, string second, string third) =>
        this.files = new(StringComparer.Ordinal) { [name] = $"{first}\n\n{second}\n\n{third}\n" };

    [When("CliApp.Run runs {string}")]
    public void WhenCliRuns(string args) => this.RunCli(args);

    [Then("the exit code is {int} and stdout is empty")]
    public void ThenTheExitCode(int code)
    {
        this.exitCode.Should().Be(code, this.console!.StdErr);
        this.console.StdOut.Should().BeEmpty();
    }

    [Then("stderr starts with {string} and contains {string}")]
    public void ThenStderrStartsWith(string prefix, string text) =>
        this.console!.StdErr.Should().StartWith(prefix).And.Contain(text);

    [Then("stderr is an errors JSON whose error has no {string}")]
    public void ThenNoErrorHas(string property)
    {
        var errors = this.Errors();
        errors.Should().NotBeEmpty();
        errors.Where(e => e.TryGetProperty(property, out _)).Should().BeEmpty("no error has '{0}'", property);
    }

    [Then("stderr is an errors JSON with one {string} at row {int}, col {int} whose details line is {string} at idx {int}")]
    public void ThenOneErrorWithDetails(string code, int row, int col, string line, int idx)
    {
        var error = this.Errors().Should().ContainSingle().Subject;
        error.GetProperty("code").GetString().Should().Be(code);
        error.GetProperty("location").GetProperty("row").GetInt32().Should().Be(row);
        error.GetProperty("location").GetProperty("col").GetInt32().Should().Be(col);
        error.GetProperty("details").GetProperty("line").GetString().Should().Be(line);
        error.GetProperty("details").GetProperty("idx").GetInt32().Should().Be(idx);
    }

    [Then("stderr contains {string} and no raw {string}")]
    public void ThenStderrEscapes(string escaped, string raw)
    {
        escaped.Should().Be(@"-\u003e", "the step names the six characters Go's encoder writes");
        this.exitCode.Should().Be(ExitCodes.Error);
        this.console!.StdErr.Should().Contain("rego_recursion_error").And.Contain(escaped).And.NotContain(raw);
    }

    // ---------------- in-process: BundleReader ----------------

    [Given("an in-memory bundle whose {string} is FUZ-005's 10-level alias bomb from {string}")]
    public void GivenTheAliasBomb(string path, string suite)
    {
        var yaml = new StringBuilder("a: &a [x, x, x, x, x, x, x, x, x, x]\n");
        for (var level = 'b'; level <= 'j'; level++)
        {
            yaml.Append($"{level}: &{level} [{string.Join(", ", Enumerable.Repeat($"*{(char)(level - 1)}", 10))}]\n");
        }

        var fuz005 = AllCases().Where(c => c.File == suite && c.Tags.Contains("FUZ-005")).Should().ContainSingle().Subject;
        var block = string.Join('\n', CaseBlock(fuz005));
        foreach (var line in yaml.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            block.Should().Contain(line, "the bomb is FUZ-005's row");
        }

        this.bundleFiles = new(StringComparer.Ordinal) { ["x/x.rego"] = "package x\n\nok := true\n", [path] = yaml.ToString() };
    }

    [When("BundleReader reads it under a {int}-second test timeout")]
    public async Task WhenBundleReaderReads(int seconds)
    {
        var read = Task.Run(() => BundleReader.Read(new InMemoryBundleSource(this.bundleFiles!)));
        try
        {
            await read.WaitAsync(TimeSpan.FromSeconds(seconds));
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"BundleReader.Read did not fail within {seconds} s.");
        }
        catch (Exception e)
        {
            this.readError = e;
        }
    }

    [Then("it throws RegoBundleException with code {string} and a message naming {string}")]
    public void ThenItThrows(string code, string text)
    {
        var error = this.readError.Should().BeOfType<RegoBundleException>().Subject;
        error.Code.Should().Be(code).And.Be(RegoBundleException.InvalidBundleCode);
        error.Message.Should().Contain("y/data.yaml").And.Contain(text);
    }

    [Then("an alias-free {int}-element sequence loads")]
    public void ThenTheLargeSequenceLoads(int count)
    {
        var yaml = "s: [" + string.Join(", ", Enumerable.Range(0, count)) + "]\n";
        var data = BundleReader.Read(new InMemoryBundleSource([new KeyValuePair<string, string>("data.yaml", yaml)])).Data;
        ((RegoArray)data.Get("s")!).Count.Should().Be(count);
    }

    [Then("an anchor aliased three times loads as {string}")]
    public void ThenTheAnchorLoads(string json)
    {
        var source = new InMemoryBundleSource([new KeyValuePair<string, string>("data.yaml", "a: &a [1, 2, 3]\nb: [*a, *a, *a]\n")]);
        RegoJson.ToJsonString(BundleReader.Read(source).Data).Should().Be(json);
    }

    // ---------------- local-fs: fs.mutate symlink ----------------

    [Given("a case workspace under a TempDirFixture holding {string} and no {string} folder")]
    public void GivenAWorkspace(string file, string folder)
    {
        var root = this.Own(new TempDirFixture());
        var variable = AcceptanceBinding.FsRootVariable;
        this.acceptanceRun = AcceptanceBinding.StartRun(n => n == variable ? root.Path : null);
        this.caseName = "h3-switch-on-symlink";
        AcceptanceBinding.Handler("case.begin", AcceptanceBinding.FakeRequest("case.begin", string.Empty, this.acceptanceRun, this.caseName));
        this.workspace = (string)AcceptanceBinding.Call(this.Step("fixture.workspace", string.Empty), "Text", "path")!;
        Path.GetFullPath(this.workspace).Should().StartWith(Path.GetFullPath(root.Path));
        Path.GetFullPath(root.Path).Should().StartWith(Path.GetFullPath(Path.GetTempPath()));
        this.Step("fixture.writeFiles", $"files: {{ {file}: kept }}");
        File.ReadAllText(Path.Combine(this.workspace, file)).Should().Be("kept");
        Directory.Exists(Path.Combine(this.workspace, folder)).Should().BeFalse();
    }

    [When("fs.mutate runs op {string} at {string} with target {string}")]
    public void WhenFsMutateRuns(string op, string path, string target) =>
        this.mutated = AcceptanceBinding.CallStatic(
            "OpaNet.Acceptance.OpaNetActions",
            "FileSystemMutate",
            AcceptanceBinding.FakeRequest("fs.mutate", $"path: {path}\nop: {op}\ntarget: {target}", this.acceptanceRun!, this.caseName!))!;

    [Then("it returns ok true and {string} is a link")]
    public void ThenItIsALink(string path)
    {
        AcceptanceBinding.Call(this.mutated!, "Value", "ok").Should().Be(true);
        var link = new DirectoryInfo(Path.Combine(this.workspace!, path));
        link.Attributes.Should().HaveFlag(FileAttributes.ReparsePoint, "a symlink, or a junction on Windows without symlink privilege");
        link.LinkTarget.Should().NotBeNull();
    }

    [Then("{string} still holds only {string}")]
    public void ThenTheFolderHoldsOnly(string folder, string file) =>
        Directory.EnumerateFileSystemEntries(Path.Combine(this.workspace!, folder)).Select(Path.GetFileName).Should().Equal(file);

    [Then("case.end deletes the workspace without following the link")]
    public void ThenCaseEndDeletes()
    {
        var ended = this.EndCase();
        ((IEnumerable)AcceptanceBinding.Call(ended, "Value", "leaks")!).Cast<object?>().Should().BeEmpty();
        Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the workspace without following the link");
    }

    // ---------------- helpers ----------------

    private static Lazy<Task<GateRun>> NewGate() => new(RunGateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    // The gate on this leg, narrowed to stage-h3: MsTest filtered to the active stage-h3 gate cases (a positive TestCategory
    // filter replaces the project's default), then AcceptanceGuardTests and LedgerTests (ANDed with TestCategory!=ci-only).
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

            var created = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
            ProcessRun msTest;
            using (var watcher = new FileSystemWatcher(fsRoot) { NotifyFilter = NotifyFilters.DirectoryName, InternalBufferSize = 64 * 1024 })
            {
                watcher.Created += (_, e) => created.TryAdd(e.FullPath, true);
                watcher.EnableRaisingEvents = true;
                var info = TestStartInfo(RepoPath($"{BindingsDirectory}/{MsTestProject}/{MsTestProject}.csproj"), MsTestProject, results,
                    $"TestCategory=active&TestCategory=gate&TestCategory={Stage3}");
                info.Environment[JournalVariable] = journal;
                info.Environment[AcceptanceBinding.FsRootVariable] = fsRoot;
                msTest = await RunAsync(info, ProcessTimeout);
            }

            var remaining = Directory.EnumerateFileSystemEntries(fsRoot).ToList();

            var unitInfo = TestStartInfo(RepoPath($"{BindingsDirectory}/{UnitTestProject}/{UnitTestProject}.csproj"), UnitTestProject, results,
                $"FullyQualifiedName~{GuardTests}.|FullyQualifiedName~{LedgerTests}.");
            unitInfo.Environment[JournalVariable] = journal;
            var unitTest = await RunAsync(unitInfo, ProcessTimeout);

            return new GateRun(root, fsRoot, msTest, unitTest, FindTrx(results, $"{MsTestProject}.dll"), FindTrx(results, $"{UnitTestProject}.dll"),
                created.Keys.ToList(), remaining);
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    private static void AssertCapturesMatch(LedgerCaseInfo c, string step, string field)
    {
        var capture = Regex.Match(step, @"^\s*captureAs: (?<name>\S+)\s*$", RegexOptions.Multiline);
        capture.Success.Should().BeTrue("{0}: every compare step names its capture:\n{1}", c.Name, step);
        step.Should().MatchRegex(
            $@"- var: {Regex.Escape(capture.Groups["name"].Value)}\.{Regex.Escape(field)}\r?\n\s+(isTrue: true|equals: true)",
            "{0}: a passing test proves the compare only if the step asserts {1} is true", c.Name, field);
    }

    // The golden.compare step of the case naming `name` and comparing `actual`, asserting its match.
    private static string CompareStep(LedgerCaseInfo c, List<string> steps, string name, string actual, string kind)
    {
        var step = steps.Where(s => Regex.IsMatch(s, @"(?m)^\s*action: golden\.compare\s*$") &&
                                    Regex.IsMatch(s, $@"(?m)^\s*name: {Regex.Escape(name)}\s*$")).Should()
            .ContainSingle("{0} compares the golden {1}", c.Name, name).Subject;
        step.Should().MatchRegex($@"(?m)^\s*actual: {Regex.Escape(actual)}\s*$").And.MatchRegex($@"(?m)^\s*kind: {Regex.Escape(kind)}\s*$");
        AssertCapturesMatch(c, step, "match");
        return step;
    }

    private static void ResolveGoldens(IEnumerable<(string Kind, string Name, string Case)> goldens, string version, IReqnrollOutputHelper output)
    {
        var sets = new Dictionary<string, GoldenSet>(StringComparer.Ordinal);
        var count = 0;
        foreach (var (kind, name, caseName) in goldens)
        {
            if (!sets.TryGetValue(kind, out var set))
            {
                set = sets[kind] = GoldenSet.Load(typeof(H3CaseSwitchOnSteps).Assembly, kind);
                set.Sidecar.Opa.Should().Be(version, "the {0} goldens come from opa {1}", kind, version);
                set.FindProblems().Should().BeEmpty("the {0} goldens are fresh", kind);
            }

            set.TryResolve(name, out _).Should().BeTrue("{0}: the {1} golden '{2}' is embedded", caseName, kind, name);
            count++;
        }

        output.WriteLine($"{count} golden reference(s) of kinds {string.Join(", ", sets.Keys.Order(StringComparer.Ordinal))} resolve");
    }

    private static void AssertDiagnostic(RegoDiagnostic d, string code, string message, int row, int col)
    {
        d.Code.Should().Be(code);
        d.Severity.Should().Be(DiagnosticSeverity.Error);
        d.Message.Should().Be(message);
        d.Location.Should().NotBeNull();
        (d.Location!.Row, d.Location.Col).Should().Be((row, col));
    }

    private void Select(string stage, Func<LedgerCaseInfo, bool> predicate)
    {
        Stage(stage).IsClosed.Should().BeTrue("{0} is closed, so its cases are active", stage);
        this.selected = AllCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains("active") && predicate(c)).ToList();
        this.selected.Should().NotBeEmpty();
        this.output.WriteLine($"{this.selected.Count} case(s): {string.Join(", ", this.selected.Select(c => c.Name))}");
    }

    private List<LedgerCaseInfo> SelectedByCatalog(string catalogIds)
    {
        var ids = SplitList(catalogIds);
        var cases = this.selected.Where(c => ids.Any(c.Tags.Contains)).ToList();
        cases.Should().HaveCount(ids.Count);
        return cases;
    }

    private string Source(string rule) => $"{this.packageLine ?? "package p"}\n\n{rule}\n";

    private void ParseRule(string? rule)
    {
        this.lastRule = rule ?? this.lastRule;
        var source = this.Source(this.lastRule!);
        this.parses.Clear();
        foreach (var version in new[] { RegoVersion.V1, RegoVersion.V2 })
        {
            var tree = RegoParser.Instance.Parse(SourceText.From(source), new ParserOptions(version));
            tree.ToFullString().Should().Be(source, "the tree is lossless");
            this.parses.Add((version, tree.Diagnostics.ToList()));
        }
    }

    private void RunCli(string args)
    {
        this.console = new StringConsole();
        this.exitCode = CliApp.Run(args.Split(' ', StringSplitOptions.RemoveEmptyEntries), new CliRunContext(this.console, new InMemoryFileSystemView(this.files)));
        this.output.WriteLine($"exit {this.exitCode}\nstdout: {this.console.StdOut}\nstderr: {this.console.StdErr}");
    }

    private List<JsonElement> Errors()
    {
        using var report = JsonDocument.Parse(this.console!.StdErr);
        return report.RootElement.GetProperty("errors").EnumerateArray().Select(e => e.Clone()).ToList();
    }

    private object Step(string action, string yaml) =>
        AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.acceptanceRun!, this.caseName!))!;

    private object EndCase()
    {
        var name = this.caseName!;
        this.caseName = null;
        return AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.acceptanceRun!, name))!;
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

    // The case's block in its suite file, split before each "      - " item (example rows, setup and steps).
    private static List<string> CaseBlock(LedgerCaseInfo c)
    {
        var text = File.ReadAllText(RepoPath($"tests/bdd/suites/{c.File}")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = text.IndexOf($"\n  - name: {c.Name}\n", StringComparison.Ordinal);
        start.Should().BePositive("{0} declares {1}", c.File, c.Name);
        var end = text.IndexOf("\n  - name: ", start + 1, StringComparison.Ordinal);
        return Regex.Split(text[start..(end < 0 ? text.Length : end)], @"\n(?=      - )").ToList();
    }

    // The setup and step items of a case.
    private static List<string> StepBlocks(LedgerCaseInfo c)
    {
        var block = string.Join('\n', CaseBlock(c));
        var steps = Regex.Match(block, @"\n    (setup|steps):\n");
        steps.Success.Should().BeTrue("{0} has steps", c.Name);
        return Regex.Split(block[steps.Index..], @"\n(?=      - )").Skip(1).ToList();
    }

    // The case's example rows as flat key/value maps of their scalar keys.
    private static List<Dictionary<string, string>> ExampleRows(LedgerCaseInfo c)
    {
        var block = string.Join('\n', CaseBlock(c));
        var examples = Regex.Match(block, @"\n    examples:\n(?<rows>.*?)\n    (setup|steps):\n", RegexOptions.Singleline);
        examples.Success.Should().BeTrue("{0} has examples", c.Name);
        return Regex.Split(examples.Groups["rows"].Value, @"(?m)^      - ").Where(r => r.Trim().Length > 0)
            .Select(r => Regex.Matches(r, @"(?m)^(?:        )?(?<k>\w+): (?<v>.*)$")
                .ToDictionary(m => m.Groups["k"].Value, m => m.Groups["v"].Value.Trim(), StringComparer.Ordinal))
            .ToList();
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

    // --no-build: built in this configuration by this project's build-order references.
    private static ProcessStartInfo TestStartInfo(string projectFile, string trxName, string results, string filter)
    {
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in new[]
                 {
                     "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
                     "--logger", $"trx;LogFileName={trxName}.trx", "--results-directory", results, "-nodeReuse:false", "--filter", filter,
                 })
        {
            info.ArgumentList.Add(arg);
        }

        // OpaNetRunE2E as an environment variable would become an MSBuild property of every child (D-28 (8) (c)).
        foreach (var name in info.Environment.Keys.Where(key =>
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase) || key.Equals("OpaNetRunE2E", StringComparison.OrdinalIgnoreCase)).ToList())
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

    private sealed record GateRun(
        TempDirFixture Root,
        string FsRoot,
        ProcessRun MsTest,
        ProcessRun UnitTest,
        XDocument MsTestTrx,
        XDocument UnitTestTrx,
        List<string> CreatedWorkspaces,
        List<string> RemainingAfterGate);

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }
}
