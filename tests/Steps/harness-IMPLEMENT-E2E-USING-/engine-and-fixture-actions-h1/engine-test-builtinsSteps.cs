// -----------------------------------------------------------------------
// <copyright file="engine-test-builtinsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>engine-test-builtins.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Engine and
/// Fixture Actions H1", Stage 2.6 Engine Test Builtins). The real <c>engine.build</c> (<c>customBuiltins</c>),
/// <c>engine.eval</c> (<c>cancelWhenBuiltinEntered</c>, <c>timeoutMs</c>) and <c>case.*</c> handlers run through
/// <see cref="AcceptanceBinding"/> against the product closure, so <c>TestBuiltinSpec</c>, <c>TestBuiltinProbe</c> and
/// the bridge's <c>TestBuiltins</c> are exercised as a suite step would exercise them. Only BCL types cross the load
/// context boundary; harness objects are read by reflection.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class EngineTestBuiltinsSteps
{
    private const string FeatureTitle = "engine_and_fixture_actions_h1_engine_test_builtins";

    /// <summary>
    /// Bounds every step that can block. <see cref="Step"/> cancels the request's token at the budget and, independently
    /// of that token, stops waiting after the budget plus <see cref="StepGrace"/>, so a missed cancellation fails the
    /// step as timed out instead of hanging the run.
    /// </summary>
    private static readonly TimeSpan StepBudget = TimeSpan.FromSeconds(60);

    /// <summary>How long past <see cref="StepBudget"/> a handler may take to observe its cancelled token and return.</summary>
    private static readonly TimeSpan StepGrace = TimeSpan.FromSeconds(10);

    private static readonly Regex UnproducedKey = new("^key '(?<key>[A-Za-z]+)' is null, not (object|array)$", RegexOptions.CultureInvariant);

    /// <summary>The only (action, key) pairs whose catalog object/array type may be <see langword="null"/> in a capture.</summary>
    private static readonly HashSet<(string Action, string Key)> NullableUnproducedKeys =
    [
        ("engine.eval", "error"),
        ("engine.eval", "metrics"),
    ];

    private readonly Dictionary<string, object> captures = new(StringComparer.Ordinal);

    private object? run;
    private string? caseName;
    private object? endCapture;
    private string? suiteStep;
    private Exception? buildFailure;

    private string? bindingPrefix;
    private List<(string Method, Exception? Error)> hygieneOutcomes = [];

    // ---------------- shared: run, case and case.end ----------------

    [Given("an AcceptanceRun with no workspace root and no journal")]
    public void GivenAnAcceptanceRun()
    {
        // No scenario writes a file, so neither OPANET_E2E_FS_ROOT nor OPANET_ACCEPTANCE_JOURNAL reaches the run.
        this.run = AcceptanceBinding.StartRun(_ => null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        AcceptanceBinding.Get(this.run, "FsRoot").Should().BeNull();
    }

    [Given("case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string beginAction)
    {
        beginAction.Should().Be("case.begin");
        this.caseName = name;
        var begun = AcceptanceBinding.Handler(beginAction, AcceptanceBinding.FakeRequest(beginAction, string.Empty, this.run!, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
    }

    [When("{string} runs for case {string}")]
    public void WhenCaseEndRuns(string action, string name)
    {
        action.Should().Be("case.end");
        name.Should().Be(this.caseName);
        this.endCapture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, name));
    }

    [Then("the {string} capture reports disposed {int} and leaks {string}")]
    public void ThenTheCaseEndCaptureReports(string action, int disposed, string leaks)
    {
        this.endCapture.Should().NotBeNull("{0} returned its capture", action);
        AcceptanceBinding.Call(this.endCapture!, "Value", "disposed").Should().Be((long)disposed, "each engine still on the case is one resource on its ResourceStack");
        leaks.Should().Be("[]");
        List(AcceptanceBinding.Call(this.endCapture!, "Value", "leaks")).Should().BeEmpty();
    }

    [Then("the run holds no live case")]
    public void ThenTheRunHoldsNoLiveCase() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0);

    // ---------------- engine.build with customBuiltins ----------------

    [When("{string} runs with module {string} and customBuiltins")]
    public void WhenEngineBuildRuns(string action, string name, string docString)
    {
        action.Should().Be("engine.build");
        this.captures[action] = this.Step(action, BuildYaml(name, docString));
    }

    [When("{string} runs expecting a failure with module {string} and customBuiltins")]
    public void WhenEngineBuildFails(string action, string name, string docString)
    {
        action.Should().Be("engine.build");
        var act = () => this.Step(action, BuildYaml(name, docString));
        this.buildFailure = act.Should().Throw<Exception>().Which;
    }

    [Then("the {string} capture has ok true, no errors and no missing builtins, and its profile declares {string}")]
    public void ThenTheBuildSucceeded(string action, string builtin)
    {
        var built = this.captures[action];
        AcceptanceBinding.Call(built, "Value", "ok").Should().Be(true);
        AcceptanceBinding.Call(built, "Value", "errorCount").Should().Be(0L);
        List(AcceptanceBinding.Call(built, "Value", "errors")).Should().BeEmpty();
        List(AcceptanceBinding.Call(built, "Value", "missingBuiltins")).Should().BeEmpty();
        List(AcceptanceBinding.Call(built, "Value", "profile")).Should().Contain(builtin, "the bridge declares each test builtin in the engine's capabilities (D-17 (b))");
        AssertCatalogKeys(action, built);
    }

    [Then("the step failed with ActionException.Failed naming {string} and {string}")]
    public void ThenTheStepFailed(string parameter, string form)
    {
        this.buildFailure.Should().NotBeNull();
        AcceptanceBinding.IsActionException(this.buildFailure!).Should().BeTrue("an unsupported form fails the step (HC-17), got {0}", this.buildFailure!.GetType().FullName);
        AcceptanceBinding.Get(this.buildFailure!, "Reason").Should().Be(AcceptanceBinding.FailedReason, "the step fails, it does not time out or error");
        this.buildFailure!.Message.Should().Contain($"'{parameter}'").And.Contain(form).And.Contain("not implemented in the C# binding");
    }

    [Then("no engine {string} was registered on the case")]
    public void ThenNoEngineWasRegistered(string engine)
    {
        var key = (string)AcceptanceBinding.CallStatic("OpaNet.Acceptance.Drivers.EngineEntry", "KeyOf", engine)!;
        ((IDictionary)AcceptanceBinding.Get(this.Case(), "Items")!).Contains(key).Should().BeFalse("the spec is refused before the build");
        ((IEnumerable<string>)AcceptanceBinding.Get(AcceptanceBinding.Get(this.Case(), "Resources")!, "Names")!).Should().BeEmpty();
    }

    // ---------------- REGO-014, built as that case builds it ----------------

    [When("the {string} setup step {string} of REGO-014 in {string} runs as written")]
    public void WhenTheSuiteSetupStepRuns(string action, string engine, string suite)
    {
        action.Should().Be("engine.build");
        this.suiteStep = SuiteSetupStep(suite, "REGO-014", action, engine);
        this.captures[action] = this.Step(action, this.suiteStep);
    }

    [Then("that step declares {string} with behavior {string} and the rule {string}")]
    public void ThenThatStepDeclares(string builtin, string behavior, string rule)
    {
        this.suiteStep.Should().Contain($"- name: {builtin}").And.Contain($"behavior: {behavior}").And.Contain(rule);
    }

    [Then("the same rule and builtin in package {string}, built as engine {string}, gives {string} true with builtinCalls {string} {int}")]
    public void ThenTheSameRuleInPackage(string package, string engine, string query, string builtin, int calls)
    {
        var yaml = $"name: {engine}\nregoVersion: 2\n"
            + ModulesYaml($"{package}.rego", $"package {package}\n\np if true or {builtin}()\n")
            + $"customBuiltins:\n  - {{ name: {builtin}, decl: {{ args: [], result: boolean }}, behavior: throw }}\n";
        AcceptanceBinding.Call(this.Step("engine.build", yaml), "Value", "ok").Should().Be(true);
        var eval = this.Step("engine.eval", $"engine: {engine}\nquery: {query}");
        AcceptanceBinding.Call(eval, "Value", "value").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull();
        BuiltinCalls(eval, builtin).Should().Be((long)calls);
        this.ProbeEntries(engine, builtin).Should().Be(calls);
    }

    // ---------------- engine.eval ----------------

    [When("{string} runs with {string}")]
    public void WhenEngineEvalRuns(string action, string yaml)
    {
        action.Should().Be("engine.eval");
        this.captures[action] = this.Step(action, Unescape(yaml));
    }

    [Then("the {string} capture has error.code {string} and defined false")]
    public void ThenTheEvalWasCancelled(string action, string code)
    {
        var eval = this.captures[action];
        var error = AcceptanceBinding.Call(eval, "Value", "error");
        error.Should().NotBeNull("the evaluation was cancelled");
        AcceptanceBinding.Call(error!, "Value", "code").Should().Be(code);
        AcceptanceBinding.Call(eval, "Value", "defined").Should().Be(false);
        AcceptanceBinding.Call(eval, "Value", "value").Should().BeNull();
        AcceptanceBinding.Call(eval, "Value", "resultCount").Should().Be(0L);
    }

    [Then("the {string} capture has builtinCalls {string} {int}")]
    public void ThenTheEvalHasBuiltinCalls(string action, string builtin, int calls) =>
        BuiltinCalls(this.captures[action], builtin).Should().Be((long)calls);

    [Then("the {string} capture has exactly the catalog keys, in catalog order")]
    public void ThenTheCaptureHasTheCatalogKeys(string action) => AssertCatalogKeys(action, this.captures[action]);

    [Then("the {string} capture reports durationMs as a non-negative number, without asserting its value")]
    public void ThenDurationIsReported(string action)
    {
        // HC-8: the duration is reported, never asserted against a bound.
        var duration = AcceptanceBinding.Call(this.captures[action], "Value", "durationMs");
        duration.Should().NotBeNull();
        Convert.ToDouble(duration, CultureInfo.InvariantCulture).Should().BeGreaterThanOrEqualTo(0);
    }

    [Then("the TestBuiltinProbe of engine {string} counts {int} entry/entries into {string}")]
    public void ThenTheProbeCounts(string engine, int entries, string builtin) =>
        this.ProbeEntries(engine, builtin).Should().Be(entries);

    [Then("the {string} capture has value true, a null error and builtinCalls {string} {int}")]
    public void ThenTheShortCircuitHolds(string action, string builtin, int calls)
    {
        var eval = this.captures[action];
        AcceptanceBinding.Call(eval, "Value", "defined").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "value").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull("a builtin that throws was never called");
        BuiltinCalls(eval, builtin).Should().Be((long)calls, "true or ... short-circuits before the call");
    }

    [Then("the {string} capture has defined true, value {string} and builtinCalls {string} {int}")]
    public void ThenTheEvalReturnsTheLiteral(string action, string value, string builtin, int calls)
    {
        var eval = this.captures[action];
        AcceptanceBinding.Call(eval, "Value", "defined").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "value").Should().Be(value);
        AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull();
        BuiltinCalls(eval, builtin).Should().Be((long)calls);
    }

    [Then("the {string} capture has defined true, the number {int} as its value and builtinCalls {string} {int}")]
    public void ThenTheEvalReturnsTheZeroValue(string action, int value, string builtin, int calls)
    {
        var eval = this.captures[action];
        AcceptanceBinding.Call(eval, "Value", "defined").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "value").Should().Be((long)value, "a number result with no returns is the zero value 0");
        AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull();
        BuiltinCalls(eval, builtin).Should().Be((long)calls);
    }

    // ---------------- sleepMs and the hygiene scan ----------------

    [Given("the binding sources under {string} after this stage, including {string}, {string}, {string} and {string}")]
    public void GivenTheBindingSources(string prefix, string spec, string probe, string driver, string bridge)
    {
        this.bindingPrefix = prefix.TrimEnd('/') + "/";
        var files = HygieneScanner.SourceFiles(AcceptanceBinding.RepoRoot);
        foreach (var file in new[] { spec, probe, driver, bridge })
        {
            files.Should().Contain(this.bindingPrefix + file, "HygieneScanner scans every source this stage added or changed");
        }

        File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, (this.bindingPrefix + bridge).Replace('/', Path.DirectorySeparatorChar)))
            .Should().Contain("TestBuiltinSpec.Sleep", "the bridge implements sleepMs");
    }

    [When("TestHygieneTests runs in-process from the built {string}")]
    public void WhenTestHygieneTestsRuns(string project)
    {
        var type = SyntaxTests.Load(project).GetTypes().Where(t => t.Name == "TestHygieneTests").Should().ContainSingle().Subject;
        this.hygieneOutcomes = RunTestClass(type);
    }

    [Then("every TestHygieneTests test method passes")]
    public void ThenEveryHygieneTestPasses()
    {
        this.hygieneOutcomes.Select(o => o.Method).Should().Contain(["EveryTestProject_IsHygienic", "EveryAllowListEntry_StillMatchesAFinding"]);
        this.hygieneOutcomes.Where(o => o.Error is not null)
            .Select(o => $"{o.Method}: {o.Error!.GetType().Name}: {o.Error.Message}")
            .Should().BeEmpty("TestHygieneTests passes on the checkout after this stage");
    }

    [Then("HygieneScanner reports no {string} finding under {string}, and the allow-list excuses none there")]
    public void ThenNoRealWaitFinding(string rule, string prefix)
    {
        rule.Should().Be(HygieneRules.RealWait);
        var under = prefix.TrimEnd('/') + "/";
        under.Should().Be(this.bindingPrefix);
        HygieneScanner.Scan(AcceptanceBinding.RepoRoot, HygieneOptions.Strict)
            .Where(f => f.Rule == rule && f.Path.StartsWith(under, StringComparison.Ordinal))
            .Should().BeEmpty("sleepMs waits on the cancellation token's wait handle, never Thread.Sleep (HC-8)");
        HygieneScanner.ParseAllowList(File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, HygieneScanner.AllowListPath)))
            .Where(e => e.Rule == rule && e.Path.StartsWith(under, StringComparison.Ordinal))
            .Should().BeEmpty("no Thread.Sleep in the binding is excused");
    }

    [Then("a {string} builtin of {int} ms is cancelled as {string} once entered, so it waits on the evaluation's cancellation token")]
    public void ThenSleepMsIsCancellable(string behavior, int sleepMs, string code)
    {
        this.GivenAnAcceptanceRun();
        this.GivenACaseBegun("sleep", "case.begin");
        var yaml = ModulesYaml("p.rego", "package p\nw := t.stuck()\n")
            + $"customBuiltins:\n  - {{ name: t.stuck, decl: {{ args: [], result: string }}, behavior: {behavior}, sleepMs: {sleepMs} }}\n";
        AcceptanceBinding.Call(this.Step("engine.build", yaml), "Value", "ok").Should().Be(true);

        // A thread sleep ignores the token, so Step stops waiting after the budget and fails the step as timed out.
        var eval = this.Step("engine.eval", "query: data.p.w\ncancelWhenBuiltinEntered: t.stuck");
        AcceptanceBinding.Call(AcceptanceBinding.Call(eval, "Value", "error")!, "Value", "code").Should().Be(code);
        this.ProbeEntries("default", "t.stuck").Should().Be(1);

        this.WhenCaseEndRuns("case.end", "sleep");
        this.ThenTheCaseEndCaptureReports("case.end", 1, "[]");
    }

    // ---------------- helpers ----------------

    /// <summary>A doc string of Rego source, a <c>---</c> line, then the <c>customBuiltins</c> list as YAML.</summary>
    private static string BuildYaml(string moduleName, string docString)
    {
        var text = docString.Replace("\r\n", "\n", StringComparison.Ordinal);
        var parts = text.Split("\n---\n", 2);
        parts.Should().HaveCount(2, "the doc string holds the module, a --- line and the customBuiltins list");
        var builtins = string.Join("\n", parts[1].TrimEnd('\n').Split('\n').Select(line => "  " + line));
        return ModulesYaml(moduleName, parts[0].TrimEnd('\n') + "\n") + "customBuiltins:\n" + builtins + "\n";
    }

    private static string ModulesYaml(string name, string text) =>
        $"modules:\n  {AcceptanceBinding.Quote(name)}: {AcceptanceBinding.Quote(text)}\n";

    /// <summary>
    /// The YAML of the setup step of <paramref name="caseId"/> in <paramref name="suite"/> whose action is
    /// <paramref name="action"/> and whose <c>name</c> is <paramref name="engine"/>, without its <c>action</c> line and
    /// the runner keys from <c>captureAs</c> on, de-indented to a step map.
    /// </summary>
    private static string SuiteSetupStep(string suite, string caseId, string action, string engine)
    {
        var lines = File.ReadAllLines(Path.Combine(AcceptanceBinding.RepoRoot, "tests", "bdd", "suites", suite));
        var start = Array.FindIndex(lines, l => l.TrimStart().StartsWith($"tags: [{caseId},", StringComparison.Ordinal));
        start.Should().BeGreaterThanOrEqualTo(0, "{0} holds {1}", suite, caseId);
        var header = Enumerable.Range(start, lines.Length - start).FirstOrDefault(
            i => i + 1 < lines.Length && lines[i].Trim() == $"- action: {action}" && lines[i + 1].Trim() == $"name: {engine}", -1);
        header.Should().BeGreaterThan(start, "{0} has a {1} setup step named {2}", caseId, action, engine);
        var column = lines[header].IndexOf("action:", StringComparison.Ordinal);

        var body = new StringBuilder();
        for (var i = header + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            var indent = line.Length - line.TrimStart().Length;
            if (line.Trim().Length > 0 && (indent < column || (indent == column && line.TrimStart().StartsWith("captureAs:", StringComparison.Ordinal))))
            {
                break;
            }

            body.Append(line.Length >= column ? line[column..] : string.Empty).Append('\n');
        }

        return body.ToString();
    }

    private static string Unescape(string text) => text.Replace("\\n", "\n", StringComparison.Ordinal);

    private static List<object?> List(object? value) =>
        value.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().ToList();

    private static long BuiltinCalls(object eval, string builtin)
    {
        var calls = AcceptanceBinding.Call(eval, "Value", "builtinCalls");
        calls.Should().NotBeNull();
        ((IEnumerable<string>)AcceptanceBinding.Get(calls!, "Keys")!).Should().Contain(builtin, "builtinCalls lists every test builtin, 0 when not called");
        return (long)AcceptanceBinding.Call(calls!, "Value", builtin)!;
    }

    /// <summary>The capture's keys equal <c>CaptureBuilder.For(action).Keys</c>, in order, and their types match the catalog.</summary>
    private static void AssertCatalogKeys(string action, object capture)
    {
        AssertCatalogTypes(action, capture);
        var builder = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.CaptureBuilder", "For", action)!;
        var expected = ((IEnumerable<string>)AcceptanceBinding.Get(builder, "Keys")!).ToList();
        expected.Should().NotBeEmpty();
        ((IEnumerable<string>)AcceptanceBinding.Get(capture, "Keys")!).Should().Equal(expected, "{0} captures exactly the catalog keys", action);
    }

    /// <summary><c>CatalogShape.Check</c>, except that <c>engine.eval</c> writes <c>error</c> and <c>metrics</c> as null when absent.</summary>
    private static void AssertCatalogTypes(string action, object capture)
    {
        var problems = ((IEnumerable<string>)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", action, capture)!).ToList();
        var unproduced = problems.Where(problem =>
        {
            var match = UnproducedKey.Match(problem);
            return match.Success
                && NullableUnproducedKeys.Contains((action, match.Groups["key"].Value))
                && AcceptanceBinding.Call(capture, "Value", match.Groups["key"].Value) is null;
        }).ToList();
        problems.Except(unproduced).Should().BeEmpty("the capture of {0} matches actions.catalog.yaml", action);
    }

    /// <summary>
    /// Runs <paramref name="action"/> through the real handler under <see cref="StepBudget"/> and checks its capture.
    /// The handler runs on a pool thread and the wait for it is bounded here, not through the request's token, so a
    /// handler that ignores the token fails the step instead of hanging it.
    /// </summary>
    private object Step(string action, string yaml)
    {
        var budget = new CancellationTokenSource(StepBudget);
        var request = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, this.run!, this.caseName!, budget.Token)!;
        var handler = Task.Run(() => AcceptanceBinding.Handler(action, request));
        var finished = Task.WhenAny(handler, Task.Delay(StepBudget + StepGrace)).GetAwaiter().GetResult() == handler;

        // A handler that outlived the wait may still read the token, so the source is disposed only once it has returned.
        _ = handler.ContinueWith(_ => budget.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        finished.Should().BeTrue("{0} finished within the step budget of {1} plus a grace of {2}", action, StepBudget, StepGrace);
        var capture = handler.GetAwaiter().GetResult()!;
        AssertCatalogTypes(action, capture);
        return capture;
    }

    private object Case() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;

    private long ProbeEntries(string engine, string builtin)
    {
        var key = (string)AcceptanceBinding.CallStatic("OpaNet.Acceptance.Drivers.EngineEntry", "KeyOf", engine)!;
        var items = (IDictionary)AcceptanceBinding.Get(this.Case(), "Items")!;
        items.Contains(key).Should().BeTrue("engine {0} was built in this case", engine);
        var probe = AcceptanceBinding.Get(items[key]!, "Probe");
        probe.Should().NotBeNull("engine {0} has test builtins, so it has a TestBuiltinProbe", engine);
        probe!.GetType().FullName.Should().Be("OpaNet.Acceptance.Drivers.TestBuiltinProbe");
        return (long)AcceptanceBinding.Call(probe, "Entries", builtin)!;
    }

    /// <summary>Runs each [TestMethod] (and DataRow) of an MSTest class on a fresh instance, as MSTest does.</summary>
    private static List<(string Method, Exception? Error)> RunTestClass(Type type)
    {
        type.GetCustomAttribute<TestClassAttribute>().Should().NotBeNull("{0} is an MSTest class sharing this process's MSTest framework", type.Name);
        var outcomes = new List<(string, Exception?)>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<TestMethodAttribute>() is not null)
            .OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            var rows = method.GetParameters().Length == 0 ? [[]] : method.GetCustomAttributes<DataRowAttribute>().Select(r => r.Data).ToArray();
            foreach (var row in rows)
            {
                Exception? error = null;
                try
                {
                    var instance = Activator.CreateInstance(type)!;
                    type.GetProperty("TestContext", BindingFlags.Public | BindingFlags.Instance)?.SetValue(instance, new LogTestContext());
                    method.Invoke(instance, row);
                }
                catch (TargetInvocationException exception) when (exception.InnerException is not null)
                {
                    error = exception.InnerException;
                }

                outcomes.Add((method.Name, error));
            }
        }

        return outcomes;
    }

    /// <summary><c>OpaNet.Syntax.Tests</c>, loaded once per test run from its own output folder.</summary>
    private static class SyntaxTests
    {
        private static readonly Dictionary<string, Assembly> Loaded = new(StringComparer.Ordinal);

        public static Assembly Load(string project)
        {
            lock (Loaded)
            {
                if (!Loaded.TryGetValue(project, out var assembly))
                {
                    var configuration = typeof(EngineTestBuiltinsSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
                    var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
                    var path = Path.Combine(AcceptanceBinding.RepoRoot, "tests", project, "bin", configuration, targetFramework, $"{project}.dll");
                    File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference", project, configuration);
                    assembly = new SharedMsTestLoadContext(path).LoadFromAssemblyName(new AssemblyName(project));
                    Loaded[project] = assembly;
                }

                return assembly;
            }
        }
    }

    /// <summary>Resolves from the test project's deps.json, sharing only MSTest's framework so its attributes and TestContext match.</summary>
    private sealed class SharedMsTestLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Syntax.Tests.EngineTestBuiltins")
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name?.StartsWith("Microsoft.VisualStudio.TestPlatform.TestFramework", StringComparison.Ordinal) == true)
            {
                return null;
            }

            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }

    /// <summary>A <see cref="TestContext"/> that keeps the log in memory.</summary>
    private sealed class LogTestContext : TestContext
    {
        private readonly StringBuilder log = new();
        private readonly Dictionary<string, object?> properties = new(StringComparer.Ordinal);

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
