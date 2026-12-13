// -----------------------------------------------------------------------
// <copyright file="h1-case-switch-onSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>h1-case-switch-on.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Engine and Fixture
/// Actions H1", Stage 2.4 H1 Case Switch On). The gate scenarios share one run of the real gate per test run: the built
/// <c>OpaNet.Acceptance.MsTest</c> with its own filter and <c>AcceptanceGuardTests</c>, as child
/// <c>dotnet test --no-build</c> processes with the TRX logger, the journal and <c>OPANET_E2E_FS_ROOT</c> under the OS temp
/// directory, then <c>scripts/verify-acceptance-run.ps1</c>. The ledger scenarios run the built <c>suiterun</c> over the
/// checkout and read the ledger through the binding loaded by <see cref="AcceptanceBinding"/>. Nothing is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H1CaseSwitchOnSteps
{
    private const string FeatureTitle = "engine_and_fixture_actions_h1_h1_case_switch_on";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string GuardTests = "OpaNet.Acceptance.UnitTest.AcceptanceGuardTests";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string H0FeatureNamespace = "OpaNet.E2E.Tests.Features.Harness_IMPLEMENT_E2E_USING_.Harness_Foundation_H0";

    private static readonly Regex FailedAction = new(@"\((?<action>[a-z]+(?:\.[A-Za-z]+)+)\)(?=: | row \d+)", RegexOptions.CultureInvariant);
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan NestedE2ETimeout = TimeSpan.FromMinutes(40);

    private static Lazy<Task<GateRun>> gate = NewGate();

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<(string Args, ProcessRun Run)> suiteruns = [];

    private List<LedgerCaseInfo> selected = [];
    private GateRun? run;
    private Dictionary<string, string>? treeBefore;
    private List<(string Feature, string Class)> h0Features = [];
    private ProcessRun? h0Run;
    private string? h0Results;
    private object? stepRequestFirst;
    private readonly List<string> markers = [];
    private readonly List<(string Key, Exception? Error)> rejectedReads = [];
    private string? firstReadName;

    public H1CaseSwitchOnSteps(IReqnrollOutputHelper output) => this.output = output;

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(H1CaseSwitchOnSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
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

    [Given("the {string} cases tagged {string} whose actions are only {string} besides the core and case hooks, including {string}")]
    public void GivenTheEngineCases(string stage, string tag, string actions, string catalogId)
    {
        var allowed = SplitList(actions);
        this.selected = ActiveStageCases(stage, tag)
            .Where(c => c.Actions.All(action => action.StartsWith("case.", StringComparison.Ordinal) || action.StartsWith("core.", StringComparison.Ordinal) ||
                allowed.Any(pattern => pattern.EndsWith(".*", StringComparison.Ordinal)
                    ? action.StartsWith(pattern[..^1], StringComparison.Ordinal)
                    : action == pattern)))
            .ToList();
        this.output.WriteLine($"{this.selected.Count} engine case(s): {string.Join(", ", this.selected.Select(c => c.Name))}");
        this.selected.Should().Contain(c => c.Tags.Contains(catalogId), "{0} is an engine-only {1} case", catalogId, stage);
    }

    [Given("the {string} cases tagged {string} that use {string} or {string}")]
    public void GivenTheFileCases(string stage, string tag, string first, string second)
    {
        var prefixes = new[] { first[..^1], second[..^1] };
        this.selected = ActiveStageCases(stage, tag)
            .Where(c => c.Actions.Any(action => prefixes.Any(prefix => action.StartsWith(prefix, StringComparison.Ordinal))))
            .ToList();
        this.output.WriteLine($"{this.selected.Count} file case(s): {string.Join(", ", this.selected.Select(c => c.Name))}");
        this.selected.Should().NotBeEmpty("{0} owes cases that use {1} or {2}", stage, first, second);
    }

    [Given("the e2e workflow {string} runs these scenarios on {string} in {string}")]
    public void GivenTheWorkflowRunsOnAllLegs(string workflow, string oses, string configurations)
    {
        var text = File.ReadAllText(RepoPath(workflow));
        MatrixList(text, "os").Should().BeEquivalentTo(SplitList(oses));
        MatrixList(text, "configuration").Should().BeEquivalentTo(SplitList(configurations));
        text.Should().Contain("Category=e2e&TestCategory=phase-engine-and-fixture-actions-h1", "the workflow runs this phase's scenarios, this one included");
    }

    [Given("the checked-out suites with the {string} cases tagged {string}")]
    public void GivenTheCheckedOutSuites(string stage, string tag)
    {
        this.selected = ActiveStageCases(stage, tag);
        this.selected.Should().NotBeEmpty();
    }

    [Given("the generated OpaNet.Acceptance.MsTest project built in this configuration")]
    public void GivenTheGeneratedProjectIsBuilt()
    {
        var dll = RepoPath($"{BindingsDirectory}/{MsTestProject}/bin/{BuildConfiguration}/{TargetFramework}/{MsTestProject}.dll");
        File.Exists(dll).Should().BeTrue("{0} is built in {1} by this project's build-order reference", MsTestProject, BuildConfiguration);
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
        foreach (var c in this.selected)
        {
            var tests = results.Where(r => BelongsTo(r.Name, c.Name)).ToList();
            tests.Should().NotBeEmpty("the gate runs the active case {0}", c.Name);
            tests.Where(t => t.Outcome != outcome).Select(t => $"{t.Name}: {t.Outcome}: {t.Message}")
                .Should().BeEmpty("every expanded test of {0} is {1}", c.Name, outcome);
        }
    }

    [Then("the gate created at least one workspace under its TempDirFixture root for each expanded test of a case using {string}")]
    public void ThenWorkspacesWereCreated(string action)
    {
        var expanded = this.selected.Where(c => c.Actions.Contains(action))
            .Sum(c => Results(this.run!.MsTestTrx).Count(r => BelongsTo(r.Name, c.Name)));
        expanded.Should().BePositive("some {0} case uses {1}", "stage-h1", action);
        this.run!.FsRoot.Should().StartWith(Path.GetFullPath(Path.GetTempPath()), "with no root chosen the workspaces live under the OS temp directory");
        this.output.WriteLine($"{this.run.CreatedWorkspaces.Count} workspace(s) created under {this.run.FsRoot} for {expanded} test(s) using {action}");
        this.run.CreatedWorkspaces.Count.Should().BeGreaterThanOrEqualTo(expanded, "{0} creates the case's workspace under OPANET_E2E_FS_ROOT", action);
    }

    [Then("no workspace remains under that root afterwards")]
    public void ThenNoWorkspaceRemains() =>
        this.run!.RemainingAfterGate.Should().BeEmpty("case.end deletes every workspace its case registered (F-11, F-13)");

    [Then("the verifier exits 0 with no violation")]
    public void ThenTheVerifierPasses()
    {
        this.run!.Verifier.ExitCode.Should().Be(0, this.run.Verifier.Describe());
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

    [Then("every {string} test in the UnitTest TRX is {string}, including {string} and {string}")]
    public void ThenEveryGuardTestPasses(string type, string outcome, string first, string second)
    {
        var guard = ResultsWithClass(this.run!.UnitTestTrx).Where(r => r.Class == type).ToList();
        guard.Select(r => r.Name).Should().Contain([first, second]);
        guard.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty();
    }

    [Then("every action the {string} cases use is in {string} or is a BddSuite runtime action {string}")]
    public void ThenEveryActionIsImplemented(string tag, string _, string runtime)
    {
        var implemented = StaticStrings("OpaNet.Acceptance.OpaNetActions", "Implemented");
        var runtimeActions = StaticStrings("OpaNet.Acceptance.Ledger.LedgerReport", "RuntimeActions");
        var used = AllCases().Where(c => c.Tags.Contains(tag)).SelectMany(c => c.Actions.Select(action => (c.Name, Action: action))).ToList();
        used.Should().NotBeEmpty();
        used.Where(u => !implemented.Contains(u.Action) && !runtimeActions.Contains(u.Action)).Select(u => $"{u.Name}: {u.Action}")
            .Should().BeEmpty("no {0} case reaches a NotImplementedException stub", tag);

        // The exemption covers only the runner's own actions, never an opanet handler.
        var exempted = used.Select(u => u.Action).Where(action => !implemented.Contains(action)).Distinct().ToList();
        var runtimePrefix = runtime.TrimEnd('*');
        exempted.Should().OnlyContain(action => action == "wait" || action.StartsWith(runtimePrefix, StringComparison.Ordinal));
        this.output.WriteLine($"runtime actions used: {string.Join(", ", exempted)}");
    }

    [Then("{string} is closed and {string} is closed in the checked-out {string}")]
    public void ThenBothStagesAreClosed(string first, string second, string _)
    {
        Stage(first).IsClosed.Should().BeTrue();
        Stage(second).IsClosed.Should().BeTrue();
    }

    [Then("every test in the {string} TRX belongs to an {string} case of {string}")]
    public void ThenEveryTestBelongsToTheStages(string dll, string tag, string stages)
    {
        dll.Should().Be($"{MsTestProject}.dll");
        var ids = SplitList(stages);
        ids.Should().OnlyContain(id => Stage(id).IsClosed, "the gate's active set is the cases of the closed stages (D-19)");
        var cases = ids.SelectMany(id => ActiveStageCases(id, tag)).ToList();
        Results(this.run!.MsTestTrx).Where(r => !cases.Any(c => BelongsTo(r.Name, c.Name))).Select(r => r.Name)
            .Should().BeEmpty("the gate runs only the active {0} cases", stages);
    }

    [Then("the TRX holds no test that failed at {string}")]
    public void ThenNoFailureAt(string action) =>
        Results(this.run!.MsTestTrx)
            .Where(r => r.Outcome != "Passed" && (FailedAction.Match(r.Message ?? string.Empty).Groups["action"].Value == action ||
                (r.Message ?? string.Empty).Contains(action, StringComparison.Ordinal)))
            .Select(r => $"{r.Name}: {r.Message}")
            .Should().BeEmpty("generated runs give {0} its case identity (D-18)", action);

    [Then("the journal holds one distinct CaseKey per expanded test of that TRX")]
    public void ThenTheJournalMatchesTheTrx()
    {
        var executed = (int)Counters(this.run!.MsTestTrx).Attribute("executed")!;
        executed.Should().BePositive();
        var lines = File.ReadAllLines(this.run.Journal).Where(line => line.Length > 0).ToList();
        lines.Should().HaveCount(executed, "every executed test began its case").And.OnlyHaveUniqueItems("each expanded test has its own CaseKey");
        lines.Select(line => JsonDocument.Parse(line).RootElement.GetProperty("case").GetString()!)
            .Should().BeEquivalentTo(Results(this.run.MsTestTrx).Select(r => r.Name), "the journal names each expanded test");
    }

    // ---------------- ledger ----------------

    [Given("the checked-out {string} has {string} closed with a closedIn matching {string} and owes {int}")]
    public void GivenTheStageIsClosed(string _, string stage, string pattern, int owes)
    {
        var entry = Stage(stage);
        entry.IsClosed.Should().BeTrue();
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
    public void ThenItExitsAndPrints(int exitCode, string text)
    {
        var last = this.suiteruns[^1].Run;
        last.ExitCode.Should().Be(exitCode, last.Describe());
        last.StdOut.Should().Contain(text);
    }

    [Then("it printed {string}")]
    public void ThenItPrinted(string text) => this.suiteruns[^1].Run.StdOut.Should().Contain(text);

    [Then("every suiterun run exited {int}")]
    public void ThenEverySuiterunExited(int exitCode)
    {
        this.suiteruns.Should().NotBeEmpty();
        foreach (var (_, result) in this.suiteruns)
        {
            result.ExitCode.Should().Be(exitCode, result.Describe());
        }
    }

    [Then("every suiterun run exited {int} and {string} printed {string}")]
    public void ThenEverySuiterunExitedAndCheckPrinted(int exitCode, string args, string text)
    {
        this.ThenEverySuiterunExited(exitCode);
        this.suiteruns.Where(r => r.Args == args).Should().ContainSingle().Which.Run.StdOut.Should().Contain(text);
    }

    [Then("no dry run printed a {string} or {string} line")]
    public void ThenNoDryRunWouldWrite(string first, string second)
    {
        foreach (var (args, result) in this.DryRuns())
        {
            result.StdOut.Should().NotContain(first, args).And.NotContain(second, args);
        }
    }

    [Then("each dry run printed {string}")]
    public void ThenEachDryRunPrinted(string text)
    {
        foreach (var (args, result) in this.DryRuns())
        {
            result.StdOut.Should().Contain(text, args);
        }
    }

    private List<(string Args, ProcessRun Run)> DryRuns()
    {
        var dryRuns = this.suiteruns.Where(r => r.Args.Contains("--dry-run", StringComparison.Ordinal)).ToList();
        dryRuns.Should().NotBeEmpty();
        return dryRuns;
    }

    [Then("no suiterun run changed a file under {string}")]
    public void ThenNothingChanged(string _) =>
        HashLedgerTree().Should().Equal(this.treeBefore!, "a check and a dry run write nothing");

    [Then("{string} lists {string} in its cases")]
    public void ThenStageListsCase(string stage, string catalogId) => Stage(stage).Cases.Should().Contain(catalogId);

    [Then("{string} lists {string} in its cases and owes {int}")]
    public void ThenStageListsCaseAndOwes(string stage, string catalogId, int owes)
    {
        Stage(stage).Cases.Should().Contain(catalogId);
        Stage(stage).Owes.Should().Be(owes);
    }

    [Then("{string} owes {int}")]
    public void ThenStageOwes(string stage, int owes) => Stage(stage).Owes.Should().Be(owes);

    [Then("{string} in {string} carries {string} and {string} and not {string}")]
    public void ThenCaseCarries(string catalogId, string suite, string stage, string tag, string absent)
    {
        var c = AllCases().Where(x => x.File == suite && x.Tags.Contains(catalogId)).Should().ContainSingle().Subject;
        c.Tags.Should().Contain([stage, tag]).And.NotContain(absent);
    }

    // ---------------- H0 follows the closed stages ----------------

    [Given("the five H0 features named in D-19 are compiled into this project:")]
    public void GivenTheH0Features(Table table)
    {
        this.h0Features = table.Rows.Select(row => row["feature"]).Select(feature =>
            (feature, "Harness_Foundation_H0_" + string.Join('_', feature.Split('-').Select(w => char.ToUpperInvariant(w[0]) + w[1..])) + "Feature")).ToList();
        this.h0Features.Should().HaveCount(5);
        foreach (var (feature, name) in this.h0Features)
        {
            var type = typeof(H1CaseSwitchOnSteps).Assembly.GetType($"{H0FeatureNamespace}.{name}");
            type.Should().NotBeNull("{0}.feature is compiled into this project as {1}", feature, name);
            type!.GetMethods().Count(m => m.GetCustomAttributes().Any(a => a.GetType().Name == "TestMethodAttribute"))
                .Should().BePositive("{0} has scenarios", feature);
        }
    }

    [When("this project's {string} runs those five features")]
    public async Task WhenTheH0FeaturesRun(string _)
    {
        var fixture = this.Own(new TempDirFixture());
        this.h0Results = fixture.Path;
        var filter = string.Join('|', this.h0Features.Select(f => $"FullyQualifiedName~{H0FeatureNamespace}.{f.Class}."));
        var info = TestStartInfo(RepoPath("tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj"), "OpaNet.E2E.Tests", this.h0Results, filter);

        // Stage 5.7 (D-28 (8) (b)): OpaNet.E2E.Tests runs only when opted in; the filter keeps this child to the five H0 features.
        info.ArgumentList.Add("-p:OpaNetRunE2E=true");
        info.Environment.Remove(JournalVariable);
        info.Environment.Remove(AcceptanceBinding.FsRootVariable);
        this.h0Run = await RunAsync(info, NestedE2ETimeout);
        this.output.WriteLine($"{this.h0Run.Command} -> exit {this.h0Run.ExitCode}");
    }

    [Then("that run exits 0 and every scenario of each of the five features is {string}")]
    public void ThenEveryH0ScenarioPasses(string outcome)
    {
        this.h0Run!.ExitCode.Should().Be(0, this.h0Run.Describe());
        var trx = XDocument.Load(Directory.GetFiles(this.h0Results!, "*.trx", SearchOption.AllDirectories).Should().ContainSingle().Subject);
        var results = ResultsWithClass(trx);
        foreach (var (feature, name) in this.h0Features)
        {
            var mine = results.Where(r => r.Class == $"{H0FeatureNamespace}.{name}").ToList();
            mine.Should().NotBeEmpty("{0} ran", feature);
            mine.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty(feature);
            this.output.WriteLine($"{feature}: {mine.Count} scenario(s) {outcome}");
        }

        // Stage 5.7 (D-28 (8) (a)): the filtered child must not start any other part of the suite.
        var classes = results.Select(r => r.Class).Distinct().ToList();
        classes.Should().BeSubsetOf(this.h0Features.Select(f => $"{H0FeatureNamespace}.{f.Class}"), "the child's --filter keeps it to the five H0 features");
        this.output.WriteLine($"child TRX: {results.Count} result(s) in {classes.Count} class(es), all {outcome}");
    }

    [Then("the cases tagged {string} are exactly the cases of {string} and {string}, {int} cases")]
    public void ThenActiveCasesAreTheClosedStages(string tag, string first, string second, int count)
    {
        var all = AllCases();
        var tagged = all.Where(c => c.Tags.Contains(tag)).Select(c => c.Key).ToList();
        var stages = SplitList(first).Concat(SplitList(second)).ToList();
        var ofStages = all.Where(c => stages.Any(c.Tags.Contains)).Select(c => c.Key).ToList();
        tagged.Should().BeEquivalentTo(ofStages).And.HaveCount(count);
    }

    [Then("the cases tagged both {string} and {string} are those cases except {string}, {int} cases")]
    public void ThenGateCasesAreTheActiveCasesExcept(string tag, string gateTag, string except, int count)
    {
        var excepted = SplitList(except).ToList();
        var active = AllCases().Where(c => c.Tags.Contains(tag)).ToList();
        var outside = active.Where(c => excepted.Any(c.Tags.Contains)).ToList();
        outside.Should().HaveCount(excepted.Count, "each of {0} is one {1} case", except, tag);
        outside.Should().OnlyContain(c => !c.Tags.Contains(gateTag), "{0} are the {1} cases off the {2} runner", except, tag, gateTag);
        active.Where(c => c.Tags.Contains(gateTag)).Select(c => c.Key)
            .Should().BeEquivalentTo(active.Except(outside).Select(c => c.Key)).And.HaveCount(count);
    }

    [Then("the gate's {string} TRX executed {int} tests and the verifier counts {int} TRX results and {string} {int}")]
    public void ThenTheGateCounts(string dll, int executed, int trxResults, string field, int ledgerCases)
    {
        dll.Should().Be($"{MsTestProject}.dll");
        ((int)Counters(this.run!.MsTestTrx).Attribute("executed")!).Should().Be(executed);
        ((int)this.run.Verification!["trxResults"]!).Should().Be(trxResults);
        ((int)this.run.Verification[field]!).Should().Be(ledgerCases);
    }

    [Then("the harness stages {string} owe {string}")]
    public void ThenTheHarnessOwes(string stages, string owes) =>
        SplitList(stages).Select(id => Stage(id).Owes.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Should().Equal(SplitList(owes));

    // ---------------- StepReader (D-20) ----------------

    [Given("a {string} step with name {string}")]
    public void GivenAStep(string action, string name)
    {
        this.stepRequestFirst = (action, name);
    }

    [Given("the nine D-20 step markers {string}")]
    public void GivenTheMarkers(string markers)
    {
        this.markers.AddRange(SplitList(markers));
        this.markers.Should().HaveCount(9).And.OnlyHaveUniqueItems();
    }

    [When("StepReader.For reads the step with all nine markers added")]
    public void WhenStepReaderReadsTheMarkers()
    {
        var reader = this.ReadStep(null);
        this.firstReadName = (string?)AcceptanceBinding.Call(reader, "Text", "name");
    }

    [When("StepReader.For reads the step with the nine markers and {string} added")]
    public void WhenStepReaderReadsAnExtraKey(string key)
    {
        try
        {
            this.ReadStep(key);
            this.rejectedReads.Add((key, null));
        }
        catch (Exception exception)
        {
            this.rejectedReads.Add((key, exception));
        }
    }

    [Then("the first read succeeds and reads name {string}")]
    public void ThenTheFirstReadSucceeds(string name) => this.firstReadName.Should().Be(name);

    [Then("each of the other reads throws ActionException naming only its added key as an unknown parameter")]
    public void ThenEachExtraKeyIsRejected()
    {
        this.rejectedReads.Select(r => r.Key).Should().Equal("__origin", "__testIndex", "__examplesRow");
        foreach (var (key, error) in this.rejectedReads)
        {
            error.Should().NotBeNull("StepReader rejects {0}, a key BddSuite never puts on a step", key);
            AcceptanceBinding.IsActionException(error!).Should().BeTrue("{0}: {1}", key, error);
            error!.Message.Should().Contain($"unknown parameter(s) '{key}';", "the message names {0} alone", key);
        }
    }

    // ---------------- helpers ----------------

    private static Lazy<Task<GateRun>> NewGate() => new(RunGateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    // The gate on this leg: MsTest with its own filter, then AcceptanceGuardTests (which writes acceptance-expected.json
    // beside the journal), then the verifier over both, with OPANET_E2E_FS_ROOT on a fresh, watched TempDirFixture.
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
                var info = TestStartInfo(RepoPath($"{BindingsDirectory}/{MsTestProject}/{MsTestProject}.csproj"), MsTestProject, results, null);
                info.Environment[JournalVariable] = journal;
                info.Environment[AcceptanceBinding.FsRootVariable] = fsRoot;
                msTest = await RunAsync(info, ProcessTimeout);
            }

            var remaining = Directory.EnumerateFileSystemEntries(fsRoot).ToList();

            var unitInfo = TestStartInfo(RepoPath($"{BindingsDirectory}/{UnitTestProject}/{UnitTestProject}.csproj"), UnitTestProject, results, $"FullyQualifiedName~{GuardTests}.");
            unitInfo.Environment[JournalVariable] = journal;
            var unitTest = await RunAsync(unitInfo, ProcessTimeout);

            var verifierInfo = NewStartInfo("pwsh");
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/verify-acceptance-run.ps1"), "-ResultsDirectory", results })
            {
                verifierInfo.ArgumentList.Add(arg);
            }

            var verifier = await RunAsync(verifierInfo, ProcessTimeout);
            return new GateRun(root, results, journal, fsRoot, msTest, unitTest, verifier, ParseLastJsonObject(verifier.StdOut)?.AsObject(),
                FindTrx(results, $"{MsTestProject}.dll"), FindTrx(results, $"{UnitTestProject}.dll"), created.Keys.ToList(), remaining);
        }
        catch
        {
            root.Dispose();
            throw;
        }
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

    private static List<LedgerCaseInfo> ActiveStageCases(string stage, string tag) =>
        AllCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains(tag)).ToList();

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

    private static HashSet<string> StaticStrings(string typeName, string property) =>
        ((IEnumerable)AcceptanceBinding.Type(typeName).GetProperty(property, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!)
            .Cast<string>().ToHashSet(StringComparer.Ordinal);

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

    private static XElement Counters(XDocument trx) => trx.Descendants(XName.Get("Counters", TrxNamespace)).Single();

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

    private object ReadStep(string? extraKey)
    {
        var (action, name) = ((string, string))this.stepRequestFirst!;
        var yaml = $"name: {name}\n__provenance: case step 1\n__stepId: s/0\n__stepFile: suite.yml\n__stepPointer: /cases/0/steps/0\n" +
            "__keyword: given\n__sentence: a workspace\n__row: { a: 1 }\n__rowIndex: 1\n__rowCount: 2\n";
        var keys = Regex.Matches(yaml, @"^(__\w+):", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        keys.Should().BeEquivalentTo(this.markers, "the step carries exactly the nine D-20 markers");
        if (extraKey is not null)
        {
            yaml += $"{extraKey}: 0\n";
        }

        var request = AcceptanceBinding.FakeRequest(action, yaml);
        return AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", request, null)!;
    }

    private T Own<T>(T disposable)
        where T : IDisposable
    {
        this.disposables.Add(disposable);
        return disposable;
    }

    private sealed record LedgerCaseInfo(string File, string Name, List<string> Tags, List<string> Actions)
    {
        public string Key => $"{this.File}#{this.Name}";
    }

    private sealed record StageInfo(bool IsClosed, string? ClosedIn, int Owes, List<string> Cases);

    private sealed record GateRun(
        TempDirFixture Root,
        string Results,
        string Journal,
        string FsRoot,
        ProcessRun MsTest,
        ProcessRun UnitTest,
        ProcessRun Verifier,
        JsonObject? Verification,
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
