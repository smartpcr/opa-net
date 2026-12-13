// -----------------------------------------------------------------------
// <copyright file="missing-goldens-and-vendored-testdataSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Conformance;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>missing-goldens-and-vendored-testdata.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Corpus and Golden Actions H2", Stage 3.4 Missing Goldens and Vendored Testdata). The goldens, compile cases, scheduler
/// testdata and harness baselines are the embedded resources of this assembly and of <c>OpaNet.Conformance(.Core)</c>.
/// <c>CompileDriver</c>, <c>GoldenDriver</c> and <c>LedgerTests</c> run in-process from <c>OpaNet.Acceptance.UnitTest</c>'s
/// output folder through <see cref="AcceptanceBinding"/>; <c>CliGoldenTests</c>' parsing and replay helpers run from
/// <c>OpaNet.Cli.Tests</c>' output folder. <c>StaleGoldenTests</c>, <c>OpaNet.Acceptance.UnitTest</c> and
/// <c>CliGoldenTests</c> also run as child <c>dotnet test --no-build</c> processes (built in this configuration by this
/// project's references) whose TRX lands in a <see cref="TempDirFixture"/>, and the regen-goldens Pester file runs in a
/// child pwsh. No opa binary, docker or network is used.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed partial class MissingGoldensAndVendoredTestdataSteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_missing_goldens_and_vendored_testdata";
    private const string FeatureDirectory = "tests/Features/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2";
    private const string HandoverFile = "docs/stories/harness-IMPLEMENT-E2E-USING/evidence/stage-3.4-handover.md";
    private const string StageMergeSubject = "Missing Goldens and Vendored Testdata (#161)";
    private const string Cmp020Golden = "missing-template-strings-and-future-keywords.json";
    private const string Cmp020Message = "template strings are not supported by current capabilities";
    private const string Cmp020Source = "package t\n\nimport future.keywords.in\n\nmsg := $\"x\"\n";
    private const string PendingFile = "tests/OpaNet.Cli.Tests/cli-golden-pending.json";
    private const string SyntaxTestsProject = "tests/OpaNet.Syntax.Tests/OpaNet.Syntax.Tests.csproj";
    private const string UnitTestProject = "tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest/OpaNet.Acceptance.UnitTest.csproj";
    private const string CliTestsProject = "tests/OpaNet.Cli.Tests/OpaNet.Cli.Tests.csproj";
    private const string CliGoldenTestsType = "OpaNet.Rego.Cli.Tests.CliGoldenTests";
    private const string LedgerTestsType = "OpaNet.Acceptance.UnitTest.LedgerTests";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string PesterTestFile = "scripts/tests/regen-goldens.Tests.ps1";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(1);
    private static readonly string[] AlwaysUnset = ["OPANET_CAPTURE_BASELINES", "OPANET_ACCEPTANCE_JOURNAL", "OPANET_ACCEPTANCE_PROCESS"];
    private static readonly ConcurrentDictionary<string, Lazy<Task<TrxRun>>> Runs = new(StringComparer.Ordinal);
    private static readonly Lazy<Assembly> CliTests = new(LoadCliTests);
    private static readonly object RunFixtureLock = new();
    private static TempDirFixture? runFixture;

    private readonly ScenarioContext scenarioContext;
    private readonly IReqnrollOutputHelper output;
    private readonly List<string> executedSteps = [];

    private List<string> kinds = [];
    private Dictionary<string, GoldenSet> sets = new(StringComparer.Ordinal);
    private Dictionary<string, IReadOnlyList<string>> problems = new(StringComparer.Ordinal);
    private TrxRun? run;
    private PesterRun? pester;
    private Exception? failure;
    private List<object> goldenRefs = [];

    private IReadOnlyList<ConformanceCase> scheduler = [];
    private IReadOnlyList<ConformanceCase> compileCases = [];

    private GoldenSet? capabilities;
    private JsonNode? golden;

    private JsonNode? report;
    private object? comparison;

    private List<ConformanceCase> cases = [];
    private Dictionary<string, ConformanceOutcome> outcomes = new(StringComparer.Ordinal);
    private Dictionary<string, ConformanceActual> actuals = new(StringComparer.Ordinal);

    private Exception? compareOutcomes;
    private Exception? compareApi;

    private (int ExitCode, string Output) git;

    private string evidence = string.Empty;
    private string[] mergeChanges = [];
    private Dictionary<string, int> pendingCounts = new(StringComparer.Ordinal);
    private string stageMerge = string.Empty;

    public MissingGoldensAndVendoredTestdataSteps(ScenarioContext scenarioContext, IReqnrollOutputHelper output)
    {
        this.scenarioContext = scenarioContext;
        this.output = output;
    }

    [AfterStep]
    public void RecordStep()
    {
        var step = this.scenarioContext.StepContext;
        this.executedSteps.Add(step.Status == ScenarioExecutionStatus.OK ? step.StepInfo.Text : $"{step.StepInfo.Text} -> {step.Status}");
    }

    [AfterScenario]
    public void CheckTrace()
    {
        // A scenario passes only when every step of the feature ran, in order, and ended done: an unbound, pending or
        // skipped step cannot let it through.
        if (this.scenarioContext.TestError is null)
        {
            this.scenarioContext.ScenarioExecutionStatus.Should().Be(ScenarioExecutionStatus.OK);
            this.executedSteps.Should().Equal(FeatureSteps(this.scenarioContext.ScenarioInfo.Title), "the trace names every feature step in order, each done");
        }
    }

    // ---------------- Scenario: New goldens are fresh ----------------

    [Given(@"^the committed goldens and sidecars of the kinds (.+)$")]
    public void GivenTheGoldenKinds(string list)
    {
        this.kinds = List(list);
        this.kinds.Should().Equal("parse", "fmt", "eval", "cli", "capabilities", "check");
        foreach (var kind in this.kinds)
        {
            File.Exists(RepoPath($"testdata/opa-1.23.0/goldens/{kind}.meta.json")).Should().BeTrue("the {0} sidecar is committed", kind);
            var set = this.sets[kind] = GoldenSet.Load(typeof(MissingGoldensAndVendoredTestdataSteps).Assembly, kind);
            set.Goldens.Should().NotBeEmpty("the {0} goldens are embedded", kind);
        }
    }

    [When(@"^StaleGoldenTests runs on the gate$")]
    public async Task WhenStaleGoldenTestsRuns()
    {
        this.run = await this.RunAsync(SyntaxTestsProject, "FullyQualifiedName~StaleGoldenTests");
        foreach (var kind in this.kinds)
        {
            this.problems[kind] = this.sets[kind].FindProblems();
        }
    }

    [Then(@"^every sidecar hash matches its input and 0 goldens are stale$")]
    public void ThenNoGoldenIsStale()
    {
        foreach (var kind in this.kinds)
        {
            this.problems[kind].Should().BeEmpty("every {0} sidecar hash matches its embedded input", kind);
        }

        this.run!.ExitCode.Should().Be(0, this.run.Describe());
        this.run.Counter("failed").Should().Be(0, this.run.Describe());
        var rows = this.run.Rows("CommittedGoldens_MatchTheirInputs");
        rows.Should().HaveCount(this.kinds.Count, "StaleGoldenTests has one row per kind.\n{0}", this.run.Describe());
        foreach (var kind in this.kinds)
        {
            rows.Should().ContainSingle(r => Regex.IsMatch(r.TestName, $@"\b{kind}\b"), "the {0} row ran", kind)
                .Which.Outcome.Should().Be("Passed", "the {0} goldens are not stale", kind);
        }
    }

    [Then(@"^every sidecar records opa 1\.23\.0$")]
    public void ThenEverySidecarRecordsOpa()
    {
        foreach (var kind in this.kinds)
        {
            this.sets[kind].Sidecar.Opa.Should().Be("1.23.0", "the {0} goldens come from opa 1.23.0", kind);
            this.sets[kind].Sidecar.Kind.Should().Be(kind);
        }
    }

    // ---------------- Scenario: Regeneration refuses the wrong opa ----------------

    [Given(@"^a fake opa script under TestDrive: that prints version 1\.22\.0$")]
    public void GivenAFakeOpa()
    {
        var tests = File.ReadAllText(RepoPath(PesterTestFile));
        tests.Should().Contain("It 'refuses opa <version> with -Kind cli and writes no file' -ForEach @(@{ Version = '1.22.0' }");
        tests.Should().Contain("$opa = New-FakeOpa -Version $Version");
        tests.Should().MatchRegex(@"function New-FakeOpa[\s\S]*\$TestDrive", "the fake opa is written under TestDrive:");
        tests.Should().Contain("Get-TreeSnapshot $testData | Should -Be $before", "the test proves no file was written");
    }

    [When(@"^the Pester test runs regen-goldens\.ps1 -Opa <fake> -Kind cli$")]
    public async Task WhenPesterRuns()
    {
        var directory = RunDirectory();
        var results = Path.Combine(directory, "pester.json");
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            Import-Module Pester -MinimumVersion 5.0
            $configuration = New-PesterConfiguration
            $configuration.Run.Path = @('{{Quote(RepoPath(PesterTestFile))}}')
            $configuration.Run.PassThru = $true
            $configuration.Filter.FullName = @('*refuses opa*with -Kind cli*')
            $configuration.Output.Verbosity = 'Detailed'
            $result = Invoke-Pester -Configuration $configuration
            @($result.Tests | Where-Object { $_.Result -ne 'NotRun' } | ForEach-Object { [ordered]@{ name = $_.ExpandedName; result = [string] $_.Result } }) |
                ConvertTo-Json -AsArray | Set-Content -LiteralPath '{{Quote(results)}}' -Encoding utf8
            exit $result.FailedCount
            """;
        var scriptPath = Path.Combine(directory, "run.ps1");
        await File.WriteAllTextAsync(scriptPath, script, new UTF8Encoding(false));

        var info = NewStartInfo(FindOnPath("pwsh") ?? throw new InvalidOperationException("pwsh with Pester 5 is required (it ships on the GitHub-hosted images); no skip."));
        info.WorkingDirectory = directory;
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath })
        {
            info.ArgumentList.Add(arg);
        }

        CleanEnvironment(info);
        var (exitCode, console) = await RunProcessAsync(info, RunTimeout);
        this.output.WriteLine(Tail(console));
        File.Exists(results).Should().BeTrue("the Pester run records its results.\n{0}", Tail(console));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(results));
        this.pester = new PesterRun(
            exitCode,
            console,
            document.RootElement.EnumerateArray().Select(t => (t.GetProperty("name").GetString()!, t.GetProperty("result").GetString()!)).ToList());
    }

    [Then(@"^it exits non-zero without writing any file$")]
    public void ThenTheRegenerationIsRefused()
    {
        var pesterRun = this.pester!;
        pesterRun.ExitCode.Should().Be(0, "no Pester test failed.\n{0}", Tail(pesterRun.Console));
        pesterRun.Tests.Should().ContainSingle(t => t.Name == "refuses opa 1.22.0 with -Kind cli and writes no file", Tail(pesterRun.Console))
            .Which.Result.Should().Be("Passed", "regen-goldens.ps1 exited non-zero and the TestDrive: testdata tree is unchanged, with no goldens/ folder");
        pesterRun.Tests.Should().OnlyContain(t => t.Result == "Passed");
    }

    // ---------------- Scenario: Every golden named by an H2 case exists ----------------

    [Given(@"^the checked-out suites under tests/bdd/suites$")]
    public void GivenTheSuites() =>
        Directory.GetFiles(RepoPath("tests/bdd/suites"), "*.yml").Should().Contain(p => File.ReadAllText(p).Contains("stage-h2", StringComparison.Ordinal));

    [When(@"^a LedgerTests rule collects the golden\.compare names of the stage-h2 cases$")]
    public void WhenTheLedgerRuleRuns()
    {
        this.failure = RunTestMethod(LedgerTestsType, "StageH2GoldenCompareNames_ResolveInTheEmbeddedGoldenSet");

        // The same collection, made here with the rule's own GuardRules.GoldenCompareRefs over every checked-out suite.
        var refs = AcceptanceBinding.Type("OpaNet.Acceptance.UnitTest.GuardRules").GetMethod("GoldenCompareRefs", BindingFlags.Public | BindingFlags.Static)!;
        var selects = refs.GetParameters()[1].ParameterType;
        var caseType = selects.GetGenericArguments()[0];
        var all = Expression.Lambda(selects, Expression.Constant(true), Expression.Parameter(caseType)).Compile();
        this.goldenRefs = Directory.GetFiles(RepoPath("tests/bdd/suites"), "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(path => AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.GuardSuite", "Parse", Path.GetFileNameWithoutExtension(path), File.ReadAllText(path))!)
            .SelectMany(suite => ((IEnumerable)refs.Invoke(null, [suite, all])!).Cast<object>())
            .Where(r => Strings(AcceptanceBinding.Get(AcceptanceBinding.Get(AcceptanceBinding.Get(r, "Case")!, "Tags")!, "Stages")).Contains("stage-h2"))
            .ToList();
    }

    [Then(@"^each name resolves in the embedded golden set of its kind$")]
    public void ThenEachNameResolves()
    {
        this.failure.Should().BeNull("LedgerTests.StageH2GoldenCompareNames_ResolveInTheEmbeddedGoldenSet passes: {0}", this.failure?.Message);
        this.goldenRefs.Should().NotBeEmpty("stage-h2 cases compare goldens");
        foreach (var reference in this.goldenRefs)
        {
            var kind = (string)AcceptanceBinding.Get(reference, "Kind")!;
            var name = (string)AcceptanceBinding.Get(reference, "Name")!;
            var set = this.Set(kind);
            set.TryResolve(name, out _).Should().BeTrue("the {0} golden '{1}' is embedded", kind, name);
            set.Sidecar.InputsOf(name).Should().NotBeNull("the {0} sidecar records the inputs of '{1}'", kind, name);
        }
    }

    [Then(@"^every kind they compare has an embedded sidecar generated by opa 1\.23\.0$")]
    public void ThenEveryKindHasASidecar()
    {
        var compared = this.goldenRefs.Select(r => (string)AcceptanceBinding.Get(r, "Kind")!).Distinct().ToList();
        compared.Should().Contain(["parse", "fmt"]);
        foreach (var kind in compared)
        {
            this.Set(kind).Sidecar.Opa.Should().Be("1.23.0");
            this.Set(kind).FindProblems().Should().BeEmpty("the {0} goldens are fresh", kind);
        }
    }

    // ---------------- Scenario: Vendored sources load ----------------

    [Given(@"^ConformanceCorpus\.Load\(ConformanceSource\.Scheduler\) and Load\(ConformanceSource\.CompileCases\)$")]
    public void GivenTheSources() =>
        Enum.GetNames<ConformanceSource>().Should().Contain(["Scheduler", "CompileCases"]);

    [When(@"^each source is enumerated$")]
    public void WhenEachSourceIsEnumerated()
    {
        this.scheduler = ConformanceCorpus.Load(ConformanceSource.Scheduler).ToList();
        this.compileCases = ConformanceCorpus.Load(ConformanceSource.CompileCases).ToList();
    }

    [Then(@"^each returns at least one case$")]
    public void ThenEachReturnsACase()
    {
        this.scheduler.Should().NotBeEmpty();
        this.compileCases.Should().NotBeEmpty();
        this.scheduler.Concat(this.compileCases).Should().OnlyContain(c => c.Modules.Count > 0 && !string.IsNullOrEmpty(c.Id));
    }

    [Then(@"^the scheduler case is ""([^""]+)"" and the compile cases cover imports, print and safety$")]
    public void ThenTheCasesAre(string schedulerId)
    {
        this.scheduler.Should().ContainSingle().Which.Id.Should().Be(schedulerId);
        this.compileCases.Select(c => c.Id.Split('/')[0]).Distinct().Should().BeEquivalentTo(["imports", "print", "safety"]);
        this.compileCases.Select(c => c.Id).Should().OnlyHaveUniqueItems();
    }

    [Then(@"^the ""([^""]+)"" source returns the six cases of the ported authz workload$")]
    public void ThenTheAuthzSourceIsPorted(string source)
    {
        var cases = ConformanceCorpus.Load(Enum.Parse<ConformanceSource>(source, ignoreCase: true));
        cases.Select(c => c.Id).Should().Equal(
            "forbid-identity", "forbid-path", "forbid-method", "allow-10-paths", "allow-100-paths", "allow-1000-paths");
        cases.Should().OnlyContain(c => c.Modules.Count == 1 && c.Modules[0].StartsWith("package policy.restauthz", StringComparison.Ordinal));
    }

    // ---------------- Scenario: CMP-020's golden is opa's template-string error ----------------

    [Given(@"^the regenerated capabilities golden ""([^""]+)"" and its sidecar$")]
    public void GivenTheCapabilitiesGolden(string name)
    {
        name.Should().Be(Cmp020Golden);
        this.capabilities = this.Set("capabilities");
        this.capabilities.TryResolve(name, out var bytes).Should().BeTrue();
        File.ReadAllBytes(RepoPath($"testdata/opa-1.23.0/goldens/capabilities/{name}")).Should().Equal(bytes, "the embedded golden is the committed one");
        this.golden = JsonNode.Parse(bytes!);
        var entry = this.capabilities.Sidecar.Goldens![name];
        entry.Stream.Should().Be("stderr", "opa check writes its report to stderr");
        entry.ExitCode.Should().Be(1);
        entry.Args.Should().Equal("check", "--capabilities", "caps.json", "--format", "json", "templates.rego");
    }

    [When(@"^StaleGoldenTests reads it$")]
    public async Task WhenStaleGoldenTestsReadsIt()
    {
        this.run = await this.RunAsync(SyntaxTestsProject, "FullyQualifiedName~StaleGoldenTests");
        this.problems["capabilities"] = this.capabilities!.FindProblems();
    }

    [Then(@"^the sidecar hash matches the rego_v1 input$")]
    public void ThenTheSidecarHashMatches()
    {
        this.problems["capabilities"].Should().BeEmpty();
        this.run!.Rows("CommittedGoldens_MatchTheirInputs").Should().ContainSingle(r => r.TestName.Contains("capabilities", StringComparison.Ordinal))
            .Which.Outcome.Should().Be("Passed", this.run.Describe());
        this.run.Rows("CapabilitiesGolden_IsTheCheckReportOpaWritesToStderr").Should().ContainSingle().Which.Outcome.Should().Be("Passed");

        const string caps = "missing-template-strings-and-future-keywords/caps.json";
        this.capabilities!.Sidecar.InputsOf(Cmp020Golden).Should().Contain(caps);
        var input = this.capabilities.Inputs[caps];
        Convert.ToHexStringLower(SHA256.HashData(input)).Should().Be(this.capabilities.Sidecar.Inputs[caps]);
        File.ReadAllBytes(RepoPath($"testdata/opa-1.23.0/capabilities/{caps}")).Should().Equal(input);
        using var document = JsonDocument.Parse(input);
        document.RootElement.GetProperty("features").EnumerateArray().Select(f => f.GetString()).Should().Contain("rego_v1");
    }

    [Then(@"^the golden holds exactly one error: (\w+) ""([^""]+)"" at ([\w.]+) row (\d+), col (\d+)$")]
    public void ThenTheGoldenHoldsOneError(string code, string message, string file, int row, int col)
    {
        var error = this.golden!["errors"]!.AsArray().Should().ContainSingle().Subject!;
        ((string?)error["code"]).Should().Be(code);
        ((string?)error["message"]).Should().Be(message);
        ((string?)error["location"]!["file"]).Should().Be(file);
        ((int)error["location"]!["row"]!).Should().Be(row);
        ((int)error["location"]!["col"]!).Should().Be(col);
    }

    [Then(@"^its details are the line (.+) and idx (\d+)$")]
    public void ThenItsDetailsAre(string line, int idx)
    {
        var details = this.golden!["errors"]![0]!["details"]!;
        ((string?)details["line"]).Should().Be(line);
        ((int)details["idx"]!).Should().Be(idx);
        Cmp020Source.Split('\n')[4].Should().Be(line, "details.line is row 5 of templates.rego");
    }

    [Then(@"^the golden has no ""([^""]+)"" text$")]
    public void ThenTheGoldenHasNoText(string text) =>
        this.golden!.ToJsonString().Should().NotContain(text, "caps.json declares rego_v1, so opa reaches the template string (D-29 (c))");

    // ---------------- Scenario: The report adaptation reproduces the oracle ----------------

    [Given(@"^CompileDriver's report built from opa's diagnostics for CMP-020 and the module source$")]
    public void GivenTheReport() => this.report = Cmp020Report(Cmp020Diagnostic());

    [When(@"^it is compared with the regenerated capabilities golden as parsed JSON$")]
    public void WhenItIsCompared() => this.comparison = CompareWithGolden(this.report!);

    [Then(@"^they are equal$")]
    public void ThenTheyAreEqual()
    {
        AcceptanceBinding.Get(this.comparison!, "Diff").Should().Be(string.Empty);
        AcceptanceBinding.Get(this.comparison!, "Match").Should().Be(true);
    }

    [When(@"^the report's first error code is changed to ""([^""]+)""$")]
    public void WhenTheCodeChanges(string code)
    {
        var diagnostic = Cmp020Diagnostic(code);
        this.comparison = CompareWithGolden(Cmp020Report(diagnostic));
    }

    [When(@"^the report's first error loses its details$")]
    public void WhenTheDetailsAreRemoved()
    {
        var mutated = Cmp020Report(Cmp020Diagnostic());
        mutated["errors"]![0]!.AsObject().Remove("details").Should().BeTrue();
        this.comparison = CompareWithGolden(mutated);
    }

    [When(@"^the report gains a second error$")]
    public void WhenASecondErrorIsAdded() =>
        this.comparison = CompareWithGolden(Cmp020Report(Cmp020Diagnostic(), Cmp020Diagnostic(message: "a second error")));

    [Then(@"^the comparison fails and the diff names the JSON pointer ""([^""]+)""$")]
    public void ThenTheComparisonFails(string pointer)
    {
        AcceptanceBinding.Get(this.comparison!, "Match").Should().Be(false);
        ((string)AcceptanceBinding.Get(this.comparison!, "Diff")!).Should().StartWith($"first difference at JSON pointer '{pointer}':");
    }

    [Then(@"^CMP-020's suite step still calls golden\.compare kind capabilities with actual \$\{capture\.capchk\.report\}$")]
    public void ThenTheSuiteStepIsUnchanged()
    {
        var text = File.ReadAllText(RepoPath("tests/bdd/suites/03-compiler.yml"));
        var start = text.IndexOf("  - name: cmp-020-", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0, "03-compiler.yml has CMP-020");
        var end = text.IndexOf("\n  - name: ", start + 1, StringComparison.Ordinal);
        var block = text[start..(end < 0 ? text.Length : end)];
        block.Should().MatchRegex(
            @"action: golden\.compare\r?\n\s+kind: capabilities\r?\n\s+name: missing-template-strings-and-future-keywords\.json\r?\n\s+actual: \$\{capture\.capchk\.report\}\r?\n\s+normalize: \[paths\]");
        block.Should().Contain("features: [rego_v1]").And.Contain("PAR-BND-07 later rejects template strings missing from a capabilities file");
    }

    // ---------------- Scenario: Compile cases apply their own settings ----------------

    [Given(@"^the embedded compile cases of the imports and print categories$")]
    public void GivenTheCompileCases()
    {
        this.cases = ConformanceCorpus.Load(ConformanceSource.CompileCases)
            .Where(c => c.Id.StartsWith("imports/", StringComparison.Ordinal) || c.Id.StartsWith("print/", StringComparison.Ordinal))
            .ToList();
        this.cases.Should().HaveCount(6, "imports has 3 cases and print 3");
    }

    [When(@"^ConformanceRunner\.Run runs each through ConformanceCorpus\.Target$")]
    public void WhenTheRunnerRuns()
    {
        foreach (var testCase in this.cases)
        {
            this.outcomes[Note(testCase)] = ConformanceRunner.Run(testCase, ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
            this.actuals[Note(testCase)] = ConformanceCorpus.Target.Run(testCase);
        }
    }

    [Then(@"^fail is 0 and the strict case ""([^""]+)"" is Unsupported naming PG-18$")]
    public void ThenTheStrictCaseIsUnsupported(string note)
    {
        this.outcomes.Values.Should().NotContain(o => o.Kind == ConformanceOutcomeKind.Failed, Describe(this.outcomes));
        var outcome = this.outcomes[note];
        outcome.Kind.Should().Be(ConformanceOutcomeKind.Unsupported);
        outcome.Message.Should().Contain("strict").And.Contain("PG-18");
    }

    [Then(@"^the other five are Passed, each with exactly its wanted diagnostics$")]
    public void ThenTheOtherFiveArePassed(Table table)
    {
        table.Rows.Should().HaveCount(5);
        this.outcomes.Where(o => o.Value.Kind == ConformanceOutcomeKind.Passed).Select(o => o.Key).Should().BeEquivalentTo(table.Rows.Select(r => r["case"]));
        foreach (var row in table.Rows)
        {
            var expected = row["diagnostics"].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Diagnostics(this.actuals[row["case"]]).Should().Equal(expected, "{0} reports exactly its wanted diagnostics", row["case"]);
        }
    }

    [When(@"^the three print cases are loaded with CompileCaseLoader, copied with PrintStatements false and converted with ToConformanceCase$")]
    public void WhenThePrintCasesRunWithoutPrint()
    {
        var print = CompileCaseLoader.LoadAll(typeof(ConformanceCorpus).Assembly).Where(c => c.Note.StartsWith("print/", StringComparison.Ordinal)).ToList();
        print.Should().HaveCount(3).And.OnlyContain(c => c.PrintStatements, "the vendored print cases set print_statements");
        this.outcomes.Clear();
        foreach (var compileCase in print)
        {
            var testCase = (compileCase with { PrintStatements = false }).ToConformanceCase();
            this.outcomes[compileCase.Note] = ConformanceRunner.Run(testCase, ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
        }
    }

    [Then(@"^each of them is Failed, because the modules then compile with no error$")]
    public void ThenEachIsFailed()
    {
        this.outcomes.Should().HaveCount(3);
        this.outcomes.Values.Should().OnlyContain(o => o.Kind == ConformanceOutcomeKind.Failed, Describe(this.outcomes));
        this.outcomes.Values.Should().OnlyContain(o => o.Message!.Contains("but got success", StringComparison.Ordinal), Describe(this.outcomes));
    }

    // ---------------- Scenario: Corpus outcomes and the public API do not move ----------------

    [Given(@"^the routing ConformanceCorpus\.Target$")]
    public void GivenTheRoutingTarget() =>
        ConformanceCorpus.Target.GetType().Name.Should().Be("RoutingConformanceTarget", "compile cases are routed to their own target (D-29 (d))");

    [When(@"^HarnessBaselineTests\.CompareOutcomes and CompareApi run$")]
    public void WhenTheBaselineTestsRun()
    {
        this.compareOutcomes = RunBaselineTest(t => t.CompareOutcomes());
        this.compareApi = RunBaselineTest(t => t.CompareApi());
    }

    [Then(@"^corpus outcomes equal the baseline$")]
    public void ThenOutcomesEqualTheBaseline() =>
        this.compareOutcomes.Should().BeNull("HarnessBaselineTests.CompareOutcomes passes: {0}", this.compareOutcomes?.Message);

    [Then(@"^the API equals conformance-api\.v1\.txt plus conformance-api\.additions\.txt, which adds only ConformanceCorpus\.Load and ConformanceSource$")]
    public void ThenTheApiEqualsTheBaseline()
    {
        this.compareApi.Should().BeNull("HarnessBaselineTests.CompareApi passes: {0}", this.compareApi?.Message);
        var additions = File.ReadAllLines(RepoPath($"testdata/harness-baselines/conformance/{HarnessBaselineTests.AdditionsFile}"))
            .Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#'))
            .ToList();
        additions.Should().NotBeEmpty().And.OnlyContain(
            l => l.Contains("ConformanceCorpus.Load(", StringComparison.Ordinal) || l.Contains("ConformanceSource", StringComparison.Ordinal),
            "the moved types add only ConformanceCorpus.Load and ConformanceSource (architecture 9.5)");
    }

    [Then(@"^git diff shows no change to conformance-api\.additions\.txt from Stage 3\.4$")]
    public async Task ThenTheAdditionsFileIsUnchanged()
    {
        var merge = await this.StageMergeAsync();
        var (exitCode, console) = await Git("diff", "--exit-code", "--stat", $"{merge}^", merge, "--", $"testdata/harness-baselines/conformance/{HarnessBaselineTests.AdditionsFile}");
        exitCode.Should().Be(0, "Stage 3.4 left the additions file unchanged: {0}", console);
    }

    // ---------------- Scenario: The branch carries Stage 3.3's golden driver ----------------

    [Given(@"^the stage branch after its origin/main merge$")]
    public async Task GivenTheStageBranch()
    {
        var (exitCode, console) = await Git("rev-parse", "--verify", "HEAD^{commit}");
        exitCode.Should().Be(0, console);
        (await Git("rev-parse", "--is-shallow-repository")).Output.Trim().Should().Be("false", "the checkout has full history (fetch-depth: 0)");
    }

    [When(@"^git merge-base --is-ancestor d96f786 HEAD runs$")]
    public async Task WhenMergeBaseRuns() => this.git = await Git("merge-base", "--is-ancestor", "d96f786", "HEAD");

    [Then(@"^it exits 0$")]
    public void ThenItExitsZero() => this.git.ExitCode.Should().Be(0, "Stage 3.3's d96f786 is an ancestor of HEAD: {0}", this.git.Output);

    [Then(@"^OpaNetActions\.Golden\.cs has no NotImplementedException$")]
    public void ThenGoldenHandlersAreImplemented() =>
        File.ReadAllText(RepoPath("tests/bdd/bindings/dotnet/OpaNet.Acceptance/OpaNetActions.Golden.cs")).Should().NotContain("NotImplementedException");

    [Then(@"^GoldenSidecar\.cs declares GoldenEntry\.Stream, GoldenSet\.FindProblems\(\) and GoldenSet\.TryResolve$")]
    public void ThenGoldenSidecarDeclaresTheMembers()
    {
        var text = File.ReadAllText(RepoPath("tests/OpaNet.TestFixtures/GoldenSidecar.cs"));
        text.Should().MatchRegex(@"public sealed record GoldenEntry[\s\S]*public string\? Stream \{ get; init; \}");
        text.Should().MatchRegex(@"public sealed record GoldenSet[\s\S]*public IReadOnlyList<string> FindProblems\(\)");
        text.Should().MatchRegex(@"public sealed record GoldenSet[\s\S]*public bool TryResolve\(");
        typeof(GoldenEntry).GetProperty(nameof(GoldenEntry.Stream)).Should().NotBeNull();
        typeof(GoldenSet).GetMethod(nameof(GoldenSet.FindProblems), Type.EmptyTypes).Should().NotBeNull();
        typeof(GoldenSet).GetMethod(nameof(GoldenSet.TryResolve)).Should().NotBeNull();
    }

    [When(@"^OpaNet\.Acceptance\.UnitTest runs on the gate$")]
    public async Task WhenTheUnitTestsRun() => this.run = await this.RunAsync(UnitTestProject, null);

    [Then(@"^it reports 0 failed$")]
    public void ThenItReportsZeroFailed()
    {
        this.run!.ExitCode.Should().Be(0, this.run.Describe());
        this.run.Counter("failed").Should().Be(0, this.run.Describe());
        this.run.Counter("executed").Should().BeGreaterThan(0);
        this.run.Results.Should().NotContain(r => r.ClassName.EndsWith(".CiOnlyFilterCanaryProbe", StringComparison.Ordinal), "the gate default filter keeps ci-only tests out");
    }

    [Then(@"^Run_SourceNotVendored_FailsNamingTheSource runs only its integration row$")]
    public void ThenOnlyTheUnvendoredRowsRun()
    {
        var rows = this.run!.Rows("Run_SourceNotVendored_FailsNamingTheSource");
        rows.Should().ContainSingle(this.run.Describe()).Which.TestName.Should().Contain("integration");
        rows.Should().OnlyContain(r => r.Outcome == "Passed");
    }

    [Then(@"^the unknown-kind row of Compare_UnknownGoldenOrInvalidStep_FailsTheStep fails its step with ""([^""]+)""$")]
    public void ThenTheUnknownKindRowFails(string message)
    {
        this.run!.Rows("Compare_UnknownGoldenOrInvalidStep_FailsTheStep").Should().NotBeEmpty().And.OnlyContain(r => r.Outcome == "Passed", this.run.Describe());
        File.ReadAllText(RepoPath("tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest/GoldenDriverTests.cs"))
            .Should().Contain($"[DataRow(\"kind: differential\\nname: x.json\\nactual: x\", \"{message}\")]");

        // The same step through the real golden.compare handler.
        var acceptanceRun = AcceptanceBinding.StartRun(_ => null);
        AcceptanceBinding.Handler("case.begin", AcceptanceBinding.FakeRequest("case.begin", string.Empty, acceptanceRun, "unknown-kind"));
        Exception? stepFailure = null;
        try
        {
            AcceptanceBinding.Handler("golden.compare", AcceptanceBinding.FakeRequest("golden.compare", "kind: differential\nname: x.json\nactual: x", acceptanceRun, "unknown-kind"));
        }
        catch (Exception e) when (AcceptanceBinding.IsActionException(e))
        {
            stepFailure = e;
        }
        finally
        {
            AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, acceptanceRun, "unknown-kind"));
        }

        stepFailure.Should().NotBeNull("an unknown golden kind fails the step");
        AcceptanceBinding.Get(stepFailure!, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        stepFailure!.Message.Should().Contain(message);
    }

    // ---------------- Scenario: Every new CLI golden is replayed ----------------

    [Given(@"^the regenerated goldens/cli\.meta\.json and tests/OpaNet\.Cli\.Tests/cli-golden-pending\.json$")]
    public void GivenTheCliGoldens()
    {
        this.Set("cli").Sidecar.Goldens.Should().NotBeEmpty();
        using var pending = JsonDocument.Parse(File.ReadAllText(RepoPath(PendingFile)));
        pending.RootElement.GetProperty("pending").EnumerateArray().Select(r => r.GetProperty("golden").GetString())
            .Should().OnlyContain(g => this.Set("cli").Sidecar.Goldens!.ContainsKey(g!), "every pending row names a cli golden");
    }

    [When(@"^dotnet test tests/OpaNet\.Cli\.Tests --filter FullyQualifiedName~CliGoldenTests runs on the gate$")]
    public async Task WhenCliGoldenTestsRun() => this.run = await this.RunAsync(CliTestsProject, "FullyQualifiedName~CliGoldenTests");

    [Then(@"^Command_MatchesGolden runs one row per cli golden with none skipped$")]
    public void ThenOneRowPerGolden()
    {
        var rows = this.run!.Rows("Command_MatchesGolden");
        rows.Should().HaveCount(this.Set("cli").Sidecar.Goldens!.Count, this.run.Describe());
        rows.Should().OnlyContain(r => r.Outcome == "Passed", "no row is skipped or fails.\n{0}", this.run.Describe());
        this.run.Counter("notExecuted").Should().Be(0);
    }

    [Then(@"^0 tests fail$")]
    public void ThenZeroTestsFail()
    {
        this.run!.ExitCode.Should().Be(0, this.run.Describe());
        this.run.Counter("failed").Should().Be(0, this.run.Describe());
        this.run.Rows("PendingRow_ForAGoldenTheProductMatches_FailsAskingToRemoveIt").Should().ContainSingle().Which.Outcome.Should().Be("Passed");
    }

    [Then(@"^a pending row added for ""([^""]+)"", which the product matches, fails with ""([^""]+)""$")]
    public void ThenAPendingRowForAMatchedGoldenFails(string name, string message)
    {
        File.ReadAllText(RepoPath(PendingFile)).Should().NotContain($"\"{name}\"", "the product matches {0}, so it is not pending", name);
        var type = CliTests.Value.GetType(CliGoldenTestsType, throwOnError: true)!;
        var rowType = type.GetNestedType("PendingGolden", BindingFlags.NonPublic)!;
        var replay = type.GetMethod("AssertReplay", BindingFlags.NonPublic | BindingFlags.Static)!;

        replay.Invoke(null, [name, null]);
        var listed = Unwrap(() => replay.Invoke(null, [name, Activator.CreateInstance(rowType, name, "par-014-parse-rego-v1-syntax", "stage-h3", "probe")]));
        listed.Should().NotBeNull("a pending row for a golden the product matches fails");
        listed!.Message.Should().Contain($"{name} is listed in cli-golden-pending.json").And.Contain(message);
    }

    // ---------------- Scenario: An empty pending list is valid ----------------

    [Given(@"^CliGoldenTests\.ParsePending and PendingProblems$")]
    public void GivenTheParser()
    {
        var type = CliTests.Value.GetType(CliGoldenTestsType, throwOnError: true)!;
        type.GetMethod("ParsePending", BindingFlags.NonPublic | BindingFlags.Static).Should().NotBeNull();
        type.GetMethod("PendingProblems", BindingFlags.NonPublic | BindingFlags.Static).Should().NotBeNull();
    }

    [When(@"^they run on (\{.*\})$")]
    public void WhenTheyRunOn(string json)
    {
        var rows = ParsePending(json);
        ((ICollection)rows).Count.Should().Be(0, "{0} has no rows", json);
        this.problems["empty"] = PendingProblems(rows);
    }

    [Then(@"^the result is an empty list with no problems$")]
    public void ThenTheResultIsEmpty() => this.problems["empty"].Should().BeEmpty("an empty list is valid (D-31 (d))");

    [Then(@"^each of these rows reports one problem naming its golden$")]
    public void ThenEachRowReportsOneProblem(Table table)
    {
        foreach (var row in table.Rows)
        {
            var found = PendingProblems(ParsePending($$"""{"pending": [{{row["row"]}}]}"""));
            found.Should().ContainSingle(row["row"]).Which.Should().StartWith(row["golden"] + ":").And.Contain(row["problem"]);
        }
    }

    [Then(@"^two rows for one golden report one problem naming it$")]
    public void ThenDuplicateRowsReportOneProblem()
    {
        const string row = """{"golden": "parse-reserved-in-v1.json", "case": "par-009-parse-reserved-keywords", "stage": "stage-pg-20", "reason": "r"}""";
        PendingProblems(ParsePending($$"""{"pending": [{{row}}, {{row}}]}""")).Should().ContainSingle()
            .Which.Should().StartWith("parse-reserved-in-v1.json:").And.Contain("listed 2 times");
    }

    [Then(@"^a document without ""pending"" fails to parse$")]
    public void ThenADocumentWithoutPendingFails()
    {
        var parse = () => ParsePending("""{"rows": []}""");
        parse.Should().Throw<FormatException>().WithMessage("*'pending'*");
    }

    [Then(@"^CliGoldenTests\.cs no longer contains ""([^""]+)""$")]
    public void ThenTheSourceHasNoText(string text) =>
        File.ReadAllText(RepoPath("tests/OpaNet.Cli.Tests/CliGoldenTests.cs")).Should().NotContain(text);

    // ---------------- Scenario: A pending CLI golden cannot outlive its stage ----------------

    [Given(@"^cli-golden-pending\.json and tests/bdd/stages\.yaml$")]
    public void GivenThePendingFileAndLedger()
    {
        File.Exists(RepoPath(PendingFile)).Should().BeTrue();
        File.Exists(RepoPath("tests/bdd/stages.yaml")).Should().BeTrue();
    }

    [When(@"^LedgerTests\.CliGoldenPending_RowsNameASuiteCaseOfAnOpenStage runs$")]
    public void WhenTheLedgerTestRuns() => this.failure = RunTestMethod(LedgerTestsType, "CliGoldenPending_RowsNameASuiteCaseOfAnOpenStage");

    [Then(@"^it passes on the branch, where every row names a suite case and an open stage, stage-pg-18 or stage-pg-20$")]
    public void ThenItPasses()
    {
        this.failure.Should().BeNull("the rule passes on the branch: {0}", this.failure?.Message);
        var (caseStages, ledger) = Repository();
        var open = Strings(Stages(ledger).Where(s => !(bool)AcceptanceBinding.Get(s, "IsClosed")!).Select(s => AcceptanceBinding.Get(s, "Id")));
        using var pending = JsonDocument.Parse(File.ReadAllText(RepoPath(PendingFile)));
        foreach (var row in pending.RootElement.GetProperty("pending").EnumerateArray())
        {
            var stage = row.GetProperty("stage").GetString()!;
            stage.Should().BeOneOf(["stage-pg-18", "stage-pg-20"], "Stage 4.4 settled every stage-h3 row: a row whose case moved under HC-23 follows it (D-31 (c))");
            open.Should().Contain(stage, "{0} is open", stage);
            caseStages.Should().ContainKey(row.GetProperty("case").GetString()!).WhoseValue.Should().Contain(stage);
        }

        CliGoldenPendingProblems(File.ReadAllText(RepoPath(PendingFile)), caseStages, ledger).Should().BeEmpty();
    }

    [Then(@"^a fixture row naming an unknown case fails the rule, naming the row's golden$")]
    public void ThenAnUnknownCaseFails()
    {
        var (caseStages, ledger) = Repository();

        // D-41 (a): the row's stage is the first open stage in stages.yaml order, so only the unknown case is reported.
        var open = Stages(ledger).FirstOrDefault(s => !(bool)AcceptanceBinding.Get(s, "IsClosed")!);
        open.Should().NotBeNull("tests/bdd/stages.yaml has a stage that is not closed");
        var stage = (string)AcceptanceBinding.Get(open!, "Id")!;
        var found = CliGoldenPendingProblems(
            $$"""{"pending": [{"golden": "unknown-case.json", "case": "par-999-no-such-case", "stage": "{{stage}}", "reason": "r"}]}""", caseStages, ledger);
        found.Should().Equal("unknown-case.json: case 'par-999-no-such-case' is not a case name in tests/bdd/suites");
    }

    [Then(@"^a fixture row naming the closed stage ""([^""]+)"" fails the rule, naming the row's golden$")]
    public void ThenAClosedStageFails(string stage)
    {
        var (caseStages, ledger) = Repository();
        Stages(ledger).Should().ContainSingle(s => (string)AcceptanceBinding.Get(s, "Id")! == stage)
            .Which.Should().Match(s => (bool)AcceptanceBinding.Get(s, "IsClosed")!, "{0} is closed in tests/bdd/stages.yaml", stage);
        var caseName = caseStages.Where(c => c.Value.Contains(stage)).Select(c => c.Key).Order(StringComparer.Ordinal).First();
        var found = CliGoldenPendingProblems(
            $$"""{"pending": [{"golden": "closed-stage.json", "case": "{{caseName}}", "stage": "{{stage}}", "reason": "r"}]}""", caseStages, ledger);
        found.Should().Equal($"closed-stage.json: stage '{stage}' is closed");
    }

    // ---------------- Scenario: The committed handover names what Stage 3.4 did not settle ----------------

    // D-32 (e): the source is the committed post-merge reproduction. Every count, kind, error and diff it states is
    // cross-checked against merge 9220ba1 and the repository, so the step does not just confirm the file's own text.
    // No PR body is read and no gh token is needed.
    [Given(@"^the committed docs/stories/harness-IMPLEMENT-E2E-USING/evidence/stage-3\.4-handover\.md in this checkout, and the merged Stage 3\.4 tree (\w+)$")]
    public async Task GivenTheCommittedHandover(string commit)
    {
        var (listed, tracked) = await Git("ls-files", "--error-unmatch", HandoverFile);
        listed.Should().Be(0, "{0} is committed (D-32 (e)): {1}", HandoverFile, tracked);
        var (resolved, full) = await Git("rev-parse", "--verify", $"{commit}^{{commit}}");
        resolved.Should().Be(0, full);
        this.stageMerge = full.Trim();
        (await this.StageMergeAsync()).Should().Be(this.stageMerge, "{0} is the Stage 3.4 merge '{1}'", commit, StageMergeSubject);
    }

    [When(@"^the E2E step reads the file, the pending list as merged at (\w+) and the changes of (\w+)$")]
    public async Task WhenTheStepReadsTheHandover(string pendingAt, string changesOf)
    {
        this.evidence = (await File.ReadAllTextAsync(RepoPath(HandoverFile))).ReplaceLineEndings("\n");
        this.pendingCounts = await PendingCountsAsync(pendingAt);
        var (exitCode, console) = await Git("diff", "--name-only", $"{changesOf}^1", changesOf);
        exitCode.Should().Be(0, console);
        this.mergeChanges = console.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        this.mergeChanges.Should().NotBeEmpty("{0} changed files", changesOf);
    }

    [Then(@"^the header names #(\d+) and (\w+) and calls the file a post-merge reproduction$")]
    public void ThenTheHeaderNamesTheMerge(int pr, string commit)
    {
        var header = this.evidence[..this.evidence.IndexOf("\n## ", StringComparison.Ordinal)];
        header.Should().Contain($"#{pr}").And.Contain(commit).And.MatchRegex(@"(?i)post-merge reproduction");
        StageMergeSubject.Should().EndWith($"(#{pr})", "{0}'s subject names the PR the header names", commit);
        this.stageMerge.Should().StartWith(commit);
    }

    [Then(@"^the ""Handed on"" list names Stage 4\.4 with the count of stage-h3 rows, the PG-20 closing PR with the count of stage-pg-20 rows, and Stage 3\.5 plus PG-21 for CMP-020$")]
    public void ThenTheHandedOnListNamesTheOwners()
    {
        var items = this.HandedOn();
        var h3 = this.pendingCounts["stage-h3"].ToString(CultureInfo.InvariantCulture);
        var pg20 = this.pendingCounts["stage-pg-20"].ToString(CultureInfo.InvariantCulture);
        items.Should().Contain(i => i.Contains("Stage 4.4", StringComparison.Ordinal) && i.Contains("stage-h3", StringComparison.Ordinal) && Regex.IsMatch(i, $@"\b{h3}\b"),
            "Stage 4.4 is handed the {0} stage-h3 rows of the merged pending list", h3);
        items.Should().Contain(i => i.Contains("PG-20", StringComparison.Ordinal) && i.Contains("stage-pg-20", StringComparison.Ordinal) && Regex.IsMatch(i, $@"\b{pg20}\b"),
            "the PG-20 closing PR is handed the {0} stage-pg-20 rows of the merged pending list", pg20);
        items.Should().Contain(i => i.Contains("CMP-020", StringComparison.Ordinal) && i.Contains("Stage 3.5", StringComparison.Ordinal) && i.Contains("PG-21", StringComparison.Ordinal),
            "CMP-020 is handed to Stage 3.5 and PG-21");
    }

    [Then(@"^the two counts equal those of the (\w+) pending list, (\d+) and (\d+)$")]
    public void ThenTheCountsMatch(string commit, int h3, int pg20) =>
        this.pendingCounts.Should().BeEquivalentTo(new Dictionary<string, int> { ["stage-h3"] = h3, ["stage-pg-20"] = pg20 }, "{0}'s pending list", commit);

    [Then(@"^exactly one golden-regen-log pair encloses the opa version 1\.23\.0 output, a SHA-256 per binary, every -Kind run with its exit code and comparison result, and the HC-18 correction$")]
    public void ThenTheRegenLogIsComplete()
    {
        var log = this.RegenLog();
        var binaries = log.Split("$ opa version").Skip(1).ToList();
        binaries.Should().NotBeEmpty("the log holds the opa version output");
        foreach (var binary in binaries)
        {
            binary.Should().MatchRegex(@"Version:\s*1\.23\.0\b").And.MatchRegex(@"Platform:\s*\S+").And.MatchRegex(@"(?i)\bsha256\s+[0-9a-f]{64}\b",
                "each binary's opa version output carries its SHA-256");
        }

        var runs = RegenRuns(log);
        runs.Should().NotBeEmpty("the log records each regen-goldens.ps1 -Kind run");
        runs.Should().OnlyContain(r => Regex.IsMatch(r.Line, @"\bexit\s+0\b"), "every -Kind run carries its exit code, and the goldens were committed from passing runs");
        runs.Should().OnlyContain(r => Regex.IsMatch(r.Line, @"\b(?:byte-identical|differ)\b"), "every -Kind run carries its comparison result");
        log.Should().Contain("HC-18", "the log records the HC-18 correction");
    }

    [Then(@"^the regenerated kinds equal the kinds whose goldens meta\.json changed in (\w+), (.+)$")]
    public void ThenTheRegeneratedKindsMatch(string commit, string kinds)
    {
        var expected = kinds.Replace(" and ", ", ", StringComparison.Ordinal).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var changed = this.mergeChanges
            .Select(path => Regex.Match(path, @"^testdata/opa-1\.23\.0/goldens/([^/]+)\.meta\.json$"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        changed.Should().BeEquivalentTo(expected, "{0} changed the meta files of these kinds", commit);
        RegenRuns(this.RegenLog()).Select(r => r.Kind).Distinct().Should().BeEquivalentTo(changed, "the log regenerated exactly the kinds {0} changed", commit);
    }

    [Then(@"^the log's CMP-020 error equals the capabilities golden ([\w.-]+) at (\w+), (\w+) at (\d+):(\d+)$")]
    public async Task ThenTheCmp020ErrorMatches(string golden, string commit, string code, int row, int col)
    {
        var (exitCode, console) = await Git("show", $"{commit}:testdata/opa-1.23.0/goldens/capabilities/{golden}");
        exitCode.Should().Be(0, console);
        var expected = JsonNode.Parse(console)!;
        var error = expected["errors"]!.AsArray().Should().ContainSingle().Subject!;
        ((string?)error["code"]).Should().Be(code);
        ((int?)error["location"]!["row"]).Should().Be(row);
        ((int?)error["location"]!["col"]).Should().Be(col);

        var reports = Regex.Matches(this.RegenLog(), @"```json\n(.*?)\n```", RegexOptions.Singleline)
            .Select(m => JsonNode.Parse(m.Groups[1].Value)!).Where(n => n is JsonObject o && o.ContainsKey("errors")).ToList();
        reports.Should().ContainSingle("the log quotes CMP-020's report once");
        JsonNode.DeepEquals(reports[0], expected).Should().BeTrue("the log's CMP-020 report equals {0} at {1}: {2}", golden, commit, reports[0].ToJsonString());
    }

    [Then(@"^the file has no gate-evidence block, and the src/ diff of (\w+) is empty$")]
    public async Task ThenNoGateEvidenceAndNoProductChange(string commit)
    {
        this.evidence.Should().NotContain("gate-evidence");
        var (exitCode, console) = await Git("diff", "--quiet", $"{commit}^1", commit, "--", "src/");
        exitCode.Should().Be(0, "Stage 3.4 changed no product code (D-32 (a)): {0}", console);
        this.mergeChanges.Should().NotContain(path => path.StartsWith("src/", StringComparison.Ordinal));
    }

    // ---------------- Helpers ----------------

    // The step texts of one scenario of the committed feature file, in order.
    private static List<string> FeatureSteps(string title)
    {
        var lines = File.ReadAllLines(RepoPath(FeatureDirectory + "/missing-goldens-and-vendored-testdata.feature")).Select(l => l.Trim()).ToList();
        var start = lines.IndexOf($"Scenario: {title}");
        start.Should().BeGreaterThanOrEqualTo(0, "the feature has the scenario '{0}'", title);
        return lines.Skip(start + 1)
            .TakeWhile(l => !l.StartsWith("Scenario", StringComparison.Ordinal) && !l.StartsWith('@'))
            .Select(l => StepKeyword().Match(l))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .ToList();
    }

    [GeneratedRegex(@"^(?:Given|When|Then|And|But) (.+)$")]
    private static partial Regex StepKeyword();

    [GeneratedRegex(@"^test-\d+\.rego:(\d+):(\d+): (\S+): (.+)$")]
    private static partial Regex DiagnosticLine();

    private static List<string> List(string text) =>
        text.Replace(" and ", ", ", StringComparison.Ordinal).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    private static List<string> Strings(object? value) => value is IEnumerable items ? items.Cast<object?>().Select(i => i?.ToString() ?? string.Empty).ToList() : [];

    private static string Note(ConformanceCase testCase) => testCase.Id[(testCase.Id.IndexOf('#') + 1)..];

    private static string Describe(Dictionary<string, ConformanceOutcome> outcomes) =>
        string.Join("\n", outcomes.Select(o => $"{o.Key}: {o.Value.Kind} {o.Value.Message}"));

    // "R:C code message" of every diagnostic CompileCaseTarget reported.
    private static List<string> Diagnostics(ConformanceActual actual)
    {
        actual.ErrorMessage.Should().NotBeNull("the case reports diagnostics");
        var text = actual.ErrorMessage!;
        var lines = text.StartsWith("1 error occurred: ", StringComparison.Ordinal) ? [text["1 error occurred: ".Length..]] : text.Split('\n').Skip(1).ToList();
        return lines.Select(l => DiagnosticLine().Match(l)).Select(m =>
        {
            m.Success.Should().BeTrue("'{0}' is one located diagnostic", text);
            return $"{m.Groups[1].Value}:{m.Groups[2].Value} {m.Groups[3].Value} {m.Groups[4].Value}";
        }).ToList();
    }

    private static object Cmp020Diagnostic(string code = "rego_parse_error", string message = Cmp020Message) =>
        AcceptanceBinding.New("OpaNet.Acceptance.Support.ProductError", code, message, "templates.rego", 5, 8);

    // CompileDriver.Report over the given diagnostics and CMP-020's module, as JSON written by the binding's JsonText.
    private static JsonNode Cmp020Report(params object[] errors)
    {
        var errorArray = Array.CreateInstance(AcceptanceBinding.Type("OpaNet.Acceptance.Support.ProductError"), errors.Length);
        for (var i = 0; i < errors.Length; i++)
        {
            errorArray.SetValue(errors[i], i);
        }

        var moduleType = AcceptanceBinding.Type("OpaNet.Acceptance.Product.ModuleSource");
        var modules = Array.CreateInstance(moduleType, 1);
        modules.SetValue(AcceptanceBinding.New(moduleType.FullName!, "templates.rego", Cmp020Source), 0);
        var map = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Drivers.CompileDriver", "Report", errorArray, modules)!;
        return JsonNode.Parse((string)AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.JsonText", "Write", map, "report")!)!;
    }

    // GoldenDriver.CompareJson with CMP-020's normalize: [paths], against the embedded capabilities golden.
    private object CompareWithGolden(JsonNode actual)
    {
        this.Set("capabilities").TryResolve(Cmp020Golden, out var bytes).Should().BeTrue();
        var compare = AcceptanceBinding.Type("OpaNet.Acceptance.Drivers.GoldenDriver").GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == "CompareJson" && m.GetParameters().Length == 3);
        var normalization = compare.GetParameters()[2].ParameterType.GetGenericArguments()[0];
        var normalize = Array.CreateInstance(normalization, 1);
        normalize.SetValue(Enum.Parse(normalization, "Paths"), 0);
        return compare.Invoke(null, [bytes, actual.ToJsonString(), normalize])!;
    }

    private GoldenSet Set(string kind)
    {
        if (!this.sets.TryGetValue(kind, out var set))
        {
            set = this.sets[kind] = GoldenSet.Load(typeof(MissingGoldensAndVendoredTestdataSteps).Assembly, kind);
        }

        return set;
    }

    // The bullet items of the handover's "Handed on" list, each on one line.
    private List<string> HandedOn()
    {
        var lines = this.evidence.Split('\n');
        var start = Array.FindIndex(lines, l => Regex.IsMatch(l, @"^\s*(?:#+\s*|\*\*)Handed on\b", RegexOptions.IgnoreCase));
        start.Should().BeGreaterThanOrEqualTo(0, "{0} has a \"Handed on\" list (D-32)", HandoverFile);
        var items = new List<string>();
        foreach (var line in lines.Skip(start + 1).TakeWhile(l => !Regex.IsMatch(l, @"^\s*(?:#+\s|\*\*[^*]+\*\*\s*$|<!--)")))
        {
            if (Regex.IsMatch(line, @"^\s*(?:[-*]|\d+\.)\s"))
            {
                items.Add(line.Trim());
            }
            else if (items.Count > 0 && line.Trim().Length > 0)
            {
                items[^1] += " " + line.Trim();
            }
        }

        items.Should().NotBeEmpty("{0}'s \"Handed on\" list has items", HandoverFile);
        return items;
    }

    // The text between the one golden-regen-log begin and end marker.
    private string RegenLog()
    {
        const string begin = "<!-- golden-regen-log:begin -->";
        const string end = "<!-- golden-regen-log:end -->";
        Regex.Matches(this.evidence, Regex.Escape(begin)).Should().ContainSingle("{0} carries one regeneration log (D-32)", HandoverFile);
        Regex.Matches(this.evidence, Regex.Escape(end)).Should().ContainSingle("{0} closes its regeneration log once", HandoverFile);
        var from = this.evidence.IndexOf(begin, StringComparison.Ordinal) + begin.Length;
        var to = this.evidence.IndexOf(end, StringComparison.Ordinal);
        to.Should().BeGreaterThan(from, "the begin marker precedes the end marker");
        return this.evidence[from..to];
    }

    private static List<(string Kind, string Line)> RegenRuns(string log) =>
        log.Split('\n')
            .Select(line => (Line: line, Match: Regex.Match(line, @"regen-goldens\.ps1\b.*\s-Kind\s+([a-z]+)\b")))
            .Where(r => r.Match.Success)
            .Select(r => (r.Match.Groups[1].Value, r.Line))
            .ToList();

    private static async Task<Dictionary<string, int>> PendingCountsAsync(string commit)
    {
        var (exitCode, console) = await Git("show", $"{commit}:{PendingFile}");
        exitCode.Should().Be(0, "{0} has {1}: {2}", commit, PendingFile, console);
        using var pending = JsonDocument.Parse(console);
        return pending.RootElement.GetProperty("pending").EnumerateArray()
            .GroupBy(r => r.GetProperty("stage").GetString()!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
    }

    private static Exception? RunTestMethod(string typeName, string method)
    {
        var type = AcceptanceBinding.Type(typeName);
        try
        {
            type.GetMethod(method, BindingFlags.Public | BindingFlags.Instance)!.Invoke(Activator.CreateInstance(type), null);
            return null;
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            return e.InnerException;
        }
    }

    // LedgerTests.LoadRepository(): the checked-out suites' case stages by case name, and the parsed stages.yaml.
    private static (Dictionary<string, IReadOnlySet<string>> CaseStages, object Ledger) Repository()
    {
        var type = AcceptanceBinding.Type(LedgerTestsType);
        var loaded = type.GetMethod("LoadRepository", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
        var suites = (IEnumerable)loaded.GetType().GetField("Item1")!.GetValue(loaded)!;
        var ledger = loaded.GetType().GetField("Item2")!.GetValue(loaded)!;
        var caseStages = suites.Cast<object>()
            .SelectMany(s => ((IEnumerable)AcceptanceBinding.Get(s, "Cases")!).Cast<object>())
            .GroupBy(c => (string)AcceptanceBinding.Get(c, "Name")!, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlySet<string>)g.SelectMany(c => Strings(AcceptanceBinding.Get(AcceptanceBinding.Get(c, "Tags")!, "Stages"))).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);
        return (caseStages, ledger);
    }

    private static List<object> Stages(object ledger) => ((IEnumerable)AcceptanceBinding.Get(ledger, "Stages")!).Cast<object>().ToList();

    private static List<string> CliGoldenPendingProblems(string json, Dictionary<string, IReadOnlySet<string>> caseStages, object ledger)
    {
        var method = AcceptanceBinding.Type(LedgerTestsType).GetMethod("CliGoldenPendingProblems", BindingFlags.NonPublic | BindingFlags.Static)!;
        return Strings(method.Invoke(null, [json, caseStages, ledger]));
    }

    // OpaNet.Cli.Tests from its own output folder (built in this configuration by this project's build-order reference),
    // in the default load context, so its OpaNet.TestFixtures and OpaNet.Cli are the ones this assembly uses.
    private static Assembly LoadCliTests()
    {
        var path = Path.Combine(RepoRoot, "tests", "OpaNet.Cli.Tests", "bin", BuildConfiguration, new DirectoryInfo(AppContext.BaseDirectory).Name, "OpaNet.Cli.Tests.dll");
        File.Exists(path).Should().BeTrue("OpaNet.Cli.Tests is built in {0} before the E2E tests run", BuildConfiguration);
        return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    }

    private static object ParsePending(string json)
    {
        var method = CliTests.Value.GetType(CliGoldenTestsType, throwOnError: true)!.GetMethod("ParsePending", BindingFlags.NonPublic | BindingFlags.Static)!;
        try
        {
            return method.Invoke(null, [json])!;
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    private List<string> PendingProblems(object rows)
    {
        var method = CliTests.Value.GetType(CliGoldenTestsType, throwOnError: true)!.GetMethod("PendingProblems", BindingFlags.NonPublic | BindingFlags.Static)!;
        return Strings(method.Invoke(null, [rows, this.Set("cli").Sidecar.Goldens!]));
    }

    private static Exception? Unwrap(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            return e.InnerException;
        }
    }

    // Runs a HarnessBaselineTests method in-process with an in-memory TestContext; returns its failure.
    private Exception? RunBaselineTest(Action<HarnessBaselineTests> test)
    {
        var context = new LogTestContext();
        try
        {
            test(new HarnessBaselineTests { TestContext = context });
            return null;
        }
        catch (Exception e)
        {
            this.output.WriteLine(context.Log);
            return e;
        }
    }

    // The Stage 3.4 squash merge on main, found by its subject.
    private async Task<string> StageMergeAsync()
    {
        var (exitCode, console) = await Git("log", "--format=%H", "--fixed-strings", $"--grep={StageMergeSubject}", "HEAD");
        exitCode.Should().Be(0, console);
        var commits = console.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        commits.Should().ContainSingle("HEAD's history holds the Stage 3.4 merge '{0}'", StageMergeSubject);
        return commits[0];
    }

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string RepoPath(string relative) => Path.Combine([RepoRoot, .. relative.Split('/')]);

    private static string BuildConfiguration =>
        typeof(MissingGoldensAndVendoredTestdataSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string Quote(string text) => text.Replace("'", "''", StringComparison.Ordinal);

    private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];

    private static string? FindOnPath(string name)
    {
        var names = OperatingSystem.IsWindows() ? new[] { name + ".exe" } : [name];
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => names.Select(n => Path.Combine(dir.Trim('"'), n)))
            .FirstOrDefault(File.Exists);
    }

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static string RunDirectory()
    {
        lock (RunFixtureLock)
        {
            runFixture ??= new TempDirFixture();
            var directory = Path.Combine(runFixture.Path, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }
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

    // The child starts from a clean slate: no inherited MSBuild/VSTest state, capture redirect, journal or ci-only switch.
    private static void CleanEnvironment(ProcessStartInfo info)
    {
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
    }

    private static async Task<(int ExitCode, string Output)> Git(params string[] args)
    {
        var info = NewStartInfo("git");
        info.ArgumentList.Add("--no-pager");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        return await RunProcessAsync(info, GitTimeout);
    }

    // Exit and both output pipes share one budget, so a grandchild holding the pipes fails the step within the limit.
    private static async Task<(int ExitCode, string Console)> RunProcessAsync(ProcessStartInfo info, TimeSpan limit)
    {
        var command = $"{Path.GetFileNameWithoutExtension(info.FileName)} {string.Join(' ', info.ArgumentList)}";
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

    private async Task<TrxRun> RunAsync(string project, string? filter)
    {
        var trxRun = await Runs.GetOrAdd($"{project}|{filter}", _ => new Lazy<Task<TrxRun>>(() => ExecuteAsync(project, filter))).Value;
        this.output.WriteLine($"{trxRun.Command} -> exit {trxRun.ExitCode}, counters {trxRun.CounterSummary}");
        return trxRun;
    }

    // `dotnet test --no-build`: built in this configuration by this project's references; a nested build would race the
    // outer gate for obj/. The project's own default test-case filter still applies.
    private static async Task<TrxRun> ExecuteAsync(string project, string? filter)
    {
        var resultsDirectory = RunDirectory();
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in new[]
        {
            "test", RepoPath(project), "--configuration", BuildConfiguration, "--no-build",
            "--logger", "trx;LogFileName=run.trx", "--results-directory", resultsDirectory, "-nodeReuse:false",
        })
        {
            info.ArgumentList.Add(arg);
        }

        if (filter is not null)
        {
            info.ArgumentList.Add("--filter");
            info.ArgumentList.Add(filter);
        }

        CleanEnvironment(info);
        var command = $"dotnet {string.Join(' ', info.ArgumentList.Skip(1).Prepend(project))}";
        var (exitCode, console) = await RunProcessAsync(info, RunTimeout);
        var trx = Path.Combine(resultsDirectory, "run.trx");
        File.Exists(trx).Should().BeTrue("the TRX logger writes {0}.\n{1}", trx, Tail(console));
        return TrxRun.Parse(command, exitCode, console, XDocument.Load(trx));
    }

    private sealed record PesterRun(int ExitCode, string Console, IReadOnlyList<(string Name, string Result)> Tests);

    private sealed record TrxResult(string ClassName, string TestName, string Outcome, string Message);

    private sealed record TrxRun(string Command, int ExitCode, string Console, IReadOnlyDictionary<string, int> Counters, IReadOnlyList<TrxResult> Results)
    {
        public string CounterSummary => string.Join(' ', this.Counters.Where(c => c.Value != 0).Select(c => $"{c.Key}={c.Value}"));

        public static TrxRun Parse(string command, int exitCode, string console, XDocument trx)
        {
            XNamespace ns = TrxNamespace;
            var counters = trx.Descendants(ns + "Counters").Single().Attributes()
                .ToDictionary(a => a.Name.LocalName, a => int.Parse(a.Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);
            var classes = trx.Descendants(ns + "UnitTest").ToDictionary(
                unitTest => (string)unitTest.Attribute("id")!,
                unitTest => (string?)unitTest.Element(ns + "TestMethod")?.Attribute("className") ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);
            var results = trx.Descendants(ns + "UnitTestResult")
                .Select(result => new TrxResult(
                    classes.GetValueOrDefault((string)result.Attribute("testId")!, string.Empty),
                    (string)result.Attribute("testName")!,
                    (string)result.Attribute("outcome")!,
                    (string?)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message") ?? string.Empty))
                .ToList();
            return new TrxRun(command, exitCode, console, counters, results);
        }

        public int Counter(string name) => this.Counters.TryGetValue(name, out var value) ? value : 0;

        // The results of one test method: the method itself, or each of its data rows ("Method (row)").
        public List<TrxResult> Rows(string method) =>
            this.Results.Where(r => r.TestName == method || r.TestName.StartsWith(method + " (", StringComparison.Ordinal)).ToList();

        public string Describe() =>
            $"{this.Command} exited {this.ExitCode}; counters: {this.CounterSummary}; non-passed: " +
            $"{string.Join(", ", this.Results.Where(r => r.Outcome != "Passed").Take(20).Select(r => $"{r.ClassName}.{r.TestName}={r.Outcome}: {r.Message}"))}\n{Tail(this.Console)}";
    }

    /// <summary>A <see cref="TestContext"/> that keeps the log in memory.</summary>
    private sealed class LogTestContext : TestContext
    {
        private readonly StringBuilder log = new();
        private readonly Dictionary<string, object?> properties = new(StringComparer.Ordinal);

        public string Log => this.log.ToString();

        public override IDictionary Properties => this.properties;

        public override void AddResultFile(string fileName)
        {
        }

        public override void Write(string? message) => this.log.Append(message);

        public override void Write(string format, params object?[] args) => this.log.AppendFormat(CultureInfo.InvariantCulture, format, args);

        public override void WriteLine(string? message) => this.log.Append(message).Append('\n');

        public override void WriteLine(string format, params object?[] args) =>
            this.log.AppendFormat(CultureInfo.InvariantCulture, format, args).Append('\n');
    }
}
