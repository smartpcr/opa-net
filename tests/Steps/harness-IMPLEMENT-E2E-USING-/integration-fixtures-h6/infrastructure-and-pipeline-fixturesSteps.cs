// -----------------------------------------------------------------------
// <copyright file="infrastructure-and-pipeline-fixturesSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.integration_fixtures_h6;

using System.Collections;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>infrastructure-and-pipeline-fixtures.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Integration Fixtures H6", Stage 7.3 Infrastructure and Pipeline Fixtures). The committed
/// <c>testdata/integration/{terraform,cicd,cloud}</c> fixtures, suite 28 and <c>.gitattributes</c> are read read-only
/// from the checkout. The real <c>IntegrationFixtureTests</c> methods (every <c>[DataRow]</c> of the parameterized ones),
/// <c>GuardRules</c> and the <c>case.*</c>, <c>fixture.*</c>, <c>engine.build</c> and <c>engine.eval</c> handlers run
/// in-process through <see cref="AcceptanceBinding"/>; <c>git check-attr</c> runs as a child process.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class InfrastructureAndPipelineFixturesSteps
{
    private const string FeatureTitle = "integration_fixtures_h6_infrastructure_and_pipeline_fixtures";

    private const string IntegrationRoot = "testdata/integration";
    private const string AuthSuitePath = "tests/bdd/suites/28-application-and-authorization-integration.yml";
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
    private object? copyCapture;
    private string? copySource;
    private object? evalCapture;
    private IReadOnlyList<string>? fixtures;
    private Dictionary<string, string>? attributes;
    private TempDirFixture? scratchRepo;
    private string? probedPath;
    private string? probedValue;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Scenario: Infrastructure fixtures compile ----------------

    [Given("the checked-out {string} hold exactly the policies {string}")]
    public void GivenTheCheckedOutDirectoriesHoldThePolicies(string directories, string policies)
    {
        var dirs = SplitList(directories);
        var files = SplitList(policies);
        dirs.Should().HaveSameCount(files);
        foreach (var (directory, policy) in dirs.Zip(files))
        {
            Directory.Exists(RepoFile(directory)).Should().BeTrue("{0} is committed", directory);
            Policies(RepoFile(directory)).Select(Path.GetFileName).Should().Equal([policy], "{0} holds exactly {1}", directory, policy);
        }
    }

    [When("IntegrationFixtureTests compiles every infrastructure policy")]
    public void WhenIntegrationFixtureTestsCompilesEveryInfrastructurePolicy()
    {
        RunTestMethod("EveryCommittedPolicy_CompilesWithZeroErrorsAndZeroMissingBuiltins");
        RunDataRows("InfrastructurePolicies_CompileThroughTheEngineBuilder_WithRegisteredBuiltinsOnly").Should().Be(3);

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

    [Then("{string} each compile with ok true, {int} errors and {int} missing builtins")]
    public void ThenEachDirectoryCompiles(string directories, int errors, int missing)
    {
        this.directoryBuilds.Keys.Should().Contain(SplitList(directories));
        foreach (var (directory, build) in this.directoryBuilds)
        {
            AssertBuild(build, directory, errors, missing);
        }
    }

    [Then("the {string} build profile holds the builtins {string} the policy calls")]
    public void ThenTheBuildProfileHoldsTheBuiltins(string directory, string builtins)
    {
        Strings(AcceptanceBinding.Call(this.directoryBuilds[directory], "Value", "profile")).Should().Contain(SplitList(builtins));

        var text = string.Join("\n", Policies(RepoFile($"{IntegrationRoot}/{directory}")).Select(File.ReadAllText));
        foreach (var builtin in SplitList(builtins))
        {
            text.Should().Contain(builtin + "(", "the {0} policy calls {1}", directory, builtin);
        }
    }

    [Then("every infrastructure path the cases {string} copy is one of {string} and is committed")]
    public void ThenEveryInfrastructurePathIsCommitted(string cases, string paths)
    {
        var roots = SplitList(paths);
        var sources = new List<(string CatalogId, string Path)>();
        foreach (var file in Directory.GetFiles(RepoFile("tests/bdd/suites"), "*.yml").Order(StringComparer.Ordinal))
        {
            var suite = AcceptanceBinding.CallStatic(GuardSuiteType, "Parse", Path.GetFileNameWithoutExtension(file), File.ReadAllText(file))!;
            var collected = (IEnumerable)AcceptanceBinding.CallStatic(GuardRulesType, "FixtureCopySources", suite, AnyCase())!;
            sources.AddRange(collected.Cast<object>()
                .Select(source => (
                    (string)AcceptanceBinding.Get(AcceptanceBinding.Get(AcceptanceBinding.Get(source, "Case")!, "Tags")!, "CatalogId")!,
                    (string)AcceptanceBinding.Get(source, "Path")!))
                .Where(source => roots.Any(root => source.Item2 == root || source.Item2.StartsWith(root + "/", StringComparison.Ordinal))));
        }

        sources.Select(s => s.CatalogId).Distinct().Should().BeEquivalentTo(SplitList(cases));
        sources.Select(s => s.Path).Distinct().Should().BeEquivalentTo(roots);
        sources.Should().OnlyContain(s => Directory.Exists(RepoFile(s.Path)) || File.Exists(RepoFile(s.Path)));
    }

    // ---------------- Scenario Outline: a copied infrastructure policy denies what its case asserts ----------------

    [Given("a fresh case workspace holding the files {string} writes with {string}")]
    public void GivenAFreshCaseWorkspace(string name, string action)
    {
        action.Should().Be("fixture.writeFiles");
        this.run = this.StartRun();
        this.BeginCase(name);
        this.workspace = this.NewWorkspace();

        var writes = CaseSteps(name).Where(step => step.Action == action).ToList();
        writes.Should().NotBeEmpty("{0} writes its input with {1}", name, action);
        foreach (var write in writes)
        {
            this.Step(action, write.Yaml);
        }
    }

    [When("the case {string} runs its {string} of {string}")]
    public void WhenTheCaseRunsItsFixtureCopy(string name, string action, string from)
    {
        action.Should().Be("fixture.copy");
        var copy = CaseSteps(name).Where(step => step.Action == action && step.From == from).Should().ContainSingle(
            "{0} copies {1} once", name, from).Which;
        this.copySource = from;
        this.copyCapture = this.Step(action, copy.Yaml);
        ((string)AcceptanceBinding.Call(this.copyCapture, "Text", "path")!)
            .Should().StartWith(this.workspace!, "{0} copies into its own workspace", name);
    }

    [When("{string} builds the copied {string} policies and {string} evaluates {string} with input {string}")]
    public void WhenTheEngineBuildsAndEvaluates(string build, string directory, string eval, string query, string input)
    {
        build.Should().Be("engine.build");
        eval.Should().Be("engine.eval");

        // The .rego files fixture.copy reported, as workspace paths (engine.build takes files, not a folder, in the C# binding).
        var modules = Strings(AcceptanceBinding.Call(this.copyCapture!, "Value", "files"))
            .Where(file => file.EndsWith(".rego", StringComparison.Ordinal))
            .Select(file => AcceptanceBinding.Quote($"{directory}/{file}"))
            .ToList();
        modules.Should().NotBeEmpty("{0} holds a policy", directory);
        var built = this.Step(build, $"name: {directory}\nmodulePaths: [{string.Join(", ", modules)}]\n");
        AssertBuild(built, directory, 0, 0);

        this.evalCapture = this.Step(eval, $"engine: {directory}\nquery: {AcceptanceBinding.Quote(query)}\ninputPath: {AcceptanceBinding.Quote(input)}\n");
    }

    [Then(@"^the evaluation has no error and denies exactly \[(.*)\]$")]
    public void ThenTheEvaluationDeniesExactly(string denies)
    {
        AcceptanceBinding.Call(this.evalCapture!, "Value", "error").Should().BeNull();
        AcceptanceBinding.Call(this.evalCapture!, "Value", "defined").Should().Be(true);
        Strings(AcceptanceBinding.Call(this.evalCapture!, "Value", "value")).Should().BeEquivalentTo(QuotedList(denies));
    }

    [Then(@"^IntegrationFixtureTests' own data row for ""([^""]+)"" and ""([^""]+)"" passes and expects \[(.*)\]$")]
    public void ThenTheOwnDataRowPasses(string name, string input, string denies)
    {
        var method = TestMethod("InfrastructurePolicies_DenyExactlyWhatTheirCaseAsserts_ForTheCasesOwnInput");
        var row = DataRows(method).Should().ContainSingle(
            r => (string)r[0]! == name && (string)r[2]! == Path.GetFileName(input), "one data row covers {0} {1}", name, input).Which;
        ((string)row[3]!).Split('|', StringSplitOptions.RemoveEmptyEntries).Should().BeEquivalentTo(QuotedList(denies));
        AcceptanceBinding.Call(AcceptanceBinding.New(IntegrationFixtureTestsType), method.Name, row);
    }

    [Then("every file the {string} wrote is byte for byte the committed file")]
    public void ThenEveryCopiedFileIsByteForByte(string action)
    {
        action.Should().Be("fixture.copy");
        var destination = (string)AcceptanceBinding.Call(this.copyCapture!, "Text", "path")!;
        var committed = RepoFile(this.copySource!);
        var expected = Directory.GetFiles(committed, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(committed, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        expected.Should().Contain(p => p.EndsWith(".rego", StringComparison.Ordinal));

        Strings(AcceptanceBinding.Call(this.copyCapture!, "Value", "files")).Should().BeEquivalentTo(expected);
        foreach (var relative in expected)
        {
            File.ReadAllBytes(Path.Combine([destination, .. relative.Split('/')]))
                .Should().Equal(File.ReadAllBytes(Path.Combine([committed, .. relative.Split('/')])), "{0} is copied byte for byte", relative);
        }
    }

    [Then("{string} removes the case's workspace")]
    public void ThenCaseEndRemovesTheWorkspace(string action)
    {
        action.Should().Be("case.end");
        this.EndCase();
        Directory.Exists(this.workspace).Should().BeFalse("case.end disposes the case's TempDirFixture workspace");
    }

    // ---------------- Scenario: Fixtures keep raw line endings ----------------

    [Given("the checked-out {string} declares {string}")]
    public void GivenTheCheckedOutGitAttributesDeclares(string file, string line) =>
        File.ReadAllLines(RepoFile(file)).Select(l => l.Trim()).Should().Contain(line);

    [When("{string} runs in the checkout for every file under {string}")]
    public void WhenGitCheckAttrRunsInTheCheckout(string command, string directory)
    {
        command.Should().Be("git check-attr text");
        var root = RepoFile(directory.TrimEnd('/'));
        this.fixtures = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(AcceptanceBinding.RepoRoot, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();
        this.fixtures.Should().NotBeEmpty();
        this.attributes = CheckAttrText(AcceptanceBinding.RepoRoot, this.fixtures);
    }

    [Then("the attribute is {string} for each of them, including {string}")]
    public void ThenTheAttributeIsForEach(string value, string including)
    {
        this.attributes!.Keys.Should().BeEquivalentTo(this.fixtures);
        this.fixtures.Should().Contain(SplitList(including).Select(p => $"{IntegrationRoot}/{p}"));
        this.attributes.Should().OnlyContain(a => a.Value == value, "testdata/** -text leaves every fixture byte as is");
    }

    [Then("the control path {string} reports {string}")]
    public void ThenTheControlPathReports(string path, string value) =>
        CheckAttrText(AcceptanceBinding.RepoRoot, [path])[path].Should().Be(value, "the probe tells a text path from a -text one");

    // ---------------- Scenario: without the testdata rule the path is no longer unset ----------------

    [Given("a scratch git repository whose {string} is the checked-out one without the line {string}")]
    public void GivenAScratchGitRepository(string file, string line)
    {
        this.scratchRepo = NewTempDir();
        this.disposables.Add(this.scratchRepo);
        Git(this.scratchRepo.Path, "init", "-q");

        var original = File.ReadAllText(RepoFile(file));
        var without = Regex.Replace(original, $@"^{Regex.Escape(line)}[ \t]*\r?\n", string.Empty, RegexOptions.Multiline);
        without.Should().NotBe(original, "the checked-out {0} declares {1}", file, line);
        File.WriteAllText(Path.Combine(this.scratchRepo.Path, file), without);
    }

    [When("{string} runs there for {string}")]
    public void WhenGitCheckAttrRunsThere(string command, string path)
    {
        command.Should().Be("git check-attr text");
        this.probedPath = path;
        this.probedValue = CheckAttrText(this.scratchRepo!.Path, [path])[path];
    }

    [Then("the attribute is {string}")]
    public void ThenTheAttributeIs(string value) => this.probedValue.Should().Be(value);

    [Then("with the checked-out {string} restored the attribute is {string}")]
    public void ThenWithTheCheckedOutFileRestored(string file, string value)
    {
        File.Copy(RepoFile(file), Path.Combine(this.scratchRepo!.Path, file), overwrite: true);
        CheckAttrText(this.scratchRepo.Path, [this.probedPath!])[this.probedPath!].Should().Be(value);
    }

    // ---------------- shared ----------------

    [Then("IntegrationFixtureTests' own check {string} passes")]
    public void ThenIntegrationFixtureTestsOwnCheckPasses(string method) => RunTestMethod(method);

    private static MethodInfo TestMethod(string name)
    {
        var type = AcceptanceBinding.Type(IntegrationFixtureTestsType);
        var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
        method.Should().NotBeNull("{0}.{1} exists", type.Name, name);
        var attributes = method!.GetCustomAttributes().Select(a => a.GetType().Name).ToList();
        attributes.Should().Contain("TestMethodAttribute", "{0} runs on the gate", name).And.NotContain("IgnoreAttribute");
        return method;
    }

    /// <summary>Runs one parameterless <c>[TestMethod]</c> of the real <c>IntegrationFixtureTests</c>; a failed assertion surfaces unchanged.</summary>
    private static void RunTestMethod(string name)
    {
        TestMethod(name).GetParameters().Should().BeEmpty();
        AcceptanceBinding.Call(AcceptanceBinding.New(IntegrationFixtureTestsType), name);
    }

    /// <summary>Runs every <c>[DataRow]</c> of a parameterized <c>[TestMethod]</c>; returns the number of rows run.</summary>
    private static int RunDataRows(string name)
    {
        var method = TestMethod(name);
        var rows = DataRows(method);
        rows.Should().NotBeEmpty("{0} is data-driven", name);
        foreach (var row in rows)
        {
            AcceptanceBinding.Call(AcceptanceBinding.New(IntegrationFixtureTestsType), name, row);
        }

        return rows.Count;
    }

    private static List<object?[]> DataRows(MethodInfo method) =>
        method.GetCustomAttributes().Where(a => a.GetType().Name == "DataRowAttribute")
            .Select(a => (object?[])a.GetType().GetProperty("Data")!.GetValue(a)!)
            .ToList();

    /// <summary>A <c>Func&lt;LedgerCase, bool&gt;</c> over the binding's own <c>LedgerCase</c> type that accepts every case.</summary>
    private static Delegate AnyCase()
    {
        var caseType = AcceptanceBinding.Type(LedgerCaseType);
        var testCase = Expression.Parameter(caseType, "testCase");
        return Expression.Lambda(typeof(Func<,>).MakeGenericType(caseType, typeof(bool)), Expression.Constant(true), testCase).Compile();
    }

    /// <summary>
    /// The <c>steps:</c> of case <paramref name="name"/> in suite 28, each as the YAML mapping the suite author wrote
    /// (sliced from the checked-out file, so the scenario replays the case's own steps rather than a copy of them).
    /// </summary>
    private static List<CaseStep> CaseSteps(string name)
    {
        var lines = File.ReadAllLines(RepoFile(AuthSuitePath));
        var start = Array.FindIndex(lines, l => l == $"  - name: {name}");
        start.Should().BeGreaterThan(-1, "suite 28 has the case {0}", name);
        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("  - name: ", StringComparison.Ordinal));
        end = end < 0 ? lines.Length : end;

        var steps = Array.FindIndex(lines, start, end - start, l => l == "    steps:");
        steps.Should().BeGreaterThan(-1, "{0} has steps", name);
        var stop = Array.FindIndex(lines, steps + 1, end - steps - 1, l => l.Length > 0 && !l.StartsWith("     ", StringComparison.Ordinal));
        stop = stop < 0 ? end : stop;

        var result = new List<CaseStep>();
        StringBuilder? item = null;
        for (var i = steps + 1; i < stop; i++)
        {
            var line = lines[i];
            if (line.StartsWith("      - ", StringComparison.Ordinal))
            {
                Add();
                item = new StringBuilder();
                line = new string(' ', 8) + line[8..];
            }

            item?.Append(line.Length >= 8 ? line[8..] : line.TrimStart()).Append('\n');
        }

        Add();
        return result;

        void Add()
        {
            if (item is null)
            {
                return;
            }

            var yaml = item.ToString();
            var action = Regex.Match(yaml, @"^action: (\S+)", RegexOptions.Multiline).Groups[1].Value;
            var from = Regex.Match(yaml, @"^from: (\S+)", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;
            result.Add(new CaseStep(action, from, yaml));
        }
    }

    /// <summary>Runs <c>git check-attr -z text</c> in <paramref name="directory"/>, ignoring any user-level attributes file.</summary>
    private static Dictionary<string, string> CheckAttrText(string directory, IReadOnlyList<string> paths)
    {
        var output = Git(directory, ["-c", "core.attributesFile=", "check-attr", "-z", "text", "--", .. paths]);

        // -z: <path> NUL <attribute> NUL <value> NUL, repeated.
        var fields = output.Split('\0');
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i + 2 < fields.Length; i += 3)
        {
            result[fields[i]] = fields[i + 2];
        }

        return result;
    }

    private static string Git(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = directory,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var git = Process.Start(start) ?? throw new InvalidOperationException("git did not start");
        var stderr = git.StandardError.ReadToEndAsync();
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        git.ExitCode.Should().Be(0, "git {0} succeeds: {1}", string.Join(' ', arguments), stderr.GetAwaiter().GetResult());
        return output;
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

    private static IReadOnlyList<string> SplitList(string names) =>
        names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The double-quoted items of a Gherkin cell such as <c>"a", "b \"c\""</c>; empty for none.</summary>
    private static List<string> QuotedList(string text) =>
        [.. Regex.Matches(text, @"""((?:[^""\\]|\\.)*)""").Select(m => m.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal))];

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

    private sealed record CaseStep(string Action, string? From, string Yaml);
}
