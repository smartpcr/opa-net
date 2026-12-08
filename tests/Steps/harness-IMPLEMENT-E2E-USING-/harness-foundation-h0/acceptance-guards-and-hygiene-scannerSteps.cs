// -----------------------------------------------------------------------
// <copyright file="acceptance-guards-and-hygiene-scannerSteps.cs" company="Microsoft Corp.">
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
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>acceptance-guards-and-hygiene-scanner.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Harness Foundation H0", Stage 1.5 Acceptance Guards and Hygiene Scanner). The built
/// <c>OpaNet.Acceptance.UnitTest</c> (<c>GuardRules</c>, <c>AcceptanceGuardTests</c>), with <c>OpaNet.Acceptance</c>
/// and <c>suiterun</c> (<c>AcceptanceExpected</c>), and the built <c>OpaNet.Syntax.Tests</c> (<c>TestHygieneTests</c>)
/// are each loaded in their own <see cref="AssemblyLoadContext"/> (this project keeps the binding's YamlDotNet and
/// JsonSchema.Net ranges out of its graph, NU1608). The contexts share MSTest with this process, so the real test
/// methods run in-process with a <see cref="RecordingTestContext"/>. <c>HygieneScanner</c> lives in
/// <c>OpaNet.TestFixtures</c>, which this project references, and is reached by name.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class AcceptanceGuardsAndHygieneScannerSteps
{
    private const string FeatureTitle = "harness_foundation_h0_acceptance_guards_and_hygiene_scanner";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string GuardRulesType = "OpaNet.Acceptance.UnitTest.GuardRules";
    private const string GeneratedClass = "OpaNet.Acceptance.Suites.Suite_Expected";
    private const string ProbeFile = "HygieneProbe.cs";
    private const string HeadShaType = "OpaNet.Acceptance.Cli.Ledger.HeadSha";

    private readonly List<IDisposable> disposables = [];

    // In-memory guard documents.
    private readonly List<StageModel> stages = [];
    private readonly List<CaseModel> cases = [];
    private string suiteName = "guards";
    private bool suiteTeardown;
    private HashSet<string> implemented = new(StringComparer.Ordinal);
    private HashSet<string> files = new(StringComparer.Ordinal);
    private List<string> violations = [];

    // ci-only reflection rule.
    private Assembly? unitTestAssembly;
    private readonly List<(string Name, string[] Categories)> classList = [];
    private List<string> assemblyClassNames = [];
    private List<string> assemblyFindings = [];
    private List<string> listFindings = [];
    private Dictionary<string, string[]> assemblyCategories = [];

    // AcceptanceExpected.
    private readonly List<(string TestClass, string DisplayName, string[] Categories)> methods = [];
    private readonly Dictionary<string, object> expected = new(StringComparer.Ordinal);

    // HeadSha (D-12).
    private readonly Dictionary<string, string> headEnv = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> headFiles = new(StringComparer.Ordinal);
    private readonly List<(string Run, Dictionary<string, string> Env, string? GitHead)> headRuns = [];
    private readonly Dictionary<string, string?> headResults = new(StringComparer.Ordinal);
    private readonly List<string> fileReads = [];
    private readonly List<string> gitHeadCalls = [];
    private string? gitHeadValue;
    private string? headResult;
    private Exception? headError;

    // Committed tree.
    private (string Name, string Text)[] repoSuites = [];
    private string? repoStagesText;
    private string? repoCatalogText;
    private string? repoSchemaText;
    private List<TestOutcome> guardOutcomes = [];
    private RecordingTestContext? guardContext;
    private string? manifestHeadSha;

    // Hygiene.
    private string? hygienePath;
    private int hygieneLine;
    private string? hygieneSource;
    private List<object> hygieneFindings = [];
    private List<TestOutcome> hygieneOutcomes = [];

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(AcceptanceGuardsAndHygieneScannerSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in this.disposables.AsEnumerable().Reverse())
        {
            disposable.Dispose();
        }
    }

    // ---------------- Background ----------------

    [Given("the harness unit tests {string} built in the configuration of this test run")]
    public void GivenHarnessUnitTestsBuilt(string project)
    {
        var path = ProjectOutput($"{BindingsDirectory}/{project}", project);
        File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference before the E2E tests run", project, BuildConfiguration);
    }

    // ---------------- In-memory guard documents ----------------

    [Given("an in-memory stage ledger:")]
    public void GivenAnInMemoryStageLedger(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            this.stages.Add(new StageModel(
                row["stage"],
                row["status"],
                string.IsNullOrWhiteSpace(row["closedIn"]) ? null : row["closedIn"].Trim(),
                SplitList(row["needs"]),
                SplitList(row["provides"])));
        }
    }

    [Given("an in-memory suite {string} with the hooks {string} and {string} and the cases:")]
    public void GivenAnInMemorySuiteWithCases(string name, string begin, string end, DataTable table)
    {
        begin.Should().Be("case.begin");
        end.Should().Be("case.end");
        this.suiteName = name;
        foreach (var row in table.Rows)
        {
            var steps = SplitList(row["steps"]).Select(ParseStep).ToList();
            this.cases.Add(new CaseModel(row["id"], row["gating"], row["switch"], row["stage"], steps, 0));
        }
    }

    [Given("the implemented actions are {string}")]
    public void GivenTheImplementedActions(string actions) =>
        this.implemented = SplitList(actions).ToHashSet(StringComparer.Ordinal);

    [Given("{string} is neither among them nor in the built OpaNetActions.Implemented")]
    public void GivenNotImplemented(string action)
    {
        this.implemented.Should().NotContain(action);
        var builtIn = Strings(Harness.GetStatic("OpaNet.Acceptance", "OpaNet.Acceptance.OpaNetActions", "Implemented"));
        builtIn.Should().NotBeEmpty("OpaNetActions.Implemented lists the real handlers").And.NotContain(action, "{0} has no real handler in the built binding", action);
    }

    [Given("an in-memory file set holding only {string}")]
    public void GivenAnInMemoryFileSet(string path) => this.files = new HashSet<string>([path], StringComparer.Ordinal);

    [Given("GuardRules finds no violation in the documents as written")]
    public void GivenGuardRulesFindsNoViolation()
    {
        var found = this.Evaluate();
        found.Should().BeEmpty("the in-memory documents are consistent before the scenario's one change:\n{0}", this.SuiteText());
    }

    [Given("case {string} also runs {string}")]
    public void GivenCaseAlsoRuns(string id, string action) => this.Case(id).Steps.Add(new StepModel(action, null));

    [Given("case {string} is switched to {string}")]
    public void GivenCaseIsSwitched(string id, string value) => this.Case(id).Switch = value;

    [Given("suite {string} declares a suite-level teardown")]
    public void GivenSuiteDeclaresTeardown(string name)
    {
        name.Should().Be(this.suiteName);
        this.suiteTeardown = true;
    }

    [Given("case {string} copies {string} instead")]
    public void GivenCaseCopiesInstead(string id, string path)
    {
        var steps = this.Case(id).Steps;
        var index = steps.FindIndex(s => s.Action == "fixture.copy");
        index.Should().BeGreaterThanOrEqualTo(0, "{0} has a fixture.copy step", id);
        steps[index] = steps[index] with { From = path };
    }

    [Given("stage {string} is closed in {string}")]
    public void GivenStageIsClosed(string id, string pr)
    {
        var stage = this.stages.Should().ContainSingle(s => s.Id == id).Subject;
        stage.Status = "closed";
        stage.ClosedIn = pr;
    }

    [When("GuardRules evaluates the documents")]
    public void WhenGuardRulesEvaluates() => this.violations = this.Evaluate();

    [Then("it reports exactly {int} violation(s)")]
    public void ThenItReportsExactly(int count) =>
        this.violations.Should().HaveCount(count, "GuardRules reported:\n{0}", string.Join("\n", this.violations));

    [Then(@"^a violation names ((?:""[^""]*""(?:, | and )?)+)$")]
    public void ThenAViolationNames(string fragments)
    {
        var parts = Regex.Matches(fragments, "\"([^\"]*)\"").Select(m => m.Groups[1].Value).ToArray();
        parts.Should().NotBeEmpty();
        this.violations.Should().Contain(
            v => parts.All(p => v.Contains(p, StringComparison.Ordinal)),
            "one violation names {0}; GuardRules reported:\n{1}",
            string.Join(", ", parts),
            string.Join("\n", this.violations));
    }

    [Then("GuardRules finds no violation once case {string} is switched to {string} in the same change")]
    public void ThenNoViolationOnceSwitched(string id, string value)
    {
        this.Case(id).Switch = value;
        this.Evaluate().Should().BeEmpty("activation and closure landing together is the allowed shape");
    }

    // ---------------- ci-only reflection rule ----------------

    [Given("the loaded {string} assembly")]
    public void GivenTheLoadedAssembly(string name)
    {
        this.unitTestAssembly = Harness.Assembly(name);
        this.unitTestAssembly.GetName().Name.Should().Be(name);
    }

    [Given("an in-memory test class list:")]
    public void GivenAnInMemoryTestClassList(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            this.classList.Add((row["class"], SplitList(row["categories"]).ToArray()));
        }
    }

    [When("the ci-only reflection rule runs over the assembly's test classes and over the in-memory list")]
    public void WhenTheCiOnlyRuleRuns()
    {
        var committed = Harness.CallStatic(GuardRulesType, "TestClasses", this.unitTestAssembly!)!;
        var shapes = Objects(committed);
        this.assemblyClassNames = shapes.Select(s => (string)Get(s, "Name")!).ToList();
        this.assemblyCategories = shapes.ToDictionary(s => (string)Get(s, "Name")!, s => Strings(Get(s, "Categories")).ToArray(), StringComparer.Ordinal);
        this.assemblyFindings = Strings(Harness.CallStatic(GuardRulesType, "CiOnlyClasses", committed));

        var shapeType = Harness.Type("OpaNet.Acceptance.UnitTest.TestClassShape");
        var memory = this.classList.Select(c => Activator.CreateInstance(shapeType, c.Name, (IReadOnlyList<string>)c.Categories)!).ToList();
        this.listFindings = Strings(Harness.CallStatic(GuardRulesType, "CiOnlyClasses", TypedArray(memory, shapeType)));
    }

    [Then("the committed assembly yields {int} findings over its test classes, among them {string} tagged {string}")]
    public void ThenTheCommittedAssemblyYields(int count, string canary, string category)
    {
        this.assemblyFindings.Should().HaveCount(count, string.Join("\n", this.assemblyFindings));
        this.assemblyClassNames.Should().Contain(canary, "the rule reads the assembly's real [TestClass] types");
        this.assemblyCategories[canary].Should().Contain(category);
        this.assemblyClassNames.Where(n => n.EndsWith("IntegrationTests", StringComparison.Ordinal) && !this.assemblyCategories[n].Contains(category))
            .Should().BeEmpty("every integration class stays off the gate");
    }

    [Then("the in-memory list yields {int} finding, naming {string} and {string}")]
    public void ThenTheInMemoryListYields(int count, string className, string category)
    {
        this.listFindings.Should().HaveCount(count, string.Join("\n", this.listFindings));
        this.listFindings[0].Should().Contain(className).And.Contain(category);
    }

    // ---------------- AcceptanceExpected ----------------

    [Given("an in-memory suite {string} with the cases and examples rows:")]
    public void GivenAnInMemorySuiteWithExamples(string name, DataTable table)
    {
        this.suiteName = name;
        foreach (var row in table.Rows)
        {
            var examples = int.Parse(row["examples"], CultureInfo.InvariantCulture);
            this.cases.Add(new CaseModel(row["id"], row["gating"], row["switch"], row["stage"], [new StepModel("core.noop", null)], examples));
        }
    }

    [Given("an in-memory generated-method list with one method per examples row of the active cases, carrying their tags")]
    public void GivenAnInMemoryGeneratedMethodList()
    {
        foreach (var testCase in this.cases.Where(c => c.Switch == "active"))
        {
            var names = testCase.Examples == 0
                ? [testCase.Name]
                : Enumerable.Range(0, testCase.Examples).Select(i => $"{testCase.Name} [n={i}]").ToArray();
            foreach (var displayName in names)
            {
                this.methods.Add((GeneratedClass, displayName, testCase.Tags.ToArray()));
            }
        }
    }

    [When("AcceptanceExpected is built for the selections {string}")]
    public void WhenAcceptanceExpectedIsBuiltFor(string selection) => this.BuildExpected(selection);

    [When("AcceptanceExpected is built for the selections {string} and {string}")]
    public void WhenAcceptanceExpectedIsBuiltForBoth(string first, string second) => this.BuildExpected(first, second);

    private void BuildExpected(params string[] selections)
    {
        var suites = new[] { (this.suiteName, this.SuiteText()) };
        var methodType = Harness.Type("suiterun", "OpaNet.Acceptance.Cli.Ledger.GeneratedTestMethod");
        var generated = TypedArray(
            this.methods.Select(m => Activator.CreateInstance(methodType, m.TestClass, m.DisplayName, (IReadOnlyList<string>)m.Categories)!).ToList(),
            methodType);
        foreach (var selection in selections)
        {
            this.expected[selection] = Harness.CallStaticIn("suiterun", "OpaNet.Acceptance.Cli.Ledger.AcceptanceExpected", "Build", selection, suites, generated, null)!;
        }
    }

    [Then("the selections project:")]
    public void ThenTheSelectionsProject(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            var selection = row["selection"];
            var set = this.expected[selection];
            var caseName = this.Case(row["case"]).Name;
            var rows = Objects(Get(set, "ExpectedCaseRows"));
            var tests = Objects(Get(set, "ExpectedTrxTests"));

            Get(set, "Selection").Should().Be(selection);
            ((int)Get(set, "LedgerCases")!).Should().Be(int.Parse(row["ledgerCases"], CultureInfo.InvariantCulture), "selection {0}", selection);
            rows.Should().HaveCount(int.Parse(row["expectedCaseRows"], CultureInfo.InvariantCulture), "selection {0}", selection);
            tests.Should().HaveCount(int.Parse(row["expectedTrxTests"], CultureInfo.InvariantCulture), "selection {0}", selection);
            rows.Should().OnlyContain(r => (string)Get(r, "CatalogId")! == row["case"], "every {0} row belongs to {1}", selection, row["case"]);
            tests.Should().OnlyContain(
                t => (string)Get(t, "TestClass")! == GeneratedClass && ((string)Get(t, "DisplayName")!).StartsWith(caseName, StringComparison.Ordinal),
                "every {0} test belongs to {1}",
                selection,
                row["case"]);
        }
    }

    [Then("no selection reports a mismatch or names {string}")]
    public void ThenNoSelectionReportsAMismatch(string id)
    {
        var name = this.Case(id).Name;
        foreach (var (selection, set) in this.expected)
        {
            Strings(Get(set, "Mismatches")).Should().BeEmpty("selection {0} pairs every row with one generated method", selection);
            Objects(Get(set, "ExpectedCaseRows")).Should().NotContain(r => (string)Get(r, "CatalogId")! == id, "{0} is pending", id);
            Objects(Get(set, "ExpectedTrxTests")).Should().NotContain(t => ((string)Get(t, "DisplayName")!).StartsWith(name, StringComparison.Ordinal));
        }
    }

    [Then(@"^each selection serializes as ""([^""]+)"" with ((?:""[^""]*""(?:, | and )?)+)$")]
    public void ThenEachSelectionSerializes(string schema, string fields)
    {
        var names = Regex.Matches(fields, "\"([^\"]*)\"").Select(m => m.Groups[1].Value).ToArray();
        foreach (var (selection, set) in this.expected)
        {
            using var json = JsonDocument.Parse((string)Call(set, "ToJson")!);
            json.RootElement.GetProperty("schema").GetString().Should().Be(schema);
            json.RootElement.GetProperty("selection").GetString().Should().Be(selection);
            foreach (var field in names)
            {
                json.RootElement.TryGetProperty(field, out _).Should().BeTrue("acceptance-expected.json carries {0}", field);
            }

            json.RootElement.GetProperty("ledgerCases").GetInt32().Should().Be((int)Get(set, "LedgerCases")!);
            json.RootElement.GetProperty("expectedCaseRows").GetArrayLength().Should().Be(Objects(Get(set, "ExpectedCaseRows")).Count);
            json.RootElement.GetProperty("expectedTrxTests").GetArrayLength().Should().Be(Objects(Get(set, "ExpectedTrxTests")).Count);
        }
    }

    [Then("the {string} selection has {int} expectedCaseRows and {int} ledgerCases")]
    public void ThenTheSelectionHasRowsAndCases(string selection, int rows, int ledgerCases)
    {
        var set = this.expected[selection];
        Objects(Get(set, "ExpectedCaseRows")).Should().HaveCount(rows);
        ((int)Get(set, "LedgerCases")!).Should().Be(ledgerCases);
    }

    [Then("{string} has the rows {int}, {int}, {int}, {int}, {int} and {string} one row without an examples index")]
    public void ThenTheRowsExpand(string withExamples, int r0, int r1, int r2, int r3, int r4, string withoutExamples)
    {
        var rows = Objects(Get(this.expected.Values.Single(), "ExpectedCaseRows"));
        rows.Where(r => (string)Get(r, "CatalogId")! == withExamples).Select(r => (int?)Get(r, "Row"))
            .Should().BeEquivalentTo(new int?[] { r0, r1, r2, r3, r4 }, o => o.WithStrictOrdering());
        rows.Where(r => (string)Get(r, "CatalogId")! == withoutExamples).Select(r => (int?)Get(r, "Row"))
            .Should().Equal([null], "a case without examples expands to one row");
    }

    [Then("the {string} selection has {int} expectedTrxTests and no mismatch")]
    public void ThenTheSelectionHasTests(string selection, int tests)
    {
        var set = this.expected[selection];
        Objects(Get(set, "ExpectedTrxTests")).Should().HaveCount(tests);
        Strings(Get(set, "Mismatches")).Should().BeEmpty();
    }

    // ---------------- HeadSha (D-12) ----------------

    [Given("the injected environment variables:")]
    public void GivenTheInjectedEnvironmentVariables(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            this.headEnv[row["name"]] = row["value"];
        }
    }

    [Given("an injected file reader returning for {string}:")]
    public void GivenAnInjectedFileReader(string path, string text) => this.headFiles[path] = text;

    [Given("an injected gitHead returning {string}")]
    public void GivenAnInjectedGitHead(string sha) => this.gitHeadValue = sha;

    [When("HeadSha.Resolve runs")]
    public void WhenHeadShaResolveRuns() => this.ResolveHead();

    [When("the injected file reader returns {string} for {string} and HeadSha.Resolve runs again")]
    public void WhenTheReaderReturnsAndResolveRunsAgain(string text, string path)
    {
        this.headFiles[path] = text;
        this.ResolveHead();
    }

    [Then("it returns {string}")]
    public void ThenItReturns(string sha)
    {
        this.headError.Should().BeNull();
        this.headResult.Should().Be(sha, "on a pull_request run headSha is pull_request.head.sha, not GITHUB_SHA (the merge commit)");
    }

    [Then("the file reader was called only for {string} and gitHead was never called")]
    public void ThenTheReaderWasCalledOnlyFor(string path)
    {
        this.fileReads.Should().NotBeEmpty().And.OnlyContain(p => p == path);
        this.gitHeadCalls.Should().BeEmpty("on a pull_request run the checkout is the merge commit");
    }

    [Then("it throws an InvalidOperationException naming {string} instead of returning {string}")]
    public void ThenItThrowsNaming(string path, string mergeCommit)
    {
        this.headResult.Should().NotBe(mergeCommit, "D-12 never falls back to the merge commit");
        this.headError.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Contain(path);
    }

    [Then("gitHead was never called")]
    public void ThenGitHeadWasNeverCalled() => this.gitHeadCalls.Should().BeEmpty();

    [Given("the injected runs:")]
    public void GivenTheInjectedRuns(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in new[] { "GITHUB_EVENT_NAME", "GITHUB_SHA", "GITHUB_EVENT_PATH" })
            {
                if (!string.IsNullOrWhiteSpace(row[name]))
                {
                    env[name] = row[name].Trim();
                }
            }

            this.headRuns.Add((row["run"], env, string.IsNullOrWhiteSpace(row["gitHead"]) ? null : row["gitHead"].Trim()));
        }
    }

    [When("HeadSha.Resolve runs for each of them with a recording file reader and gitHead")]
    public void WhenHeadShaResolveRunsForEach()
    {
        foreach (var (run, env, gitHead) in this.headRuns)
        {
            this.headEnv.Clear();
            foreach (var (name, value) in env)
            {
                this.headEnv[name] = value;
            }

            this.headFiles["/e.json"] = "{\"pull_request\":{\"head\":{\"sha\":\"eee444\"}}}";
            this.gitHeadValue = gitHead;
            this.ResolveHead(run);
            this.headError.Should().BeNull("run {0} resolves without error", run);
            this.headResults[run] = this.headResult;
        }
    }

    [Then("they resolve:")]
    public void ThenTheyResolve(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            var expectedSha = row["headSha"] == "<null>" ? null : row["headSha"];
            this.headResults.Should().ContainKey(row["run"]).WhoseValue.Should().Be(expectedSha, "run {0}", row["run"]);
        }
    }

    [Then("the event file reader is never called")]
    public void ThenTheEventFileReaderIsNeverCalled() =>
        this.fileReads.Should().BeEmpty("only a pull_request run reads GITHUB_EVENT_PATH");

    [Then("gitHead is called on {string} and {string} only")]
    public void ThenGitHeadIsCalledOn(string first, string second) =>
        this.gitHeadCalls.Should().BeEquivalentTo([first, second], "gitHead is consulted only when GITHUB_SHA is unset");

    // ---------------- Committed tree ----------------

    [Given(@"^the checked-out catalog ""([^""]+)"", schema ""([^""]+)"", suites ""([^""]+)"" and stage ledger ""([^""]+)""$")]
    public void GivenTheCheckedOutTree(string catalog, string schema, string suites, string stagesFile)
    {
        this.repoCatalogText = File.ReadAllText(RepoPath(catalog));
        this.repoSchemaText = File.ReadAllText(RepoPath(schema));
        this.repoStagesText = File.ReadAllText(RepoPath(stagesFile));
        var directory = RepoPath(Path.GetDirectoryName(suites)!);
        this.repoSuites = Directory.GetFiles(directory, Path.GetFileName(suites))
            .Order(StringComparer.Ordinal)
            .Select(p => (Path.GetFileNameWithoutExtension(p), File.ReadAllText(p)))
            .ToArray();
        this.repoSuites.Should().NotBeEmpty();
    }

    [When("AcceptanceGuardTests runs every test method in-process with a recording TestContext")]
    public void WhenAcceptanceGuardTestsRuns()
    {
        this.guardContext = new RecordingTestContext(this.Workspace().Combine("guard-results"));
        this.guardOutcomes = TestClassRunner.Run(Harness.Type("OpaNet.Acceptance.UnitTest.AcceptanceGuardTests"), this.guardContext);
    }

    [Then("every AcceptanceGuardTests test method passes")]
    public void ThenEveryAcceptanceGuardTestPasses() => AssertAllPassed("AcceptanceGuardTests", this.guardOutcomes);

    [Then("the catalog, the OpaNetExtension registrations and the schema each list the same {int} actions")]
    public void ThenTheActionSetsAgree(int count)
    {
        var catalog = Strings(Harness.CallStatic(GuardRulesType, "CatalogActionNames", this.repoCatalogText!));
        var schema = Strings(Harness.CallStatic(GuardRulesType, "SchemaActionNames", this.repoSchemaText!));
        var registered = RegisteredActions();

        catalog.Should().HaveCount(count, "actions.catalog.yaml (54 catalog actions plus case.begin and case.end)");
        registered.Should().HaveCount(count, "OpaNetExtension registers one handler per catalog action");
        schema.Should().HaveCount(count, "suite.schema.json enumerates every OpaNet action");
        registered.Should().BeEquivalentTo(catalog);
        schema.Should().BeEquivalentTo(catalog);
    }

    [Then("GuardRules finds no violation in the committed documents")]
    public void ThenNoViolationInTheCommittedDocuments()
    {
        var documents = Harness.New("OpaNet.Acceptance.UnitTest.GuardDocuments");
        var suiteType = Harness.Type("OpaNet.Acceptance.UnitTest.GuardSuite");
        Set(documents, "Suites", TypedArray(this.repoSuites.Select(s => Harness.CallStatic(suiteType.FullName!, "Parse", s.Name, s.Text)!).ToList(), suiteType));
        Set(documents, "Stages", ParseStages(this.repoStagesText!));
        Set(documents, "CatalogActions", Harness.CallStatic(GuardRulesType, "CatalogActionNames", this.repoCatalogText!));
        Set(documents, "RegisteredActions", RegisteredActions().ToHashSet(StringComparer.Ordinal));
        Set(documents, "SchemaActions", Harness.CallStatic(GuardRulesType, "SchemaActionNames", this.repoSchemaText!));
        Set(documents, "ImplementedActions", Harness.GetStatic("OpaNet.Acceptance", "OpaNet.Acceptance.OpaNetActions", "Implemented"));
        Set(documents, "PathExists", new Func<string, bool>(p => File.Exists(RepoPath(p)) || Directory.Exists(RepoPath(p))));

        var found = Strings(Harness.CallStatic(GuardRulesType, "Evaluate", documents));
        found.Should().BeEmpty("the committed tree satisfies every guard rule:\n{0}", string.Join("\n", found));
    }

    [Then("the AcceptanceGuardTests log reports lint with the C# binding check clean over every suite file")]
    public void ThenTheLogReportsLintClean() =>
        this.guardContext!.Log.Should().Contain($"{this.repoSuites.Length} suite file(s), 0 finding(s)", "AcceptanceGuardTests runs `suiterun lint --binding-check --binding csharp --strict` and logs its output");

    [Then("the AcceptanceGuardTests log has a line for every stage of the stage ledger with its pending count")]
    public void ThenTheLogHasPendingCounts()
    {
        var ledger = ParseStages(this.repoStagesText!);
        var ledgerCases = this.repoSuites
            .SelectMany(s => Objects(Get(Harness.CallStaticIn("OpaNet.Acceptance", "OpaNet.Acceptance.Ledger.LedgerSuite", "Parse", s.Name, s.Text)!, "Cases")))
            .Select(c => Get(c, "Tags")!)
            .ToList();
        var stageIds = Objects(Get(ledger, "Stages")).Select(s => (string)Get(s, "Id")!).ToList();
        stageIds.Should().NotBeEmpty();
        var log = this.guardContext!.Log;
        foreach (var id in stageIds)
        {
            var pending = ledgerCases.Count(t => Strings(Get(t, "Stages")).Contains(id) && Strings(Get(t, "Switches")).Contains("pending"));
            Regex.IsMatch(log, $@"(?m)^\s*{Regex.Escape(id)}\s+{pending}(?!\d)")
                .Should().BeTrue("the log has a line \"{0} {1} ...\" (its pending count); log:\n{2}", id, pending, log);
        }
    }

    [Then("AcceptanceGuardTests attaches {string} for the {string} selection with one expected TRX test per expected case row")]
    public void ThenAcceptanceGuardTestsAttaches(string fileName, string selection)
    {
        var attached = this.guardContext!.ResultFiles.Where(f => Path.GetFileName(f) == fileName).ToList();
        attached.Should().ContainSingle("AcceptanceGuardTests attaches {0} with TestContext.AddResultFile", fileName);
        using var json = JsonDocument.Parse(File.ReadAllText(attached[0]));
        var root = json.RootElement;
        root.GetProperty("schema").GetString().Should().Be("opanet-acceptance-expected/v1");
        root.GetProperty("selection").GetString().Should().Be(selection);
        root.GetProperty("expectedTrxTests").GetArrayLength().Should().Be(root.GetProperty("expectedCaseRows").GetArrayLength());

        var selected = this.repoSuites
            .SelectMany(s => Objects(Get(Harness.CallStaticIn("OpaNet.Acceptance", "OpaNet.Acceptance.Ledger.LedgerSuite", "Parse", s.Name, s.Text)!, "Cases")))
            .Count(c => Strings(Get(Get(c, "Tags")!, "Switches")).Contains("active") && (string?)Get(Get(c, "Tags")!, "Gating") == selection);
        root.GetProperty("ledgerCases").GetInt32().Should().Be(selected, "ledgerCases counts the committed cases tagged active and {0}", selection);
        this.manifestHeadSha = root.GetProperty("headSha").ValueKind == JsonValueKind.Null ? null : root.GetProperty("headSha").GetString();
    }

    [Then(@"^the attached manifest's headSha is HeadSha\.FromProcess\(\) of this run, never GITHUB_SHA on a pull_request run$")]
    public void ThenTheManifestHeadShaIsFromProcess()
    {
        var resolved = (string?)Harness.CallStaticIn("suiterun", HeadShaType, "FromProcess");
        this.manifestHeadSha.Should().Be(resolved, "AcceptanceGuardTests stamps headSha with HeadSha.FromProcess() (D-12)");
        if (Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME") == "pull_request")
        {
            this.manifestHeadSha.Should().NotBe(Environment.GetEnvironmentVariable("GITHUB_SHA"), "GITHUB_SHA is the merge commit on a pull_request run");
        }
    }

    // ---------------- Hygiene ----------------

    [Given("an in-memory test source {string} whose line {int} reads {string} in a test method")]
    public void GivenAnInMemoryTestSource(string path, int line, string call)
    {
        this.hygienePath = path;
        this.hygieneLine = line;
        this.hygieneSource = HygieneSource(line, $"var now = {call};");
        this.hygieneSource.Split('\n')[line - 1].Should().Contain(call);
    }

    [When("HygieneScanner.ScanSources scans it")]
    public void WhenHygieneScannerScansIt() =>
        this.hygieneFindings = Hygiene.ScanSources([(this.hygienePath!, this.hygieneSource!)]);

    [Then("it returns exactly {int} finding, for {string} line {int}")]
    public void ThenItReturnsExactlyOneFinding(int count, string path, int line)
    {
        this.hygieneFindings.Should().HaveCount(count, string.Join("\n", this.hygieneFindings));
        var finding = this.hygieneFindings[0];
        Hygiene.Mentions(finding, path).Should().BeTrue("the finding names the file {0}: {1}", path, Hygiene.Describe(finding));
        Hygiene.Line(finding).Should().Be(line, "the finding names the line: {0}", Hygiene.Describe(finding));
    }

    [Then("the same source reading an injected clock instead yields no finding")]
    public void ThenTheInjectedClockYieldsNoFinding()
    {
        var clean = HygieneSource(this.hygieneLine, "var now = this.timeProvider.GetUtcNow();");
        var findings = Hygiene.ScanSources([(this.hygienePath!, clean)]);
        findings.Should().BeEmpty("an injected TimeProvider is the deterministic seam: {0}", string.Join("\n", findings.Select(Hygiene.Describe)));
    }

    [Given("the checked-out {string} sources")]
    public void GivenTheCheckedOutSources(string directory) =>
        Directory.EnumerateFiles(RepoPath(directory), "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();

    [Given("the test project {string} built in the configuration of this test run")]
    public void GivenTheTestProjectBuilt(string project)
    {
        var path = ProjectOutput($"tests/{project}", project);
        File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference before the E2E tests run", project, BuildConfiguration);
    }

    [When("TestHygieneTests runs every test method in-process with a recording TestContext")]
    public void WhenTestHygieneTestsRuns()
    {
        var assembly = SyntaxTests.Assembly.Value;
        var type = assembly.GetTypes().Where(t => t.Name == "TestHygieneTests").Should().ContainSingle("OpaNet.Syntax.Tests has TestHygieneTests (AD-9)").Subject;
        this.hygieneOutcomes = TestClassRunner.Run(type, new RecordingTestContext(this.Workspace().Combine("hygiene-results")));
    }

    [Then("every TestHygieneTests test method passes, so HygieneScanner.Scan finds 0 findings outside the allow-list")]
    public void ThenEveryTestHygieneTestPasses() => AssertAllPassed("TestHygieneTests", this.hygieneOutcomes);

    [Then(@"^HygieneScanner\.Scan over a TempDirFixture copy of the project files of ""([^""]+)"", each with a probe source reading ""([^""]+)"", reports every probe$")]
    public void ThenScanReportsEveryProbe(string projects, string call)
    {
        var root = this.Workspace().Combine("probe-repo");
        Directory.CreateDirectory(root);
        var probes = new List<string>();
        var copied = new List<string>();
        foreach (var project in SplitList(projects))
        {
            var relative = $"{BindingsDirectory}/{project}";
            var target = Path.Combine(root, relative);
            Directory.CreateDirectory(target);
            File.Copy(RepoPath($"{relative}/{project}.csproj"), Path.Combine(target, $"{project}.csproj"));
            File.WriteAllText(Path.Combine(target, ProbeFile), HygieneSource(15, $"var now = {call};"));
            probes.Add($"{relative}/{ProbeFile}");
            copied.Add($"{relative}/{project}.csproj".Replace('/', '\\'));
        }

        File.WriteAllText(Path.Combine(root, "OpaNet.sln"), SolutionOf(File.ReadAllText(RepoPath("OpaNet.sln")), copied));

        var findings = Hygiene.Scan(root);
        foreach (var probe in probes)
        {
            findings.Should().Contain(
                f => Hygiene.Mentions(f, probe) && Hygiene.Line(f) == 15,
                "{0} is in the scanned set, so its probe is reported; findings:\n{1}",
                probe,
                string.Join("\n", findings.Select(Hygiene.Describe)));
        }
    }

    // ---------------- Helpers ----------------

    private static void AssertAllPassed(string className, List<TestOutcome> outcomes)
    {
        outcomes.Should().NotBeEmpty("{0} has [TestMethod]s", className);
        outcomes.Where(o => o.Error is not null || o.Skipped)
            .Select(o => $"{className}.{o.Method}: {(o.Skipped ? "skipped" : o.Error!.GetType().Name + ": " + o.Error.Message)}")
            .Should().BeEmpty("every {0} method runs and passes", className);
    }

    private static string HygieneSource(int line, string statement)
    {
        // A test class whose statement sits on the given 1-based line.
        var header = new List<string>
        {
            "namespace OpaNet.Hygiene.Tests;",
            string.Empty,
            "using System;",
            "using Microsoft.VisualStudio.TestTools.UnitTesting;",
            string.Empty,
            "[TestClass]",
            "public sealed class ClockTests",
            "{",
            "    private readonly TimeProvider timeProvider = TimeProvider.System;",
            string.Empty,
            "    [TestMethod]",
            "    public void ReadsTheClock()",
            "    {",
        };
        header.Count.Should().BeLessThan(line, "the statement goes after the method header");
        while (header.Count < line - 1)
        {
            header.Add(string.Empty);
        }

        header.Add($"        {statement}");
        header.Add("        GC.KeepAlive(now);");
        header.Add("    }");
        header.Add("}");
        return string.Join('\n', header) + "\n";
    }

    /// <summary>The solution text with only the Project blocks of the copied projects (solution folders dropped too).</summary>
    private static string SolutionOf(string solution, IReadOnlyCollection<string> projects)
    {
        var text = new StringBuilder();
        var keep = true;
        foreach (var line in solution.Split('\n'))
        {
            if (line.StartsWith("Project(", StringComparison.Ordinal))
            {
                keep = projects.Any(p => line.Contains($"\"{p}\"", StringComparison.OrdinalIgnoreCase));
            }

            if (keep)
            {
                text.Append(line).Append('\n');
            }

            if (line.TrimEnd() == "EndProject")
            {
                keep = true;
            }
        }

        return text.ToString();
    }

    private static List<string> RegisteredActions()
    {
        var extension = Harness.New("OpaNet.Acceptance", "OpaNet.Acceptance.OpaNetExtension");
        return Objects(Get(extension, "Actions")).Select(a => (string)Get(a, "Name")!).ToList();
    }

    private static object ParseStages(string text) =>
        Harness.CallStaticIn("OpaNet.Acceptance", "OpaNet.Acceptance.Ledger.StageLedger", "Parse", text)!;

    private static StepModel ParseStep(string text)
    {
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new StepModel(parts[0], parts.Length > 1 ? parts[1] : null);
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<object> Objects(object? value) => ((IEnumerable)value!).Cast<object>().ToList();

    private static List<string> Strings(object? value) => ((IEnumerable)value!).Cast<string>().ToList();

    private static object? Get(object target, string name) =>
        (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).GetValue(target);

    private static void Set(object target, string name, object? value) =>
        (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).SetValue(target, value);

    private static object? Call(object target, string name, params object?[] args) =>
        Invoke(target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name), target, args, name);

    private static Array TypedArray(IReadOnlyList<object> items, Type elementType)
    {
        var array = Array.CreateInstance(elementType, items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            array.SetValue(items[i], i);
        }

        return array;
    }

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

    private static string RepoPath(string relative) =>
        Path.GetFullPath(Path.Combine(RepoRoot, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string ProjectOutput(string projectDirectory, string assemblyName) =>
        RepoPath($"{projectDirectory}/bin/{BuildConfiguration}/{TargetFramework}/{assemblyName}.dll");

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

    private CaseModel Case(string id) => this.cases.Should().ContainSingle(c => c.Id == id).Subject;

    private TempDirFixture Workspace()
    {
        var workspace = this.disposables.OfType<TempDirFixture>().FirstOrDefault();
        if (workspace is null)
        {
            workspace = new TempDirFixture();
            this.disposables.Add(workspace);
        }

        return workspace;
    }

    /// <summary>Runs <c>HeadSha.Resolve</c> over the injected environment, a recording file reader and a recording gitHead.</summary>
    private void ResolveHead(string label = "pull_request")
    {
        this.headResult = null;
        this.headError = null;
        Func<string, string?> getEnv = name => this.headEnv.TryGetValue(name, out var value) ? value : null;
        Func<string, string?> readFile = path =>
        {
            this.fileReads.Add(path);
            return this.headFiles.TryGetValue(path, out var text) ? text : null;
        };
        Func<string?> gitHead = () =>
        {
            this.gitHeadCalls.Add(label);
            return this.gitHeadValue;
        };
        try
        {
            this.headResult = (string?)Harness.CallStaticIn("suiterun", HeadShaType, "Resolve", getEnv, readFile, gitHead);
        }
        catch (Exception exception) when (exception is not MissingMethodException and not InvalidCastException)
        {
            this.headError = exception;
        }
    }

    /// <summary>Runs <c>GuardRules.Evaluate</c> over the in-memory documents as they stand now.</summary>
    private List<string> Evaluate()
    {
        var actions = new HashSet<string>(["case.begin", "case.end"], StringComparer.Ordinal);
        var documents = Harness.New("OpaNet.Acceptance.UnitTest.GuardDocuments");
        var suiteType = Harness.Type("OpaNet.Acceptance.UnitTest.GuardSuite");
        Set(documents, "Suites", TypedArray([Harness.CallStatic(suiteType.FullName!, "Parse", this.suiteName, this.SuiteText())!], suiteType));
        Set(documents, "Stages", ParseStages(this.StagesText()));
        Set(documents, "CatalogActions", actions);
        Set(documents, "RegisteredActions", actions);
        Set(documents, "SchemaActions", actions);
        Set(documents, "ImplementedActions", new HashSet<string>(this.implemented, StringComparer.Ordinal));
        var fileSet = new HashSet<string>(this.files, StringComparer.Ordinal);
        Set(documents, "PathExists", new Func<string, bool>(fileSet.Contains));
        return Strings(Harness.CallStatic(GuardRulesType, "Evaluate", documents));
    }

    /// <summary>The in-memory stages.yaml; each stage owes the cases tagged with it, so the owes rule holds.</summary>
    private string StagesText()
    {
        var text = new StringBuilder("stages:\n");
        foreach (var stage in this.stages)
        {
            var owes = this.cases.Count(c => c.Stage == stage.Id);
            text.Append(CultureInfo.InvariantCulture, $"  - id: {stage.Id}\n");
            text.Append("    kind: harness\n");
            text.Append(CultureInfo.InvariantCulture, $"    status: {stage.Status}\n");
            text.Append(CultureInfo.InvariantCulture, $"    closedIn: {stage.ClosedIn ?? "null"}\n");
            text.Append(CultureInfo.InvariantCulture, $"    needs: [{string.Join(", ", stage.Needs)}]\n");
            text.Append(CultureInfo.InvariantCulture, $"    owes: {owes}\n");
            text.Append(CultureInfo.InvariantCulture, $"    provides: [{string.Join(", ", stage.Provides)}]\n");
        }

        return text.ToString();
    }

    /// <summary>The in-memory suite, in the layout of the committed suites: hooks first, then one entry per case.</summary>
    private string SuiteText()
    {
        var text = new StringBuilder($"suite: {this.suiteName}\n");
        text.Append("beforeEach:\n  - action: case.begin\nafterEach:\n  - action: case.end\n");
        if (this.suiteTeardown)
        {
            text.Append("teardown:\n  - action: core.noop\n");
        }

        text.Append("tests:\n");
        foreach (var testCase in this.cases)
        {
            text.Append(CultureInfo.InvariantCulture, $"  - name: {testCase.Name}\n");
            text.Append(CultureInfo.InvariantCulture, $"    tags: [{string.Join(", ", testCase.Tags)}]\n");
            text.Append("    steps:\n");
            foreach (var step in testCase.Steps)
            {
                text.Append(CultureInfo.InvariantCulture, $"      - action: {step.Action}\n");
                if (step.From is not null)
                {
                    text.Append(CultureInfo.InvariantCulture, $"        from: {step.From}\n        to: work\n");
                }
            }

            if (testCase.Examples > 0)
            {
                text.Append("    examples:\n");
                for (var i = 0; i < testCase.Examples; i++)
                {
                    text.Append(CultureInfo.InvariantCulture, $"      - n: {i}\n");
                }
            }
        }

        return text.ToString();
    }

    private sealed record StepModel(string Action, string? From);

    private sealed class StageModel(string id, string status, string? closedIn, List<string> needs, List<string> provides)
    {
        public string Id { get; } = id;

        public string Status { get; set; } = status;

        public string? ClosedIn { get; set; } = closedIn;

        public List<string> Needs { get; } = needs;

        public List<string> Provides { get; } = provides;
    }

    private sealed class CaseModel(string id, string gating, string @switch, string stage, List<StepModel> steps, int examples)
    {
        public string Id { get; } = id;

        public string Name => $"{this.Id.ToLowerInvariant()}-case";

        public string Gating { get; } = gating;

        public string Switch { get; set; } = @switch;

        public string Stage { get; } = stage;

        public List<StepModel> Steps { get; } = steps;

        public int Examples { get; } = examples;

        public IEnumerable<string> Tags => [this.Id, "p0", "in-process", this.Gating, "existing", "cover", this.Switch, this.Stage];
    }

    private sealed record TestOutcome(string Method, Exception? Error, bool Skipped);

    /// <summary>A <see cref="TestContext"/> that records the log and the attached result files.</summary>
    private sealed class RecordingTestContext : TestContext
    {
        private readonly StringBuilder log = new();
        private readonly Dictionary<string, object?> properties;

        public RecordingTestContext(string resultsDirectory)
        {
            Directory.CreateDirectory(resultsDirectory);
            this.properties = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["TestRunDirectory"] = resultsDirectory,
                ["DeploymentDirectory"] = resultsDirectory,
                ["ResultsDirectory"] = resultsDirectory,
                ["TestRunResultsDirectory"] = resultsDirectory,
                ["TestResultsDirectory"] = resultsDirectory,
                ["TestDir"] = resultsDirectory,
                ["TestDeploymentDir"] = resultsDirectory,
                ["TestLogsDir"] = resultsDirectory,
            };
        }

        public string Log => this.log.ToString();

        public List<string> ResultFiles { get; } = [];

        public override IDictionary Properties => this.properties;

        public void Begin(Type type, string method)
        {
            this.properties["FullyQualifiedTestClassName"] = type.FullName;
            this.properties["ManagedType"] = type.FullName;
            this.properties["ManagedMethod"] = method;
            this.properties["TestName"] = method;
        }

        public override void AddResultFile(string fileName) => this.ResultFiles.Add(fileName);

        public override void Write(string? message) => this.log.Append(message);

        public override void Write(string format, params object?[] args) => this.log.AppendFormat(CultureInfo.InvariantCulture, format, args);

        public override void WriteLine(string? message) => this.log.Append(message).Append('\n');

        public override void WriteLine(string format, params object?[] args) =>
            this.log.AppendFormat(CultureInfo.InvariantCulture, format, args).Append('\n');
    }

    /// <summary>Runs an MSTest class the way MSTest does: class init, then per method a fresh instance, init, method, cleanup.</summary>
    private static class TestClassRunner
    {
        public static List<TestOutcome> Run(Type type, RecordingTestContext context)
        {
            type.GetCustomAttribute<TestClassAttribute>().Should().NotBeNull("{0} is an MSTest class", type.Name);
            var outcomes = new List<TestOutcome>();
            InvokeAll(type, BindingFlags.Static, typeof(ClassInitializeAttribute), null, context);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.GetCustomAttribute<TestMethodAttribute>() is not null)
                .OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                if (method.GetCustomAttribute<IgnoreAttribute>() is not null)
                {
                    outcomes.Add(new TestOutcome(method.Name, null, true));
                    continue;
                }

                var rows = method.GetParameters().Length == 0
                    ? [[]]
                    : method.GetCustomAttributes<DataRowAttribute>().Select(r => r.Data).ToArray();
                foreach (var row in rows)
                {
                    context.Begin(type, method.Name);
                    outcomes.Add(new TestOutcome(method.Name, RunOne(type, method, row, context), false));
                }
            }

            InvokeAll(type, BindingFlags.Static, typeof(ClassCleanupAttribute), null, context);
            return outcomes;
        }

        private static Exception? RunOne(Type type, MethodInfo method, object?[] row, RecordingTestContext context)
        {
            try
            {
                var instance = Activator.CreateInstance(type)!;
                type.GetProperty("TestContext", BindingFlags.Public | BindingFlags.Instance)?.SetValue(instance, context);
                try
                {
                    InvokeAll(type, BindingFlags.Instance, typeof(TestInitializeAttribute), instance, context);
                    Await(method.Invoke(instance, row));
                }
                finally
                {
                    InvokeAll(type, BindingFlags.Instance, typeof(TestCleanupAttribute), instance, context);
                    (instance as IDisposable)?.Dispose();
                }

                return null;
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                return exception.InnerException;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        private static void InvokeAll(Type type, BindingFlags scope, Type attribute, object? instance, TestContext context)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | scope).Where(m => m.GetCustomAttribute(attribute) is not null))
            {
                var args = method.GetParameters().Select(p => p.ParameterType.IsInstanceOfType(context) ? (object)context : null).ToArray();
                try
                {
                    Await(method.Invoke(instance, args));
                }
                catch (TargetInvocationException exception) when (exception.InnerException is not null)
                {
                    ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                    throw;
                }
            }
        }

        private static void Await(object? result)
        {
            if (result is Task task)
            {
                task.GetAwaiter().GetResult();
            }
        }
    }

    /// <summary>
    /// Late-bound access to the built acceptance harness, loaded once per test run from
    /// <c>OpaNet.Acceptance.UnitTest</c>'s output folder (built by this project's build-order reference in the same
    /// configuration): <c>OpaNet.Acceptance.UnitTest</c>, <c>OpaNet.Acceptance</c> and <c>suiterun</c>. Reflection
    /// exceptions are unwrapped so the harness's own exception surfaces unchanged.
    /// </summary>
    private static class Harness
    {
        private const string UnitTest = "OpaNet.Acceptance.UnitTest";

        private static readonly Lazy<SharedMsTestLoadContext> Context = new(() =>
        {
            var main = ProjectOutput($"{BindingsDirectory}/{UnitTest}", UnitTest);
            File.Exists(main).Should().BeTrue("{0} is built in {1} before the E2E tests run", UnitTest, BuildConfiguration);

            // AcceptanceExpected lives in suiterun; it resolves from the UnitTest output once that project references
            // OpaNet.Acceptance.Cli, and from the CLI's own output folder otherwise.
            var cli = ProjectOutput($"{BindingsDirectory}/OpaNet.Acceptance.Cli", "suiterun");
            return new SharedMsTestLoadContext("OpaNet.Acceptance.UnitTest.Guards", main, cli);
        });

        public static Assembly Assembly(string name) => Context.Value.LoadFromAssemblyName(new AssemblyName(name));

        public static Type Type(string fullName) => Type(UnitTest, fullName);

        public static Type Type(string assemblyName, string fullName)
        {
            var assembly = Assembly(assemblyName);
            return assembly.GetType(fullName) ?? throw new InvalidOperationException($"{fullName} is not in {assembly.GetName().Name} (Stage 1.5).");
        }

        public static object New(string fullName) => New(UnitTest, fullName);

        public static object New(string assemblyName, string fullName) => Activator.CreateInstance(Type(assemblyName, fullName))!;

        public static object? GetStatic(string assemblyName, string typeName, string property) =>
            (Type(assemblyName, typeName).GetProperty(property, BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException($"{typeName} has no public static {property}.")).GetValue(null);

        public static object? CallStatic(string typeName, string name, params object?[] args) => CallStaticIn(UnitTest, typeName, name, args);

        public static object? CallStaticIn(string assemblyName, string typeName, string name, params object?[] args) =>
            Invoke(Type(assemblyName, typeName).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name), null, args, $"{typeName}.{name}");
    }

    /// <summary><c>OpaNet.Syntax.Tests</c> (<c>TestHygieneTests</c>), loaded once per test run from its own output folder.</summary>
    private static class SyntaxTests
    {
        private const string Project = "OpaNet.Syntax.Tests";

        public static readonly Lazy<Assembly> Assembly = new(() =>
        {
            var path = ProjectOutput($"tests/{Project}", Project);
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", Project, BuildConfiguration);
            return new SharedMsTestLoadContext("OpaNet.Syntax.Tests.Hygiene", path).LoadFromAssemblyName(new AssemblyName(Project));
        });
    }

    /// <summary>
    /// Late-bound access to <c>HygieneScanner</c> in <c>OpaNet.TestFixtures</c> (architecture 4: <c>ScanSources(sources,
    /// options)</c> and <c>Scan(repoRoot, options)</c>, both returning the findings). Options are the scanner's defaults.
    /// </summary>
    private static class Hygiene
    {
        private static Type Scanner =>
            typeof(TempDirFixture).Assembly.GetTypes().SingleOrDefault(t => t.IsPublic && t.Name == "HygieneScanner")
                ?? throw new InvalidOperationException("OpaNet.TestFixtures has no public HygieneScanner (Stage 1.5, AD-9).");

        public static List<object> ScanSources(IReadOnlyList<(string Path, string Text)> sources) =>
            Run("ScanSources", sources.ToArray());

        public static List<object> Scan(string repoRoot) => Run("Scan", repoRoot);

        public static bool Mentions(object finding, string path)
        {
            var normalized = path.Replace('\\', '/');
            return Values<string>(finding).Any(v => v.Replace('\\', '/').EndsWith(normalized, StringComparison.OrdinalIgnoreCase));
        }

        public static int? Line(object finding) =>
            finding.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(int) && p.Name is "Line" or "LineNumber")
                .Select(p => (int?)p.GetValue(finding))
                .FirstOrDefault();

        public static string Describe(object finding) =>
            string.Join(", ", finding.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => $"{p.Name}={p.GetValue(finding)}"));

        private static IEnumerable<T> Values<T>(object target) =>
            target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(T) && p.GetIndexParameters().Length == 0)
                .Select(p => p.GetValue(target))
                .OfType<T>();

        private static List<object> Run(string name, object first)
        {
            var method = Scanner.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == name && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType.IsInstanceOfType(first))
                .OrderByDescending(m => m.GetParameters().Length)
                .FirstOrDefault()
                ?? throw new MissingMethodException($"HygieneScanner.{name} taking {first.GetType().Name} first (architecture 4).");
            var args = new object?[] { first }.Concat(method.GetParameters().Skip(1).Select(DefaultArgument)).ToArray();
            try
            {
                return Objects(method.Invoke(null, args));
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        // The scanner's default options: a static Default, a parameterless constructor, or one whose parameters are all optional.
        private static object? DefaultArgument(ParameterInfo parameter)
        {
            if (parameter.HasDefaultValue)
            {
                return parameter.DefaultValue;
            }

            var type = parameter.ParameterType;
            var preset = type.GetProperties(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(p => p.PropertyType == type && p.Name == "Default")?.GetValue(null)
                ?? type.GetFields(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(f => f.FieldType == type && f.Name == "Default")?.GetValue(null);
            if (preset is not null)
            {
                return preset;
            }

            var constructor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).FirstOrDefault(c => c.GetParameters().All(p => p.HasDefaultValue))
                ?? throw new MissingMethodException($"{type.Name} has no default instance for HygieneScanner's {parameter.Name}.");
            return constructor.Invoke(constructor.GetParameters().Select(p => p.DefaultValue).ToArray());
        }
    }

    /// <summary>
    /// Resolves an assembly's dependencies from its own deps.json, isolated from this test process, except MSTest's
    /// framework, which is shared so a <see cref="RecordingTestContext"/> can be handed to the loaded test classes.
    /// </summary>
    private sealed class SharedMsTestLoadContext(string name, string mainAssemblyPath, params string[] fallbackPaths) : AssemblyLoadContext(name)
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name?.StartsWith("Microsoft.VisualStudio.TestPlatform.TestFramework", StringComparison.Ordinal) == true)
            {
                return null;
            }

            var path = this.resolver.ResolveAssemblyToPath(assemblyName)
                ?? fallbackPaths.FirstOrDefault(p => File.Exists(p) && Path.GetFileNameWithoutExtension(p) == assemblyName.Name);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }
}
