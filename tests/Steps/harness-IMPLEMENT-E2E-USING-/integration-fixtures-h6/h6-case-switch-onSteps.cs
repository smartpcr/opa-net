// -----------------------------------------------------------------------
// <copyright file="h6-case-switch-onSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.integration_fixtures_h6;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Conformance;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>h6-case-switch-on.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Integration Fixtures
/// H6", Stage 7.4 H6 Case Switch On). The gate scenarios share one run of the real gate per test run: the built
/// <c>OpaNet.Acceptance.MsTest</c> and <c>OpaNet.Acceptance.UnitTest</c>, each with its own default filter, as child
/// <c>dotnet test --no-build</c> processes with the journal and a TempDirFixture <c>OPANET_E2E_FS_ROOT</c>, then
/// <c>scripts/verify-acceptance-run.ps1</c>. The ledger and fixture scenarios run the built <c>suiterun</c>,
/// <c>GuardSuite</c>, <c>GuardRules</c> and <c>git</c> over the checkout read-only; the authz workload scenario calls
/// <c>ConformanceCorpus</c> and <c>AuthzWorkloadTests</c> in-process. Nothing is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H6CaseSwitchOnSteps
{
    private const string FeatureTitle = "integration_fixtures_h6_h6_case_switch_on";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string UnitTestNamespace = "OpaNet.Acceptance.UnitTest.";
    private const string GuardRulesType = "OpaNet.Acceptance.UnitTest.GuardRules";
    private const string GuardSuiteType = "OpaNet.Acceptance.UnitTest.GuardSuite";
    private const string LedgerCaseType = "OpaNet.Acceptance.Ledger.LedgerCase";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string ManifestFile = "acceptance-expected.json";
    private const string JournalFile = "acceptance-executed.jsonl";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string Baselines = "testdata/harness-baselines";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(45);

    private static Lazy<Task<GateRun>> gate = NewGate();

    private readonly IReqnrollOutputHelper output;
    private readonly List<(string Args, ProcessRun Run)> suiteruns = [];

    private List<LedgerCaseInfo> selected = [];
    private GateRun? run;
    private Dictionary<string, string>? treeBefore;
    private IReadOnlyList<ConformanceCase>? authz;
    private List<(string Case, string Path)> sources = [];
    private int gatePart;

    public H6CaseSwitchOnSteps(IReqnrollOutputHelper output) => this.output = output;

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(H6CaseSwitchOnSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterFeature]
    public static void DisposeRun()
    {
        if (gate.IsValueCreated && gate.Value.IsCompletedSuccessfully)
        {
            gate.Value.Result.Root.Dispose();
        }

        gate = NewGate();
    }

    // ---------------- H6 integration cases pass ----------------

    [Given("the active {string} cases are exactly {string}, each tagged {string}")]
    public void GivenTheActiveCasesAreExactly(string stage, string catalogIds, string tag)
    {
        this.selected = ActiveStageCases(stage);
        this.output.WriteLine($"{this.selected.Count} active {stage} case(s): {string.Join(", ", this.selected.Select(c => $"{c.CatalogId} {c.Name}"))}");
        this.selected.Select(c => c.CatalogId).Should().BeEquivalentTo(SplitList(catalogIds));
        this.selected.Should().OnlyContain(c => c.Tags.Contains(tag), "every active {0} case runs on the {1}", stage, tag);
    }

    [Given("{string} are each tagged {string} and not {string}")]
    public void GivenCasesAreEachTagged(string catalogIds, string tags, string absent)
    {
        foreach (var id in SplitList(catalogIds))
        {
            var c = CasesOf(id).Should().ContainSingle("{0} is one case", id).Subject;
            c.Tags.Should().Contain(SplitList(tags)).And.NotContain(SplitList(absent));
            this.output.WriteLine($"{c.Key}: [{string.Join(", ", c.Tags)}]");
        }
    }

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

    [Then("the gate's journal names every expanded row the gate manifest lists for those cases")]
    public void ThenTheJournalNamesEveryRow()
    {
        var manifest = ReadJson(Path.Combine(this.run!.Results, ManifestFile));
        var journal = File.ReadAllLines(Path.Combine(this.run.Results, JournalFile))
            .Where(l => l.Trim().Length > 0)
            .Select(l => RowKey(JsonNode.Parse(l)!.AsObject()))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var c in this.selected)
        {
            var rows = manifest["expectedCaseRows"]!.AsArray().Select(r => r!.AsObject())
                .Where(r => (string?)r["catalogId"] == c.CatalogId && (string?)r["case"] == c.Name).Select(RowKey).ToList();
            rows.Should().NotBeEmpty("the gate manifest lists {0}", c.Key);
            rows.Where(r => !journal.Contains(r)).Should().BeEmpty("case.begin journals every row of {0}, run in a workspace under the gate's OPANET_E2E_FS_ROOT", c.Key);
            this.output.WriteLine($"{c.CatalogId}: {rows.Count} row(s) journaled");
        }
    }

    [Then("no {string} test is in the gate's acceptance TRX")]
    public void ThenNoTestIsOnTheGate(string catalogIds)
    {
        var results = Results(this.run!.MsTestTrx);
        foreach (var id in SplitList(catalogIds))
        {
            var names = CasesOf(id).Select(c => c.Name).ToList();
            names.Should().NotBeEmpty("{0} is in the suites", id);
            results.Where(r => names.Any(n => BelongsTo(r.Name, n))).Select(r => r.Name).Should().BeEmpty("{0} is pending, so the gate never runs it", id);
        }
    }

    [Then("every {string} test in the UnitTest TRX is {string}, including {string}")]
    public void ThenEveryClassTestPassesIncluding(string classes, string outcome, string method) =>
        this.ClassResults(this.run!.UnitTestTrx, classes, outcome).Select(r => r.Name).Should().Contain(method);

    [Then("every {string} test in the UnitTest TRX is {string}")]
    public void ThenEveryClassTestPasses(string classes, string outcome) => this.ClassResults(this.run!.UnitTestTrx, classes, outcome);

    // ---------------- authz workload ----------------

    [Given("the cases of ConformanceCorpus.Load of {string}")]
    public void GivenTheAuthzCases(string source) =>
        this.authz = ConformanceCorpus.Load(Enum.Parse<ConformanceSource>(source));

    [When("AuthzWorkloadTests reads the six cases")]
    public void WhenAuthzWorkloadTestsReads()
    {
        this.authz.Should().NotBeNull().And.HaveCount(6);
        foreach (var c in this.authz!)
        {
            this.output.WriteLine($"{c.Index} {c.Id}: {c.File}, {c.Modules.Count} module(s), query {c.Query}");
        }
    }

    [Then("the ids are {string}")]
    public void ThenTheIdsAre(string ids) => this.authz!.Select(c => c.Id).Should().Equal(SplitList(ids));

    [Then("each case has the one module {string} calling {string} and the query {string}")]
    public void ThenEachModuleIsUpstreams(string package, string builtin, string query)
    {
        foreach (var c in this.authz!)
        {
            var module = c.Modules.Should().ContainSingle("{0} has one module", c.Id).Subject.ReplaceLineEndings("\n");
            module.Should().StartWith($"package {package}\n").And.Contain($"\t{builtin}(authz.path, input.path)\n").And.Contain("import data.restauthz.tokens");
            c.Query.Should().Be(query);
            c.WantError.Should().BeNull();
            c.WantErrorCode.Should().BeNull();
        }

        this.authz!.Select(c => c.Modules[0]).Distinct().Should().ContainSingle("every case shares upstream's one policy");
    }

    [Then("the datasets hold {int} tokens each, with {string} paths per token")]
    public void ThenTheDatasetsHold(int count, string paths)
    {
        var expected = SplitList(paths).Select(int.Parse).ToList();
        expected.Should().HaveCount(this.authz!.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            var c = this.authz[i];
            var tokens = c.Data!.Get("restauthz").Should().BeOfType<RegoObject>().Subject.Get("tokens").Should().BeOfType<RegoObject>().Subject;
            tokens.Count.Should().Be(count, "{0} holds {1} tokens", c.Id, count);
            for (var t = 0; t < count; t++)
            {
                var token = tokens.Get($"token-{t}").Should().BeOfType<RegoObject>().Subject;
                token.Get("authz_profiles").Should().BeOfType<RegoArray>().Which.Count.Should().Be(expected[i], "{0} token-{1}", c.Id, t);
            }

            this.output.WriteLine($"{c.Id}: {count} tokens x {expected[i]} paths");
        }
    }

    [Then("the {string} cases want x false and the {string} cases want x true")]
    public void ThenTheCasesWant(string forbid, string allow)
    {
        foreach (var c in this.authz!)
        {
            (c.Id.StartsWith(forbid, StringComparison.Ordinal) || c.Id.StartsWith(allow, StringComparison.Ordinal)).Should().BeTrue("{0} is a forbid or an allow case", c.Id);
            var want = c.WantResult.Should().ContainSingle().Subject;
            ((RegoValue)want).Should().Be(RegoObject.FromStringKeys([new("x", RegoBoolean.Of(c.Id.StartsWith(allow, StringComparison.Ordinal)))]), c.Id);
        }
    }

    [Then("a second Load returns the same instance")]
    public void ThenASecondLoadIsTheSame() => ConformanceCorpus.Load(ConformanceSource.Authz).Should().BeSameAs(this.authz);

    [Then("every AuthzWorkloadTests test method passes in-process, each data row included")]
    public void ThenEveryAuthzWorkloadTestPasses()
    {
        var methods = typeof(AuthzWorkloadTests).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<TestMethodAttribute>() is not null).ToList();
        methods.Should().NotBeEmpty();
        var calls = 0;
        foreach (var method in methods)
        {
            var rows = method.GetCustomAttributes<DataRowAttribute>().Select(r => r.Data).ToList();
            if (rows.Count == 0)
            {
                rows.Add([]);
            }

            foreach (var args in rows)
            {
                try
                {
                    method.Invoke(new AuthzWorkloadTests(), args);
                }
                catch (TargetInvocationException exception) when (exception.InnerException is not null)
                {
                    throw exception.InnerException;
                }

                calls++;
            }
        }

        this.output.WriteLine($"AuthzWorkloadTests: {methods.Count} method(s), {calls} call(s) passed");
    }

    // ---------------- escalation and ledger ----------------

    [Given("the {string} row of {string} records the answer {string} to {string}")]
    public void GivenTheDecisionRecordsTheAnswer(string decision, string document, string answer, string question)
    {
        var row = File.ReadAllLines(RepoPath(document)).Should().ContainSingle(l => l.StartsWith($"| {decision} |", StringComparison.Ordinal)).Subject;
        row.Should().Contain(question).And.Contain(answer).And.Contain("AUTH-013").And.Contain("AUTH-014");
        this.treeBefore = HashTree("tests/bdd", RepoPath(BindingsDirectory));
    }

    [When("the built {string} runs over the checkout")]
    public async Task WhenSuiterunRuns(string command)
    {
        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        args[0].Should().Be("suiterun");
        this.treeBefore ??= HashTree("tests/bdd", RepoPath(BindingsDirectory));
        var dll = RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        var result = await RunAsync(StartInfo(DotnetCommand(), RepoRoot, [dll, .. args.Skip(1)]), ProcessTimeout);
        this.output.WriteLine(result.Describe());
        this.suiteruns.Add((string.Join(' ', args.Skip(1)), result));
    }

    [Then("every suiterun run exits 0, printing {string}, {string} and {string}")]
    public void ThenEverySuiterunPasses(string a, string b, string c)
    {
        this.suiteruns.Should().HaveCount(2);
        this.suiteruns.Should().OnlyContain(r => r.Run.ExitCode == 0, string.Join("\n", this.suiteruns.Select(r => r.Run.Describe())));
        var all = string.Join('\n', this.suiteruns.Select(r => r.Run.StdOut));
        all.Should().Contain(a).And.Contain(b).And.Contain(c);
    }

    [Then("{string} is closed and owes {int}")]
    public void ThenStageClosedOwes(string stage, int owes)
    {
        this.ThenStageOwes(stage, owes);
        var entry = Stage(stage);
        entry.IsClosed.Should().BeTrue("{0} is closed", stage);
        entry.ClosedIn.Should().MatchRegex("^pr-[0-9]+$");
        ActiveStageCases(stage).Should().HaveCount(owes, "every {0} case is active", stage);
        this.output.WriteLine($"{stage}: closed in {entry.ClosedIn}, owes {entry.Owes}");
    }

    [Then("{string} of {string} are each {string} in {string} and not in {string}")]
    public void ThenCasesArePendingIn(string catalogIds, string suite, string state, string stage, string absent)
    {
        foreach (var id in SplitList(catalogIds))
        {
            var c = CasesOf(id).Should().ContainSingle().Subject;
            c.File.Should().Be(suite);
            c.Tags.Should().Contain(new[] { state, stage }).And.NotContain(absent).And.NotContain("active");
        }
    }

    [Then("{string} owes {int}, needs {string} and lists {string}")]
    public void ThenStageOwesNeedsLists(string stage, int owes, string needs, string catalogIds)
    {
        this.ThenStageOwes(stage, owes);
        var entry = Stage(stage);
        entry.Needs.Should().Contain(needs);
        entry.Cases.Should().Contain(SplitList(catalogIds));
        entry.IsClosed.Should().BeFalse("{0} is a product stage still to come", stage);
    }

    [Then("the HC-23 move table of {string} has {int} rows, row {int} starting {string} and row {int} starting {string}")]
    public void ThenTheMoveTableHasRows(string document, int rows, int first, string firstRow, int second, string secondRow)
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
        table[first - 1].Should().StartWith(firstRow);
        table[second - 1].Should().StartWith(secondRow);
    }

    [Then("the commit that closed {string} left {string} byte-identical to its first parent on main")]
    public async Task ThenTheClosingCommitLeftBaselines(string stage, string relative)
    {
        var closedIn = Stage(stage).ClosedIn;
        closedIn.Should().NotBeNull();
        var log = await Git("log", "--first-parent", "--format=%H", $"-SclosedIn: {closedIn}", "--", "tests/bdd/stages.yaml");
        var commit = log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Should().NotBeEmpty("a commit sets closedIn: {0}", closedIn).And.Subject.Last();
        var diff = await Git("diff", "--name-only", $"{commit}^1", commit, "--", relative);
        diff.Trim().Should().BeEmpty("{0} ({1}) changes no file under {2}", commit, closedIn, relative);
        var before = (await Git("rev-parse", $"{commit}^1:{relative}")).Trim();
        before.Should().MatchRegex("^[0-9a-f]{40,64}$");
        (await Git("rev-parse", $"{commit}:{relative}")).Trim().Should().Be(before, "{0}'s {1} tree is its first parent's", commit, relative);
        this.output.WriteLine($"{stage} closed by {commit} ({closedIn}): {relative} unchanged from {commit}^1");
    }

    [Then("the checkout's {string} is byte-identical to main's")]
    public async Task ThenTheBaselinesMatchMain(string relative)
    {
        string? main = null;
        foreach (var candidate in new[] { "origin/main", "main" })
        {
            if ((await RunAsync(StartInfo("git", RepoRoot, ["rev-parse", "--verify", "--quiet", candidate + "^{commit}"]), ProcessTimeout)).ExitCode == 0)
            {
                main = candidate;
                break;
            }
        }

        main.Should().NotBeNull("the checkout has origin/main or main (actions/checkout fetch-depth: 0)");
        var baseCommit = (await Git("merge-base", "HEAD", main!)).Trim();
        Directory.GetFiles(RepoPath(relative), "*", SearchOption.AllDirectories).Should().NotBeEmpty();
        (await Git("diff", "--name-only", baseCommit, "--", relative)).Trim().Should().BeEmpty("the checkout changes nothing under {0} from {1}", relative, main);
        (await Git("ls-files", "--others", "--exclude-standard", "--", relative)).Trim().Should().BeEmpty("nothing untracked is under {0}", relative);
        this.output.WriteLine($"{relative}: identical to {main} at merge-base {baseCommit}");
    }

    [Then("no suiterun run changed a file under {string}")]
    public void ThenNothingChanged(string _)
    {
        this.suiteruns.Should().NotBeEmpty();
        HashTree("tests/bdd", RepoPath(BindingsDirectory)).Should().Equal(this.treeBefore!, "a ledger check and report write nothing");
    }

    // ---------------- fixtures come from the tree ----------------

    [Given("the active {string} cases of the checked-out suites")]
    public void GivenTheActiveStageCases(string stage)
    {
        this.selected = ActiveStageCases(stage);
        this.selected.Should().NotBeEmpty();
        this.ThenStageOwes(stage, this.selected.Count);
    }

    [When("GuardRules collects their {string} sources as AcceptanceGuardTests walks them")]
    public void WhenGuardRulesCollects(string action)
    {
        action.Should().Be("fixture.copy");
        var keys = this.selected.Select(c => (c.File, c.Name)).ToHashSet();
        this.sources = [];
        foreach (var suite in GuardSuites().Where(s => this.selected.Any(c => c.File == s.File)))
        {
            foreach (var source in (IEnumerable)AcceptanceBinding.CallStatic(GuardRulesType, "FixtureCopySources", suite.Suite, AnyCase())!)
            {
                var name = (string)AcceptanceBinding.Get(AcceptanceBinding.Get(source, "Case")!, "Name")!;
                if (keys.Contains((suite.File, name)))
                {
                    this.sources.Add(($"{suite.File}#{name}", (string)AcceptanceBinding.Get(source, "Path")!));
                }
            }
        }

        this.output.WriteLine(string.Join('\n', this.sources.Distinct().Select(s => $"{s.Case}: {s.Path}")));
    }

    [Then("every one of those cases copies at least one source")]
    public void ThenEveryCaseCopies() =>
        this.selected.Select(c => c.Key).Where(k => this.sources.All(s => s.Case != k)).Should().BeEmpty("every active H6 case copies its fixtures");

    [Then("every source is under {string} and exists in the checkout")]
    public void ThenEverySourceIsUnder(string prefix)
    {
        this.sources.Should().NotBeEmpty();
        this.sources.Where(s => !s.Path.StartsWith(prefix, StringComparison.Ordinal)).Should().BeEmpty();
        this.sources.Where(s => !Exists(s.Path)).Should().BeEmpty();
    }

    [Then("GuardRules' {string} rule reports 0 violations over every committed suite")]
    public void ThenTheGuardRuleHolds(string rule)
    {
        var suites = GuardSuites();
        var array = Array.CreateInstance(AcceptanceBinding.Type(GuardSuiteType), suites.Count);
        for (var i = 0; i < suites.Count; i++)
        {
            array.SetValue(suites[i].Suite, i);
        }

        Func<string, bool> exists = Exists;
        Strings(AcceptanceBinding.CallStatic(GuardRulesType, rule, array, exists)).Should().BeEmpty();
        this.output.WriteLine($"{rule}: 0 violation(s) over {suites.Count} suite(s)");
    }

    // ---------------- gate executed exactly the active set ----------------

    [Given("{string} are closed in the checked-out {string}")]
    public void GivenStagesClosed(string stages, string file)
    {
        File.Exists(RepoPath(file)).Should().BeTrue();
        foreach (var id in SplitList(stages))
        {
            Stage(id).IsClosed.Should().BeTrue("{0} is closed", id);
        }
    }

    [Given("the gate part of the {string} owes is every active gate case")]
    public void GivenTheGatePart(string stages)
    {
        var ids = SplitList(stages);
        var all = AllCases();
        var part = all.Where(c => c.Tags.Contains("gate") && c.Tags.Any(ids.Contains)).Select(c => (c.File, c.CatalogId)).ToHashSet();
        var active = all.Where(c => c.Tags.Contains("gate") && c.Tags.Contains("active")).Select(c => (c.File, c.CatalogId)).ToHashSet();
        part.Should().BeEquivalentTo(active, "every gate case of a closed harness stage is active and no product stage has switched on");
        this.gatePart = part.Count;
        this.gatePart.Should().BePositive();
        this.output.WriteLine($"gate part of the {stages} owes: {this.gatePart} ledger case(s)");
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
        ((string?)this.run.Verification["selection"]).Should().Be("gate");
        JsonStrings(this.run.Verification["violations"]).Should().BeEmpty();
    }

    [Then("its {string} and {string} equal the gate part of those owes")]
    public void ThenTheCountsEqualTheGatePart(string a, string b)
    {
        foreach (var name in new[] { a, b })
        {
            ((int?)this.run!.Verification![name]).Should().Be(this.gatePart, name);
        }
    }

    [Then("its journal and TRX {string}, {string} and {string} lists and its {string} list are all empty")]
    public void ThenTheListsAreEmpty(string a, string b, string c, string failed)
    {
        var verification = this.run!.Verification!;
        foreach (var set in new[] { "caseRows", "trxTests" })
        {
            foreach (var name in new[] { a, b, c })
            {
                verification[set]![name].Should().BeOfType<JsonArray>().Which.Should().BeEmpty("{0}.{1}", set, name);
            }
        }

        verification[failed].Should().BeOfType<JsonArray>().Which.Should().BeEmpty(failed);
    }

    // ---------------- helpers ----------------

    private static Lazy<Task<GateRun>> NewGate() => new(RunGateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    // The gate on this leg: MsTest and UnitTest with their own default filters (UnitTest's AcceptanceGuardTests writes
    // acceptance-expected.json beside the journal), then the verifier over both. Case workspaces go under a TempDirFixture.
    private static async Task<GateRun> RunGateAsync()
    {
        var root = new TempDirFixture();
        try
        {
            var results = root.Combine("results");
            var fsRoot = root.Combine("fsroot");
            Directory.CreateDirectory(results);
            Directory.CreateDirectory(fsRoot);
            var journal = Path.Combine(results, JournalFile);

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

    private void ThenStageOwes(string stage, int owes)
    {
        Stage(stage).Owes.Should().Be(owes, "stages.yaml: {0} owes", stage);
        AllCases().Count(c => c.Tags.Contains(stage)).Should().Be(owes, "{0} owes the number of cases tagged with it", stage);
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

    private static string RowKey(JsonObject row) => $"{(string?)row["suite"]}|{(string?)row["case"]}|{row["row"]?.ToJsonString() ?? "null"}";

    private static List<(string File, object Suite)> GuardSuites() =>
        Directory.GetFiles(RepoPath("tests/bdd/suites"), "*.yml").Order(StringComparer.Ordinal)
            .Select(path => (Path.GetFileName(path), AcceptanceBinding.CallStatic(GuardSuiteType, "Parse", Path.GetFileNameWithoutExtension(path), File.ReadAllText(path))!))
            .ToList();

    /// <summary>A <c>Func&lt;LedgerCase, bool&gt;</c> over the binding's own <c>LedgerCase</c> type that selects every case.</summary>
    private static Delegate AnyCase()
    {
        var caseType = AcceptanceBinding.Type(LedgerCaseType);
        return Expression.Lambda(typeof(Func<,>).MakeGenericType(caseType, typeof(bool)), Expression.Constant(true), Expression.Parameter(caseType, "testCase")).Compile();
    }

    private static bool Exists(string relative) => File.Exists(RepoPath(relative)) || Directory.Exists(RepoPath(relative));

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
                    Strings(AcceptanceBinding.Get(tags, "Tags"))));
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
                catch (System.Text.Json.JsonException)
                {
                }
            }
        }

        return null;
    }

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static async Task<string> Git(params string[] args)
    {
        var result = await RunAsync(StartInfo("git", RepoRoot, args), ProcessTimeout);
        result.ExitCode.Should().Be(0, result.Describe());
        return result.StdOut;
    }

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

    // --no-build: built in this configuration by this project's build-order references. No --filter, so each project
    // runs its own default gate filter. OpaNetRunE2E as an environment variable would become an MSBuild property of
    // every child (D-28 (8) (c)), so it and the other build switches are stripped.
    private static ProcessStartInfo TestStartInfo(string projectFile, string trxName, string results)
    {
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);
        var info = StartInfo(DotnetCommand(), RepoRoot,
        [
            "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
            "--logger", $"trx;LogFileName={trxName}.trx", "--results-directory", results, "-nodeReuse:false",
        ]);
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

    private sealed record LedgerCaseInfo(string File, string Name, string? CatalogId, List<string> Tags)
    {
        public string Key => $"{this.File}#{this.Name}";
    }

    private sealed record StageInfo(bool IsClosed, string? ClosedIn, int Owes, List<string> Needs, List<string> Cases);

    private sealed class LedgerView(object ledger)
    {
        public object? Find(string id) => AcceptanceBinding.Call(ledger, "Find", id);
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

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }
}
