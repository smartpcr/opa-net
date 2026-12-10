// -----------------------------------------------------------------------
// <copyright file="application-authorization-fixturesSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.integration_fixtures_h6;

using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>application-authorization-fixtures.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Integration Fixtures H6", Stage 7.2 Application Authorization Fixtures). The committed
/// <c>testdata/integration/authz</c> fixtures and suite 28 are read read-only from the checkout. The real
/// <c>IntegrationFixtureTests</c> methods, <c>GuardSuite</c>, <c>GuardRules</c> and the <c>case.*</c>, <c>fixture.*</c>,
/// <c>engine.build</c> and <c>engine.eval</c> handlers run in-process through <see cref="AcceptanceBinding"/>, loaded
/// from <c>OpaNet.Acceptance.UnitTest</c>'s output folder; only BCL types cross the load-context boundary.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class ApplicationAuthorizationFixturesSteps
{
    private const string FeatureTitle = "integration_fixtures_h6_application_authorization_fixtures";

    private const string IntegrationRoot = "testdata/integration";
    private const string IntegrationFixtureTestsType = "OpaNet.Acceptance.UnitTest.IntegrationFixtureTests";
    private const string GuardRulesType = "OpaNet.Acceptance.UnitTest.GuardRules";
    private const string GuardSuiteType = "OpaNet.Acceptance.UnitTest.GuardSuite";
    private const string LedgerCaseType = "OpaNet.Acceptance.Ledger.LedgerCase";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, object> directoryBuilds = new(StringComparer.Ordinal);
    private readonly List<AllowRow> allowRows = [];
    private readonly List<(string Input, IReadOnlyList<string> Reasons, object Eval)> decisions = [];

    private object? run;
    private string? caseName;
    private string? workspace;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Scenario: Authorization fixtures compile ----------------

    [Given("the checked-out {string} holds the policies {string} and the data {string}")]
    public void GivenTheCheckedOutDirectoryHoldsThePoliciesAndData(string directory, string policies, string data)
    {
        var full = RepoFile(directory);
        Directory.Exists(full).Should().BeTrue("{0} is committed", directory);
        Policies(full).Select(Path.GetFileName).Should().Equal(SplitList(policies), "{0} holds exactly these policies", directory);
        foreach (var file in SplitList(data))
        {
            File.Exists(Path.Combine(full, file)).Should().BeTrue("{0}/{1} is committed", directory, file);
        }
    }

    [When("IntegrationFixtureTests compiles every policy")]
    public void WhenIntegrationFixtureTestsCompilesEveryPolicy()
    {
        RunTestMethod("EveryCommittedPolicy_CompilesWithZeroErrorsAndZeroMissingBuiltins");
        RunTestMethod("AuthorizationPolicy_CompilesThroughTheEngineBuilder_WithRegisteredBuiltinsOnly");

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

    [Then("the {string} policies build through {string} with ok true, {int} errors and {int} missing builtins")]
    public void ThenTheDirectoryBuilds(string directory, string action, int errors, int missing)
    {
        action.Should().Be("engine.build");
        this.directoryBuilds.Should().ContainKey(directory);
        AssertBuild(this.directoryBuilds[directory], directory, errors, missing);
    }

    [Then("the {string} build profile holds the builtins {string} the policy calls")]
    public void ThenTheBuildProfileHoldsTheBuiltins(string directory, string builtins)
    {
        var profile = Strings(AcceptanceBinding.Call(this.directoryBuilds[directory], "Value", "profile"));
        profile.Should().Contain(SplitList(builtins));

        var text = string.Join("\n", Policies(RepoFile($"{IntegrationRoot}/{directory}")).Select(File.ReadAllText));
        foreach (var builtin in SplitList(builtins))
        {
            text.Should().Contain(builtin + "(", "the {0} policy calls {1}", directory, builtin);
        }
    }

    [Then("every committed fixture directory under {string} builds with ok true and {int} errors")]
    public void ThenEveryFixtureDirectoryBuilds(string root, int errors)
    {
        root.Should().Be(IntegrationRoot);
        this.directoryBuilds.Keys.Should().Contain(["k8s", "authz"]);
        foreach (var (directory, build) in this.directoryBuilds)
        {
            AssertBuild(build, directory, errors, 0);
        }
    }

    [Then("every path the {string} cases of suite {string} copy or name exists under {string}")]
    public void ThenEveryPathTheCasesCopyOrNameExists(string stage, string suiteName, string directory)
    {
        RunTestMethod("EveryAuthorizationPathAStageH6CaseCopiesOrNames_ExistsUnderTheAuthzFixtures");

        var suite = ParseSuite(suiteName);
        var copies = ((IEnumerable)AcceptanceBinding.CallStatic(GuardRulesType, "FixtureCopySources", suite, StagePredicate(stage))!)
            .Cast<object>()
            .Select(source => (
                Case: (string)AcceptanceBinding.Get(AcceptanceBinding.Get(AcceptanceBinding.Get(source, "Case")!, "Tags")!, "CatalogId")!,
                Step: (string)AcceptanceBinding.Get(source, "Step")!,
                Path: (string)AcceptanceBinding.Get(source, "Path")!))
            .ToList();
        copies.Should().NotBeEmpty("the {0} cases of suite {1} copy the authz fixtures", stage, suiteName);
        foreach (var copy in copies)
        {
            IsUnder(copy.Path, directory).Should().BeTrue("{0} {1} copies '{2}'", copy.Case, copy.Step, copy.Path);
            Exists(copy.Path).Should().BeTrue("{0} {1} copies '{2}', which is committed", copy.Case, copy.Step, copy.Path);
        }

        FixtureCopiesExist(suite, stage).Should().BeEmpty();

        // The workspace paths the copying cases build from (modulePaths, dataPaths, path, inputPath under "authz/").
        var copiedAs = directory[(directory.LastIndexOf('/') + 1)..] + "/";
        var named = this.WorkspacePaths(suite, stage, copiedAs).ToList();
        named.Select(n => n.Case).Distinct().Should().BeEquivalentTo(copies.Select(c => c.Case).Distinct());
        foreach (var path in named)
        {
            Exists($"{IntegrationRoot}/{path.Path}").Should().BeTrue("{0} {1} names '{2}', which is committed under {3}", path.Case, path.Step, path.Path, directory);
        }
    }

    // ---------------- Scenarios: the fixtures evaluate as the cases expect ----------------

    [Given("a case workspace into which {string} copies {string} as {string}")]
    public void GivenACaseWorkspaceWithTheFixturesCopied(string action, string from, string to)
    {
        action.Should().Be("fixture.copy");
        this.run = this.StartRun();
        this.BeginCase("auth-fixtures");
        this.workspace = this.NewWorkspace();

        var copied = this.Step(action, $"from: {AcceptanceBinding.Quote(from)}\nto: {AcceptanceBinding.Quote(to)}");
        var destination = (string)AcceptanceBinding.Call(copied, "Text", "path")!;
        destination.Should().Be(Path.Combine(this.workspace, to));

        var committed = RepoFile(from);
        var expected = Directory.GetFiles(committed, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(committed, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        Strings(AcceptanceBinding.Call(copied, "Value", "files")).Should().BeEquivalentTo(expected);
        foreach (var relative in expected)
        {
            File.ReadAllBytes(Path.Combine([destination, .. relative.Split('/')]))
                .Should().Equal(File.ReadAllBytes(Path.Combine([committed, .. relative.Split('/')])), "{0} is copied byte for byte", relative);
        }
    }

    [Given("{string} builds an engine from {string} with data {string} with ok true and {int} errors")]
    public void GivenAnEngineBuilt(string action, string modules, string data, int errors)
    {
        action.Should().Be("engine.build");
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

        AssertBuild(this.Step(action, yaml.ToString()), modules, errors, 0);
    }

    [When("{string} evaluates {string} for these inputs of case {string}:")]
    public void WhenEngineEvalEvaluatesTheAllowInputs(string action, string query, string catalogId, DataTable table)
    {
        action.Should().Be("engine.eval");
        query.Should().Be("data.app.authz.allow");
        foreach (var row in table.Rows)
        {
            var input = $"{{ user: {row["user"]}, action: {row["action"]}, resource: {{ type: {row["type"]}, tenant: {row["tenant"]} }} }}";
            var eval = this.Step(action, $"query: {query}\ninput: {input}");
            this.allowRows.Add(new AllowRow(catalogId, row["user"], row["action"], row["type"], row["tenant"], bool.Parse(row["expected"]), eval));
        }
    }

    [Then("the results are true and false, each defined and with no error")]
    public void ThenTheResultsAreTrueAndFalse()
    {
        this.allowRows.Select(r => r.Expected).Should().Equal([true, false], "the scenario evaluates one allowed and one denied input");
        foreach (var row in this.allowRows)
        {
            var what = $"{row.Case} {row.User} {row.Action} {row.Type} in {row.Tenant}";
            AcceptanceBinding.Call(row.Eval, "Value", "error").Should().BeNull(what);
            AcceptanceBinding.Call(row.Eval, "Value", "defined").Should().Be(true, "{0} is defined: a denial is false, not undefined", what);
            AcceptanceBinding.Call(row.Eval, "Value", "value").Should().Be(row.Expected, what);
        }
    }

    [Then("suite {string} case {string} evaluates those inputs and asserts the same results")]
    public void ThenTheSuiteCaseAssertsTheSameResults(string suiteName, string catalogId)
    {
        var tests = (IList)AcceptanceBinding.Call(AcceptanceBinding.Get(ParseSuite(suiteName), "Root")!, "List", "tests")!;
        var testCase = tests.Cast<object>().Single(t =>
            (AcceptanceBinding.Call(t, "List", "tags") as IList)?.Cast<object?>().Contains(catalogId) == true);
        var steps = ((IList)AcceptanceBinding.Call(testCase, "List", "steps")!).Cast<object>().ToList();

        var eval = steps.Single(s => AcceptanceBinding.Call(s, "Text", "action") as string == "engine.eval"
            && AcceptanceBinding.Call(s, "Text", "query") as string == "data.app.authz.allow");
        var input = AcceptanceBinding.Call(eval, "Map", "input")!;
        var resource = AcceptanceBinding.Call(input, "Map", "resource")!;
        AcceptanceBinding.Call(input, "Text", "user").Should().Be("${row.user}");
        AcceptanceBinding.Call(input, "Text", "action").Should().Be("${row.action}");
        AcceptanceBinding.Call(resource, "Text", "type").Should().Be("${row.type}");
        AcceptanceBinding.Call(resource, "Text", "tenant").Should().Be("${row.tenant}");

        var capture = (string)AcceptanceBinding.Call(eval, "Text", "captureAs")!;
        var rows = ((IList)AcceptanceBinding.Call(eval, "List", "table")!).Cast<object>().ToList();
        var asserts = steps.SelectMany(s => (AcceptanceBinding.Call(s, "List", "asserts") as IList)?.Cast<object>() ?? []).ToList();

        foreach (var row in this.allowRows)
        {
            row.Case.Should().Be(catalogId);
            var index = rows.FindIndex(r =>
                AcceptanceBinding.Call(r, "Text", "user") as string == row.User &&
                AcceptanceBinding.Call(r, "Text", "action") as string == row.Action &&
                AcceptanceBinding.Call(r, "Text", "type") as string == row.Type &&
                AcceptanceBinding.Call(r, "Text", "tenant") as string == row.Tenant);
            index.Should().BeGreaterThanOrEqualTo(0, "{0}'s table evaluates {1} {2} {3} in {4}", catalogId, row.User, row.Action, row.Type, row.Tenant);

            var key = row.Expected ? "isTrue" : "isFalse";
            asserts.Should().Contain(
                a => AcceptanceBinding.Call(a, "Text", "var") as string == $"{capture}.{index}.value" && (bool)AcceptanceBinding.Call(a, "Has", key)!,
                "{0} asserts {1}.{2}.value {3}", catalogId, capture, index, key);
        }
    }

    [When("{string} evaluates {string} for these inputs:")]
    public void WhenEngineEvalEvaluatesTheDecisionInputs(string action, string query, DataTable table)
    {
        action.Should().Be("engine.eval");
        query.Should().Be("data.app.authz.decision");
        foreach (var row in table.Rows)
        {
            var eval = this.Step(action, $"query: {query}\ninput: {row["input"]}");
            this.decisions.Add((row["input"], row["reasons"].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), eval));
        }
    }

    [Then("every decision has allow false and exactly its listed reasons, with no error")]
    public void ThenEveryDecisionDenies()
    {
        this.decisions.Should().NotBeEmpty();
        foreach (var (input, reasons, eval) in this.decisions)
        {
            AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull(input);
            var decision = AcceptanceBinding.Call(eval, "Value", "value");
            decision.Should().NotBeNull("{0} has a decision", input);
            AcceptanceBinding.Call(decision!, "Value", "allow").Should().Be(false, input);
            Strings(AcceptanceBinding.Call(decision!, "Value", "reasons")).Should().Equal(reasons, input);
        }
    }

    [Then("{string} removes that case's workspace")]
    public void ThenCaseEndRemovesTheWorkspace(string action)
    {
        action.Should().Be("case.end");
        this.EndCase();
        Directory.Exists(this.workspace).Should().BeFalse("case.end disposes the case's TempDirFixture workspace");
    }

    [Then("IntegrationFixtureTests' own check {string} passes")]
    public void ThenIntegrationFixtureTestsOwnCheckPasses(string method) => RunTestMethod(method);

    // ---------------- shared ----------------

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

    private static object ParseSuite(string name) =>
        AcceptanceBinding.CallStatic(GuardSuiteType, "Parse", name, File.ReadAllText(RepoFile($"tests/bdd/suites/{name}.yml")))!;

    private static IReadOnlyList<string> FixtureCopiesExist(object suite, string stage)
    {
        var suites = Array.CreateInstance(AcceptanceBinding.Type(GuardSuiteType), 1);
        suites.SetValue(suite, 0);
        Func<string, bool> exists = Exists;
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
        Strings(AcceptanceBinding.Call(build, "Value", "missingBuiltins")).Should().HaveCount(missing, "{0} calls only registered builtins", what);
    }

    private static string Describe(object build) =>
        string.Join("; ", ((IEnumerable)AcceptanceBinding.Call(build, "Value", "errors")!).Cast<object>()
            .Select(error => $"{AcceptanceBinding.Call(error, "Value", "code")}: {AcceptanceBinding.Call(error, "Value", "message")}")
            .Concat(Strings(AcceptanceBinding.Call(build, "Value", "missingBuiltins")).Select(b => $"missing builtin {b}")));

    private static List<string> Policies(string directory) =>
        [.. Directory.GetFiles(directory, "*.rego", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    private static string RepoFile(string relative) => Path.Combine([AcceptanceBinding.RepoRoot, .. relative.Split('/')]);

    private static bool Exists(string relative) => File.Exists(RepoFile(relative)) || Directory.Exists(RepoFile(relative));

    private static bool IsUnder(string path, string directory) =>
        path == directory || path.StartsWith(directory + "/", StringComparison.Ordinal);

    private static IReadOnlyList<string> SplitList(string names) =>
        names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static List<string> Strings(object? list) =>
        list.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Select(item => item.Should().BeOfType<string>().Which).ToList();

    /// <summary>The workspace paths under <paramref name="prefix"/> each <paramref name="stage"/> case's steps name, with the case and step.</summary>
    private IEnumerable<(string Case, string Step, string Path)> WorkspacePaths(object suite, string stage, string prefix)
    {
        var tests = (IList)AcceptanceBinding.Call(AcceptanceBinding.Get(suite, "Root")!, "List", "tests")!;
        var isStage = StagePredicate(stage);
        foreach (var ledgerCase in ((IEnumerable)AcceptanceBinding.Get(AcceptanceBinding.Get(suite, "Ledger")!, "Cases")!).Cast<object>())
        {
            if (isStage.DynamicInvoke(ledgerCase) is not true)
            {
                continue;
            }

            var catalogId = (string)AcceptanceBinding.Get(AcceptanceBinding.Get(ledgerCase, "Tags")!, "CatalogId")!;
            var caseMap = tests[(int)AcceptanceBinding.Get(ledgerCase, "Index")!]!;
            foreach (var list in (string[])["setup", "steps", "cleanup"])
            {
                var steps = (AcceptanceBinding.Call(caseMap, "List", list) as IList)?.Cast<object?>().ToList() ?? [];
                for (var index = 0; index < steps.Count; index++)
                {
                    if (steps[index] is not { } step || step.GetType().Name != "OrderedMap")
                    {
                        continue;
                    }

                    var named = new List<string?> { AcceptanceBinding.Call(step, "Text", "path") as string, AcceptanceBinding.Call(step, "Text", "inputPath") as string };
                    foreach (var key in (string[])["modulePaths", "dataPaths"])
                    {
                        named.AddRange((AcceptanceBinding.Call(step, "List", key) as IList)?.Cast<object?>().Select(p => p as string) ?? []);
                    }

                    foreach (var path in named.OfType<string>().Where(p => p.StartsWith(prefix, StringComparison.Ordinal)))
                    {
                        yield return (catalogId, $"{list}[{index}]", path);
                    }
                }
            }
        }
    }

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

    private sealed record AllowRow(string Case, string User, string Action, string Type, string Tenant, bool Expected, object Eval);
}
