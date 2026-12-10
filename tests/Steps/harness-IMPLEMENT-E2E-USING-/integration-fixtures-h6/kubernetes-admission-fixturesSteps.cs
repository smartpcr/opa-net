// -----------------------------------------------------------------------
// <copyright file="kubernetes-admission-fixturesSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.integration_fixtures_h6;

using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>kubernetes-admission-fixtures.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Integration Fixtures H6", Stage 7.1 Kubernetes Admission Fixtures). The committed <c>testdata/integration/k8s</c>
/// fixtures and suite 27 are read read-only from the checkout. The real <c>IntegrationFixtureTests</c> methods,
/// <c>GuardSuite</c>, <c>GuardRules</c> and the <c>case.*</c>, <c>fixture.*</c> and <c>engine.build</c> handlers run
/// in-process through <see cref="AcceptanceBinding"/>, loaded from <c>OpaNet.Acceptance.UnitTest</c>'s output folder; only
/// BCL types cross the load-context boundary.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class KubernetesAdmissionFixturesSteps
{
    private const string FeatureTitle = "integration_fixtures_h6_kubernetes_admission_fixtures";

    private const string IntegrationRoot = "testdata/integration";
    private const string IntegrationFixtureTestsType = "OpaNet.Acceptance.UnitTest.IntegrationFixtureTests";
    private const string GuardRulesType = "OpaNet.Acceptance.UnitTest.GuardRules";
    private const string GuardSuiteType = "OpaNet.Acceptance.UnitTest.GuardSuite";
    private const string LedgerCaseType = "OpaNet.Acceptance.Ledger.LedgerCase";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, object> directoryBuilds = new(StringComparer.Ordinal);

    private object? run;
    private string? caseName;
    private string? workspace;
    private TempDirFixture? scratch;
    private object? scratchBuild;
    private object? suite;
    private string? suiteName;
    private List<CopySource>? sources;
    private IReadOnlyList<string>? violations;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Scenario: Kubernetes fixtures use registered builtins only ----------------

    [Given("the checked-out {string} holds the policies {string}")]
    public void GivenTheCheckedOutDirectoryHoldsThePolicies(string directory, string policies)
    {
        var full = RepoFile(directory);
        Directory.Exists(full).Should().BeTrue("{0} is committed", directory);
        Policies(full).Select(Path.GetFileName).Should().Equal(SplitList(policies), "{0} holds exactly these policies", directory);
    }

    [When("IntegrationFixtureTests compiles every policy")]
    public void WhenIntegrationFixtureTestsCompilesEveryPolicy()
    {
        RunTestMethod("EveryCommittedPolicy_CompilesWithZeroErrorsAndZeroMissingBuiltins");
        RunTestMethod("KubernetesPolicies_CompileThroughTheEngineBuilder_WithRegisteredBuiltinsOnly");

        // The same rule, observed from here: each fixture directory's policies built together, as a case's engine.build does.
        foreach (var directory in Directory.GetDirectories(RepoFile(IntegrationRoot)).Order(StringComparer.Ordinal))
        {
            var policies = Policies(directory);
            if (policies.Count > 0)
            {
                this.directoryBuilds[Path.GetFileName(directory)] = this.BuildInFreshCase($"compile-{Path.GetFileName(directory)}", policies);
            }
        }
    }

    [Then("each fixture directory compiles with ok true, {int} errors and {int} missing builtins")]
    public void ThenEachFixtureDirectoryCompiles(int errors, int missing)
    {
        this.directoryBuilds.Keys.Should().Contain("k8s");
        foreach (var (directory, build) in this.directoryBuilds)
        {
            AssertBuild(build, directory, errors, missing);
        }
    }

    [Then("the {string} build profile holds the builtins {string} the policies call")]
    public void ThenTheBuildProfileHoldsTheBuiltins(string directory, string builtins)
    {
        var profile = Strings(AcceptanceBinding.Call(this.directoryBuilds[directory], "Value", "profile"));
        profile.Should().Contain(SplitList(builtins));

        var text = string.Join("\n", Policies(RepoFile($"{IntegrationRoot}/{directory}")).Select(File.ReadAllText));
        foreach (var builtin in SplitList(builtins))
        {
            text.Should().Contain(builtin + "(", "the {0} policies call {1}", directory, builtin);
        }
    }

    [Then("K8S-001's build of {string} with data {string}, copied with {string}, has ok true, {int} errors and {int} missing builtins")]
    public void ThenK8s001sBuildCompiles(string modules, string data, string copyAction, int errors, int missing)
    {
        copyAction.Should().Be("fixture.copy");
        this.run = this.StartRun();
        this.BeginCase("k8s-001-allow-compliant-pod-creation");
        this.workspace = this.NewWorkspace();

        var copied = this.Step(copyAction, $"from: {IntegrationRoot}/k8s\nto: k8s");
        AcceptanceBinding.Call(copied, "Text", "path").Should().Be(Path.Combine(this.workspace, "k8s"));

        var yaml = new StringBuilder("modulePaths:\n");
        foreach (var module in SplitList(modules))
        {
            yaml.Append("  - ").Append(AcceptanceBinding.Quote(module)).Append('\n');
        }

        yaml.Append("dataPaths:\n");
        foreach (var path in SplitList(data))
        {
            yaml.Append("  - ").Append(AcceptanceBinding.Quote(path)).Append('\n');
        }

        AssertBuild(this.Step("engine.build", yaml.ToString()), "K8S-001", errors, missing);
    }

    [Then("{string} removes that case's workspace")]
    public void ThenCaseEndRemovesTheWorkspace(string action)
    {
        action.Should().Be("case.end");
        this.EndCase();
        Directory.Exists(this.workspace).Should().BeFalse("case.end disposes the case's TempDirFixture workspace");
    }

    // ---------------- Scenario: an unregistered builtin is rejected ----------------

    [Given("a scratch copy of {string} with {string} calling {string}")]
    public void GivenAScratchCopy(string directory, string file, string builtin)
    {
        this.scratch = NewTempDir();
        this.disposables.Add(this.scratch);
        var source = RepoFile(directory);
        foreach (var committed in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, committed).Replace('\\', '/');
            this.scratch.WriteFile($"k8s/{relative}", File.ReadAllText(committed));
        }

        this.scratch.WriteFile($"k8s/{file}", $"package k8s.extra\n\nchecked := {builtin}(input.request.uid)\n");
    }

    [When("{string} compiles every policy of the scratch copy")]
    public void WhenEngineBuildCompilesTheScratchCopy(string action)
    {
        action.Should().Be("engine.build");
        this.scratchBuild = this.BuildInFreshCase("scratch-k8s", Policies(this.scratch!.Combine("k8s")));
    }

    [Then("the build is rejected, naming {string} and {string}")]
    public void ThenTheBuildIsRejected(string file, string builtin)
    {
        var ok = AcceptanceBinding.Call(this.scratchBuild!, "Value", "ok");
        var missing = Strings(AcceptanceBinding.Call(this.scratchBuild!, "Value", "missingBuiltins"));
        (ok is not true || missing.Count > 0).Should().BeTrue("a policy calling {0} does not build cleanly: {1}", builtin, Describe(this.scratchBuild!));

        var description = Describe(this.scratchBuild!);
        description.Should().Contain(file).And.Contain(builtin);
    }

    [Then("no diagnostic names the committed {string}")]
    public void ThenNoDiagnosticNamesTheCommittedPolicies(string policies)
    {
        var files = Diagnostics(this.scratchBuild!).Select(d => d.File).ToList();
        foreach (var policy in SplitList(policies))
        {
            files.Should().NotContain(f => f != null && f.EndsWith(policy, StringComparison.Ordinal), "the committed {0} compiles", policy);
        }
    }

    // ---------------- Scenario: every Kubernetes path named by a case exists ----------------

    [Given("the checked-out suite {string} parsed by GuardSuite")]
    public void GivenTheCheckedOutSuite(string name)
    {
        this.suiteName = name;
        this.suite = ParseSuite(name, File.ReadAllText(RepoFile($"tests/bdd/suites/{name}.yml")));
    }

    [When("IntegrationFixtureTests collects the {string} sources of its {string} cases")]
    public void WhenIntegrationFixtureTestsCollectsTheSources(string action, string stage)
    {
        action.Should().Be("fixture.copy");
        RunTestMethod("EveryKubernetesPathAStageH6CaseCopies_ExistsUnderTheK8sFixtures");

        var collected = (IEnumerable)AcceptanceBinding.CallStatic(GuardRulesType, "FixtureCopySources", this.suite!, StagePredicate(stage))!;
        this.sources = collected.Cast<object>().Select(source => new CopySource(
            (string)AcceptanceBinding.Get(AcceptanceBinding.Get(AcceptanceBinding.Get(source, "Case")!, "Tags")!, "CatalogId")!,
            (string)AcceptanceBinding.Get(source, "Step")!,
            (string)AcceptanceBinding.Get(source, "From")!,
            (string)AcceptanceBinding.Get(source, "Path")!)).ToList();
    }

    [Then("the sources belong exactly to the cases {string}")]
    public void ThenTheSourcesBelongToTheCases(string cases)
    {
        this.sources.Should().NotBeEmpty();
        this.sources!.Select(s => s.CatalogId).Distinct().Should().BeEquivalentTo(SplitList(cases));
    }

    [Then("each source path exists under {string}")]
    public void ThenEachSourcePathExistsUnder(string directory)
    {
        var root = directory.TrimEnd('/');
        foreach (var source in this.sources!)
        {
            (source.Path == root || source.Path.StartsWith(root + "/", StringComparison.Ordinal))
                .Should().BeTrue("{0} {1} copies '{2}'", source.CatalogId, source.Step, source.Path);
            var full = RepoFile(source.Path);
            (File.Exists(full) || Directory.Exists(full)).Should().BeTrue("{0} {1} copies '{2}', which is committed", source.CatalogId, source.Step, source.Path);
        }
    }

    [Then("GuardRules.FixtureCopiesExist names no missing {string} path in the suite")]
    public void ThenFixtureCopiesExistNamesNoMissingPath(string stage) =>
        FixtureCopiesExist(this.suite!, stage).Should().BeEmpty();

    [Then("{string} copies each source into a fresh case workspace with every committed file byte for byte")]
    public void ThenFixtureCopyCopiesEachSource(string action)
    {
        action.Should().Be("fixture.copy");
        this.run = this.StartRun();
        foreach (var source in this.sources!.DistinctBy(s => (s.CatalogId, s.From)))
        {
            this.BeginCase($"{source.CatalogId.ToLowerInvariant()}-copy");
            this.workspace = this.NewWorkspace();

            var capture = this.Step(action, $"from: {AcceptanceBinding.Quote(source.From)}");
            var destination = (string)AcceptanceBinding.Call(capture, "Text", "path")!;
            var committed = RepoFile(source.Path);
            var expected = Directory.Exists(committed)
                ? Directory.GetFiles(committed, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(committed, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList()
                : [Path.GetFileName(committed)];

            var files = Strings(AcceptanceBinding.Call(capture, "Value", "files"));
            files.Should().BeEquivalentTo(expected, "{0} copies every committed file of '{1}'", source.CatalogId, source.From);
            foreach (var relative in expected)
            {
                var copied = Directory.Exists(committed) ? Path.Combine([destination, .. relative.Split('/')]) : destination;
                var original = Directory.Exists(committed) ? Path.Combine([committed, .. relative.Split('/')]) : committed;
                File.ReadAllBytes(copied).Should().Equal(File.ReadAllBytes(original), "{0} is copied byte for byte", relative);
            }

            this.EndCase();
            Directory.Exists(this.workspace).Should().BeFalse("case.end removes {0}'s workspace", source.CatalogId);
        }
    }

    // ---------------- Scenario: a missing Kubernetes path is named ----------------

    [Given("an in-memory variant of suite {string} whose first {string} is from {string}")]
    public void GivenAnInMemoryVariant(string name, string action, string from)
    {
        action.Should().Be("fixture.copy");
        this.suiteName = name;
        var text = File.ReadAllText(RepoFile($"tests/bdd/suites/{name}.yml"));
        var first = new Regex(@"(?<prefix>from: testdata/integration/k8s)(?<eol>\r?\n)", RegexOptions.CultureInvariant);
        first.IsMatch(text).Should().BeTrue("suite {0} copies testdata/integration/k8s", name);
        var variant = first.Replace(text, $"from: {from}${{eol}}", 1);
        variant.Should().NotBe(text);
        this.suite = ParseSuite(name, variant);
    }

    [When("GuardRules.FixtureCopiesExist checks the variant's {string} cases against the checkout")]
    public void WhenFixtureCopiesExistChecksTheVariant(string stage) =>
        this.violations = FixtureCopiesExist(this.suite!, stage);

    [Then("exactly one violation names {string}, {string} and {string}")]
    public void ThenExactlyOneViolationNames(string catalogId, string step, string path) =>
        this.violations.Should().ContainSingle("GuardRules reported:\n{0}", string.Join("\n", this.violations!))
            .Which.Should().Contain(catalogId).And.Contain(step).And.Contain(path);

    [Then("the checked-out suite itself has no violation")]
    public void ThenTheCheckedOutSuiteHasNoViolation() =>
        FixtureCopiesExist(ParseSuite(this.suiteName!, File.ReadAllText(RepoFile($"tests/bdd/suites/{this.suiteName}.yml"))), "stage-h6")
            .Should().BeEmpty();

    // ---------------- shared ----------------

    [Then("IntegrationFixtureTests' own scratch check {string} passes")]
    [Then("IntegrationFixtureTests' own variant check {string} passes")]
    public void ThenIntegrationFixtureTestsOwnCheckPasses(string method) => RunTestMethod(method);

    /// <summary>Runs one <c>[TestMethod]</c> of the real <c>IntegrationFixtureTests</c>; a failed assertion surfaces unchanged.</summary>
    private static void RunTestMethod(string name)
    {
        var type = AcceptanceBinding.Type(IntegrationFixtureTestsType);
        var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
        method.Should().NotBeNull("{0}.{1} exists", type.Name, name);
        var attributes = method!.GetCustomAttributes().Select(a => a.GetType().Name).ToList();
        attributes.Should().Contain("TestMethodAttribute", "{0} runs on the gate", name).And.NotContain("IgnoreAttribute");
        AcceptanceBinding.Call(AcceptanceBinding.New(IntegrationFixtureTestsType), name);
    }

    private static object ParseSuite(string name, string text) => AcceptanceBinding.CallStatic(GuardSuiteType, "Parse", name, text)!;

    private static IReadOnlyList<string> FixtureCopiesExist(object suite, string stage)
    {
        var suites = Array.CreateInstance(AcceptanceBinding.Type(GuardSuiteType), 1);
        suites.SetValue(suite, 0);
        Func<string, bool> exists = relative => File.Exists(RepoFile(relative)) || Directory.Exists(RepoFile(relative));
        return Strings(AcceptanceBinding.CallStatic(GuardRulesType, "FixtureCopiesExist", suites, exists, StagePredicate(stage)));
    }

    /// <summary>A <c>Func&lt;LedgerCase, bool&gt;</c> over the binding's own <c>LedgerCase</c> type: the case carries <paramref name="stage"/>.</summary>
    private static Delegate StagePredicate(string stage)
    {
        var caseType = AcceptanceBinding.Type(LedgerCaseType);
        var testCase = Expression.Parameter(caseType, "testCase");
        var stages = Expression.Property(Expression.Property(testCase, "Tags"), "Stages");
        var body = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)], stages, Expression.Constant(stage));
        return Expression.Lambda(typeof(Func<,>).MakeGenericType(caseType, typeof(bool)), body, testCase).Compile();
    }

    private static void AssertBuild(object build, string what, int errors, int missing)
    {
        AcceptanceBinding.Call(build, "Value", "ok").Should().Be(true, "{0} builds: {1}", what, Describe(build));
        AcceptanceBinding.Call(build, "Value", "errorCount").Should().Be((long)errors, "{0}: {1}", what, Describe(build));
        Diagnostics(build).Should().HaveCount(errors);
        Strings(AcceptanceBinding.Call(build, "Value", "missingBuiltins")).Should().HaveCount(missing, "{0} calls only registered builtins", what);
    }

    private static List<(string? File, string? Code, string? Message)> Diagnostics(object build) =>
        ((IEnumerable)AcceptanceBinding.Call(build, "Value", "errors")!).Cast<object>().Select(error =>
        {
            var location = AcceptanceBinding.Call(error, "Value", "location");
            return (
                location is null ? null : AcceptanceBinding.Call(location, "Value", "file") as string,
                AcceptanceBinding.Call(error, "Value", "code") as string,
                AcceptanceBinding.Call(error, "Value", "message") as string);
        }).ToList();

    private static string Describe(object build) =>
        string.Join("; ", Diagnostics(build).Select(d => $"{d.File}: {d.Code}: {d.Message}")
            .Concat(Strings(AcceptanceBinding.Call(build, "Value", "missingBuiltins")).Select(b => $"missing builtin {b}")));

    private static List<string> Policies(string directory) =>
        [.. Directory.GetFiles(directory, "*.rego", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    private static string RepoFile(string relative) => Path.Combine([AcceptanceBinding.RepoRoot, .. relative.Split('/')]);

    private static IReadOnlyList<string> SplitList(string names) =>
        names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static List<string> Strings(object? list) =>
        list.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Select(item => item.Should().BeOfType<string>().Which).ToList();

    private static TempDirFixture NewTempDir() =>
        Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable)?.Trim() is { Length: > 0 } root
            ? new TempDirFixture(root)
            : new TempDirFixture();

    /// <summary>Starts a run whose case workspaces follow OPANET_E2E_FS_ROOT; fake cases never reach the acceptance journal.</summary>
    private object StartRun()
    {
        var variable = AcceptanceBinding.FsRootVariable;
        var value = Environment.GetEnvironmentVariable(variable);
        var started = AcceptanceBinding.StartRun(name => name == variable ? value : null);
        AcceptanceBinding.Get(started, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        return started;
    }

    private void BeginCase(string name)
    {
        this.caseName = name;
        var begun = AcceptanceBinding.Handler("case.begin", AcceptanceBinding.FakeRequest("case.begin", string.Empty, this.run!, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
    }

    private void EndCase()
    {
        var ended = AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run!, this.caseName!))!;
        Strings(AcceptanceBinding.Call(ended, "Value", "leaks")).Should().BeEmpty();
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
    }

    /// <summary>Builds <paramref name="policies"/> (absolute paths) together in a case of its own, then ends the case.</summary>
    private object BuildInFreshCase(string name, IReadOnlyList<string> policies)
    {
        this.run = this.StartRun();
        this.BeginCase(name);
        try
        {
            var yaml = new StringBuilder("modulePaths:\n");
            foreach (var policy in policies)
            {
                yaml.Append("  - ").Append(AcceptanceBinding.Quote(policy)).Append('\n');
            }

            return this.Step("engine.build", yaml.ToString());
        }
        finally
        {
            this.EndCase();
        }
    }

    /// <summary>Runs <paramref name="action"/> through the real handler and checks its capture against the catalog.</summary>
    private object Step(string action, string yaml)
    {
        var capture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, capture);
        return capture;
    }

    private string NewWorkspace()
    {
        var path = (string)AcceptanceBinding.Call(this.Step("fixture.workspace", string.Empty), "Text", "path")!;
        Directory.Exists(path).Should().BeTrue();
        var root = AcceptanceBinding.Get(this.run!, "FsRoot") as string ?? Path.Combine(Path.GetTempPath(), TempDirFixture.RootDirectoryName);
        path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, PathComparison)
            .Should().BeTrue("{0} is a TempDirFixture under {1}", path, root);

        // Safety net only: if case.end never runs, the scenario still removes the directory.
        this.disposables.Add(new AcceptanceBinding.DeleteDirectory(path));
        return path;
    }

    private sealed record CopySource(string CatalogId, string Step, string From, string Path);
}
