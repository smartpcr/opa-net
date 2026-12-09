// -----------------------------------------------------------------------
// <copyright file="engine-compile-and-syntax-driversSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Reqnroll;

/// <summary>
/// Step definitions for <c>engine-compile-and-syntax-drivers.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Engine and Fixture Actions H1", Stage 2.3 Engine Compile and Syntax Drivers). The built <c>OpaNet.Acceptance</c>
/// binding, its <c>Smartpcr.BddSuite</c> runtime, the <c>OpaNet.Acceptance.UnitTest</c> helpers and the product closure
/// in <c>product/</c> beside them are loaded through <see cref="AcceptanceBinding"/>, and the real <c>engine.*</c>,
/// <c>compile.check</c>, <c>syntax.format</c> and <c>case.*</c> handlers run against <c>RegoEngineBuilder</c>,
/// <c>CompilerPipeline</c> and <c>Formatter</c> in the product load context. Only BCL types cross the context boundary;
/// harness and product objects are read by reflection.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class EngineCompileAndSyntaxDriversSteps
{
    private const string FeatureTitle = "engine_and_fixture_actions_h1_engine_compile_and_syntax_drivers";

    private const string ScriptedClockType = "OpaNet.Acceptance.Support.ScriptedClock";

    private static readonly Regex UnproducedKey = new("^key '(?<key>[A-Za-z]+)' is null, not (object|array)$", RegexOptions.CultureInvariant);

    /// <summary>The only (action, key) pairs whose catalog object/array type may be <see langword="null"/> in a capture.</summary>
    private static readonly HashSet<(string Action, string Key)> NullableUnproducedKeys =
    [
        ("engine.eval", "error"),
        ("engine.eval", "metrics"),
    ];

    private readonly Dictionary<string, object> captures = new(StringComparer.Ordinal);
    private readonly List<object> evals = [];

    private object? run;
    private string? caseName;
    private object? endCapture;

    private string? moduleName;
    private string? moduleText;
    private string? buildExtra;
    private object? compileCapture;
    private Exception? compileException;
    private object? firstFormat;
    private object? secondFormat;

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
        AcceptanceBinding.Call(this.endCapture!, "Value", "leaks").Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Should().BeEmpty();
    }

    [Then("the run holds no live case")]
    public void ThenTheRunHoldsNoLiveCase() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0);

    // ---------------- engine.build / engine.eval ----------------

    [When("{string} runs with module {string} and {string}")]
    public void WhenEngineBuildRuns(string action, string name, string extra, string module)
    {
        action.Should().Be("engine.build");
        this.moduleName = name;
        this.moduleText = Source(module);
        this.buildExtra = Unescape(extra);
        this.captures[action] = this.Step(action, ModulesYaml(name, this.moduleText) + this.buildExtra);
    }

    [When("{string} runs with {string}")]
    public void WhenAnActionRunsWith(string action, string yaml)
    {
        action.Should().BeOneOf("engine.eval", "engine.dispose");
        this.captures[action] = this.Step(action, Unescape(yaml));
    }

    [When("{string} runs {int} times with {string}")]
    public void WhenEngineEvalRunsTimes(string action, int times, string yaml)
    {
        action.Should().Be("engine.eval");
        times.Should().BePositive();
        for (var i = 0; i < times; i++)
        {
            this.evals.Add(this.Step(action, Unescape(yaml)));
        }
    }

    [Then("the {string} capture has ok true, name {string}, errorCount {int} and no missing builtins")]
    public void ThenTheBuildSucceeded(string action, string name, int errorCount)
    {
        var built = this.captures[action];
        AcceptanceBinding.Call(built, "Value", "ok").Should().Be(true);
        AcceptanceBinding.Call(built, "Value", "name").Should().Be(name);
        AcceptanceBinding.Call(built, "Value", "errorCount").Should().Be((long)errorCount);
        List(AcceptanceBinding.Call(built, "Value", "errors")).Should().BeEmpty();
        List(AcceptanceBinding.Call(built, "Value", "missingBuiltins")).Should().BeEmpty();
        List(AcceptanceBinding.Call(built, "Value", "profile")).Should().Contain("count", "the profile is the product's supported builtin set");
    }

    [Then("the {string} capture has defined true, value true, resultCount {int} and a null error")]
    public void ThenTheEvalIsTrue(string action, int resultCount)
    {
        var eval = this.captures[action];
        AcceptanceBinding.Call(eval, "Value", "defined").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "value").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "resultCount").Should().Be((long)resultCount);
        AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull();
        List(AcceptanceBinding.Call(eval, "Value", "printOutput")).Should().BeEmpty();
    }

    [Then("the {string} and {string} captures have exactly the catalog keys, in catalog order")]
    public void ThenBothCapturesHaveTheCatalogKeys(string first, string second)
    {
        AssertCatalogKeys(first, this.captures[first]);
        AssertCatalogKeys(second, this.captures[second]);
    }

    [Then("{string} with {string} has defined false")]
    public void ThenTheOtherInputIsUndefined(string action, string yaml)
    {
        action.Should().Be("engine.eval");
        var eval = this.Step(action, Unescape(yaml));
        AcceptanceBinding.Call(eval, "Value", "defined").Should().Be(false, "the rule's body fails for x != 1, so the decision is undefined");
        AcceptanceBinding.Call(eval, "Value", "value").Should().BeNull();
        AcceptanceBinding.Call(eval, "Value", "resultCount").Should().Be(0L);
    }

    // ---------------- compile.check ----------------

    [When("{string} runs with module {string}")]
    public void WhenCompileCheckRuns(string action, string name, string module)
    {
        action.Should().Be("compile.check");
        this.moduleName = name;
        this.moduleText = Source(module);
        try
        {
            this.compileCapture = this.Step(action, ModulesYaml(name, this.moduleText));
        }
        catch (Exception e)
        {
            this.compileException = e;
        }
    }

    [Then("the {string} step returned a capture and threw no exception")]
    public void ThenNoException(string action)
    {
        this.compileException.Should().BeNull("{0} reports compile errors as data, never as an exception", action);
        this.compileCapture.Should().NotBeNull();
    }

    [Then("the {string} capture has ok false and errorCount {int}")]
    public void ThenTheCheckFailed(string action, int errorCount)
    {
        action.Should().Be("compile.check");
        AcceptanceBinding.Call(this.compileCapture!, "Value", "ok").Should().Be(false);
        AcceptanceBinding.Call(this.compileCapture!, "Value", "errorCount").Should().Be((long)errorCount);
        List(AcceptanceBinding.Call(this.compileCapture!, "Value", "errors")).Should().HaveCount(errorCount);
    }

    [Then("its only error has code {string}, a message naming {string} and row {int}")]
    public void ThenTheOnlyErrorIs(string code, string named, int row)
    {
        var error = List(AcceptanceBinding.Call(this.compileCapture!, "Value", "errors")).Should().ContainSingle().Which!;
        AcceptanceBinding.Call(error, "Value", "code").Should().Be(code);
        AcceptanceBinding.Call(error, "Value", "message").Should().BeOfType<string>().Which.Should().Contain(named);
        var location = AcceptanceBinding.Call(error, "Value", "location");
        location.Should().NotBeNull("a type error carries the location of the call");
        AcceptanceBinding.Call(location!, "Value", "row").Should().Be((long)row);
    }

    [Then("the {string} capture has exactly the catalog keys, in catalog order")]
    public void ThenTheCaptureHasTheCatalogKeys(string action) =>
        AssertCatalogKeys(action, action == "compile.check" ? this.compileCapture! : this.captures[action]);

    [Then("{string} of the same module with {string} added is ok with no errors")]
    public void ThenTheFixedModuleIsOk(string action, string definition)
    {
        action.Should().Be("compile.check");
        var fixedModule = this.moduleText!.TrimEnd('\n') + "\n\n" + definition + "\n";
        var capture = this.Step(action, ModulesYaml(this.moduleName!, fixedModule));
        AcceptanceBinding.Call(capture, "Value", "ok").Should().Be(true, "the only error was the undefined function");
        AcceptanceBinding.Call(capture, "Value", "errorCount").Should().Be(0L);
        List(AcceptanceBinding.Call(capture, "Value", "errors")).Should().BeEmpty();
    }

    // ---------------- seeded clock seam ----------------

    [Then("engine {string} runs on seams with seed {int}, clock {string} and a ScriptedClock read {int} times")]
    public void ThenTheEngineSeamsAre(string engine, int seed, string clock, int reads)
    {
        var seams = AcceptanceBinding.Get(this.Entry(engine), "Seams")!;
        AcceptanceBinding.Get(AcceptanceBinding.Get(seams, "Random")!, "Seed").Should().Be(seed);
        var instant = DateTimeOffset.Parse(clock, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        AcceptanceBinding.Get(AcceptanceBinding.Get(seams, "Spec")!, "Clock").Should().BeAssignableTo<IEnumerable<DateTimeOffset>>().Which.Should().Equal(instant);

        // The fake time provider starts at the first scripted instant without reading the clock.
        ((TimeProvider)AcceptanceBinding.Get(seams, "TimeProvider")!).GetUtcNow().Should().Be(instant);
        var scripted = this.ScriptedClock(engine);
        AcceptanceBinding.Get(scripted, "Reads").Should().Be(reads);
    }

    // A build with no services must still run on the harness's fixed defaults, never on BuiltinServices.Default.
    [Then("engine {string} runs on the default seams with seed {int} and a ScriptedClock fixed at ServiceSeams.DefaultInstant {string}, read {int} time(s)")]
    public void ThenTheEngineRunsOnTheDefaultSeams(string engine, int seed, string defaultInstant, int reads)
    {
        var seams = AcceptanceBinding.Get(this.Entry(engine), "Seams")!;
        var spec = AcceptanceBinding.Get(seams, "Spec")!;
        AcceptanceBinding.Get(spec, "Clock").Should().BeNull("the build gave no services");
        AcceptanceBinding.Get(spec, "Seed").Should().BeNull("the build gave no services");

        AcceptanceBinding.Constant("OpaNet.Acceptance.Support.ServiceSeams", "DefaultSeed").Should().Be(seed);
        AcceptanceBinding.Get(AcceptanceBinding.Get(seams, "Random")!, "Seed").Should().Be(seed);

        var expected = DateTimeOffset.Parse(defaultInstant, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        ((DateTimeOffset)AcceptanceBinding.Constant("OpaNet.Acceptance.Support.ServiceSeams", "DefaultInstant")!).Should().Be(expected);
        ((TimeProvider)AcceptanceBinding.Get(seams, "TimeProvider")!).GetUtcNow().Should().Be(expected);

        // Read the scripted instants without calling GetCurrentInstant, so the read count stays the product's alone.
        var scripted = this.ScriptedClock(engine);
        ((IEnumerable)Field(scripted, "instants")).Cast<object>()
            .Select(instant => (DateTimeOffset)AcceptanceBinding.Call(instant, "ToDateTimeOffset")!)
            .Should().Equal(expected);
        AcceptanceBinding.Get(scripted, "Reads").Should().Be(reads, "the product reads BuiltinServices.Clock once per evaluation");
    }

    [Then("the product RegoEngine of engine {string} holds that ScriptedClock in its BuiltinServices, not NodaTime's SystemClock")]
    public void ThenTheProductHoldsTheScriptedClock(string engine)
    {
        var scripted = this.ScriptedClock(engine);
        var bridge = AcceptanceBinding.Get(this.Entry(engine), "Engine")!;
        AcceptanceBinding.Get(bridge, "ServicesClock").Should().BeSameAs(scripted);

        // Past the bridge: the RegoEngine the product built, and the BuiltinServices RegoEngineBuilder gave it.
        var services = this.ProductServices(engine);
        services.GetType().FullName.Should().Be("OpaNet.Rego.Runtime.BuiltinServices");
        var clock = services.GetType().GetProperty("Clock")!.GetValue(services)!;
        clock.Should().BeSameAs(scripted, "SeamsAdapter hands the case's ScriptedClock to BuiltinServices one to one");
        clock.GetType().FullName.Should().Be(ScriptedClockType).And.NotBe("NodaTime.SystemClock");
        var defaults = services.GetType().GetProperty("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        services.Should().NotBeSameAs(defaults, "BuiltinServices.Default holds SystemClock.Instance");
        defaults.GetType().GetProperty("Clock")!.GetValue(defaults)!.GetType().FullName.Should().Be("NodaTime.SystemClock");
    }

    [Then("every {string} capture has value true")]
    public void ThenEveryEvalIsTrue(string action)
    {
        action.Should().Be("engine.eval");
        this.evals.Should().NotBeEmpty().And.AllSatisfy(eval =>
        {
            AcceptanceBinding.Call(eval, "Value", "value").Should().Be(true);
            AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull();
        });
    }

    [Then("the ScriptedClock of engine {string} reports exactly {int} reads")]
    public void ThenTheScriptedClockReports(string engine, int reads) =>
        AcceptanceBinding.Get(this.ScriptedClock(engine), "Reads").Should().Be(reads, "the product reads BuiltinServices.Clock once per evaluation");

    // The product reads a clock in one place per evaluation (Evaluator: EvalOptions.Now, else BuiltinServices.Clock).
    // No step set "now", the engine's BuiltinServices holds only the ScriptedClock, and the ScriptedClock was read once
    // per evaluation, so no evaluation read SystemClock.
    [Then("the real clock was read 0 times")]
    public void ThenTheRealClockWasNotRead()
    {
        this.evals.Should().NotBeEmpty();
        AcceptanceBinding.Get(this.ScriptedClock("default"), "Reads").Should().Be(this.evals.Count);
        var services = this.ProductServices("default");
        services.GetType().GetProperty("Clock")!.GetValue(services)!.GetType().FullName.Should().NotBe("NodaTime.SystemClock");
    }

    // ---------------- print ----------------

    [Then("the {string} capture has printOutput {string} and value true")]
    public void ThenPrintOutputIsEmpty(string action, string printOutput)
    {
        printOutput.Should().Be("[]");
        var eval = this.captures[action];
        AssertCatalogKeys(action, eval);
        List(AcceptanceBinding.Call(eval, "Value", "printOutput")).Should().BeEmpty();
        AcceptanceBinding.Call(eval, "Value", "value").Should().Be(true);
        AcceptanceBinding.Call(eval, "Value", "error").Should().BeNull();
    }

    [Then("the CapturingPrintSink of engine {string} received no line")]
    public void ThenThePrintSinkIsEmpty(string engine)
    {
        var sink = AcceptanceBinding.Get(AcceptanceBinding.Get(this.Entry(engine), "Seams")!, "PrintSink");
        sink.Should().NotBeNull("services.printSink: true installs a CapturingPrintSink");
        ((IEnumerable)AcceptanceBinding.Get(sink!, "Lines")!).Cast<object?>().Should().BeEmpty();
    }

    [Then("the value equals that of the same rule without the print call, built as engine {string}")]
    public void ThenTheValueIsUnchanged(string engine)
    {
        const string Print = "print(\"x\")";
        this.moduleText.Should().Contain(Print);
        var plain = this.moduleText!.Replace(Print, "true", StringComparison.Ordinal);
        var built = this.Step("engine.build", $"name: {engine}\n" + ModulesYaml(this.moduleName!, plain));
        AcceptanceBinding.Call(built, "Value", "ok").Should().Be(true);
        var eval = this.Step("engine.eval", $"engine: {engine}\nquery: data.p.allow");

        AcceptanceBinding.Call(eval, "Value", "value").Should().Be(AcceptanceBinding.Call(this.captures["engine.eval"], "Value", "value"));
        AcceptanceBinding.Call(eval, "Value", "defined").Should().Be(AcceptanceBinding.Call(this.captures["engine.eval"], "Value", "defined"));
    }

    [Then("the same {string} with {string} fails the step naming {string}")]
    public void ThenTheBuildWithTheOptionFails(string action, string option, string named)
    {
        action.Should().Be("engine.build");
        var act = () => this.Step(action, ModulesYaml(this.moduleName!, this.moduleText!) + this.buildExtra + "\n" + Unescape(option));
        var thrown = act.Should().Throw<Exception>().Which;
        AcceptanceBinding.IsActionException(thrown).Should().BeTrue("an option the facade cannot honour fails the step (F-13), got {0}", thrown.GetType().FullName);
        thrown.Message.Should().Contain(named);
    }

    // ---------------- syntax.format ----------------

    [When("{string} runs with source")]
    public void WhenSyntaxFormatRuns(string action, string source)
    {
        action.Should().Be("syntax.format");
        this.firstFormat = this.Step(action, $"source: {AcceptanceBinding.Quote(Source(source))}");
    }

    [When("{string} runs again on the first {string} output")]
    public void WhenSyntaxFormatRunsAgain(string action, string key)
    {
        action.Should().Be("syntax.format");
        var formatted = (string)AcceptanceBinding.Call(this.firstFormat!, "Value", key)!;
        this.secondFormat = this.Step(action, $"source: {AcceptanceBinding.Quote(formatted)}");
    }

    [Then("the first {string} capture is changed, idempotent, has no errors and starts with {string}")]
    public void ThenTheFirstFormatIs(string action, string prefix)
    {
        action.Should().Be("syntax.format");
        AcceptanceBinding.Call(this.firstFormat!, "Value", "changed").Should().Be(true, "the source was not formatted");
        AcceptanceBinding.Call(this.firstFormat!, "Value", "idempotent").Should().Be(true);
        List(AcceptanceBinding.Call(this.firstFormat!, "Value", "errors")).Should().BeEmpty();
        ((string)AcceptanceBinding.Call(this.firstFormat!, "Value", "formatted")!).Should().StartWith(Unescape(prefix));
    }

    [Then("the second {string} output equals the first, byte for byte, and the second capture is not changed")]
    public void ThenTheSecondFormatEqualsTheFirst(string key)
    {
        var first = (string)AcceptanceBinding.Call(this.firstFormat!, "Value", key)!;
        var second = (string)AcceptanceBinding.Call(this.secondFormat!, "Value", key)!;
        Encoding.UTF8.GetBytes(second).Should().Equal(Encoding.UTF8.GetBytes(first));
        AcceptanceBinding.Call(this.secondFormat!, "Value", "changed").Should().Be(false);
        AcceptanceBinding.Call(this.secondFormat!, "Value", "idempotent").Should().Be(true);
        List(AcceptanceBinding.Call(this.secondFormat!, "Value", "errors")).Should().BeEmpty();
    }

    [Then("both {string} captures have exactly the catalog keys, in catalog order")]
    public void ThenBothFormatCapturesHaveTheCatalogKeys(string action)
    {
        action.Should().Be("syntax.format");
        AssertCatalogKeys(action, this.firstFormat!);
        AssertCatalogKeys(action, this.secondFormat!);
    }

    // ---------------- engine.dispose ----------------

    [Given("engines {string} and {string} built through {string} with module {string}")]
    public void GivenTwoEnginesBuilt(string first, string second, string action, string name, string module)
    {
        action.Should().Be("engine.build");
        this.moduleName = name;
        this.moduleText = Source(module);
        foreach (var engine in new[] { first, second })
        {
            var built = this.Step(action, $"name: {engine}\n" + ModulesYaml(name, this.moduleText));
            AcceptanceBinding.Call(built, "Value", "ok").Should().Be(true);
            AcceptanceBinding.Call(built, "Value", "name").Should().Be(engine);
        }

        ((IEnumerable<string>)AcceptanceBinding.Get(AcceptanceBinding.Get(this.Case(), "Resources")!, "Names")!)
            .Should().BeEquivalentTo([$"engine {first}", $"engine {second}"]);
    }

    [Given("{string} on engine {string} with {string} has value true")]
    public void GivenTheEngineEvaluates(string action, string engine, string yaml)
    {
        action.Should().Be("engine.eval");
        var eval = this.Step(action, $"engine: {engine}\n" + Unescape(yaml));
        AcceptanceBinding.Call(eval, "Value", "value").Should().Be(true);
    }

    [Then("the {string} capture reports disposed true, unreachable true and liveActivities {int}")]
    public void ThenTheDisposeCaptureReports(string action, int liveActivities)
    {
        var disposed = this.captures[action];
        AcceptanceBinding.Call(disposed, "Value", "disposed").Should().Be(true);
        AcceptanceBinding.Call(disposed, "Value", "unreachable").Should().Be(true, "a full GC found the product engine unreachable");
        AcceptanceBinding.Call(disposed, "Value", "liveActivities").Should().Be((long)liveActivities);
    }

    [Then("the case's resource stack holds exactly {string}")]
    public void ThenTheResourceStackHolds(string name) =>
        ((IEnumerable<string>)AcceptanceBinding.Get(AcceptanceBinding.Get(this.Case(), "Resources")!, "Names")!).Should().Equal(name);

    [Then("{string} on engine {string} fails the step naming {string}")]
    public void ThenTheDisposedEngineIsGone(string action, string engine, string named)
    {
        action.Should().Be("engine.eval");
        var act = () => this.Step(action, $"engine: {engine}\nquery: data.p.allow");
        var thrown = act.Should().Throw<Exception>().Which;
        AcceptanceBinding.IsActionException(thrown).Should().BeTrue("got {0}", thrown.GetType().FullName);
        thrown.Message.Should().Contain(named);
    }

    // ---------------- helpers ----------------

    private static string ModulesYaml(string name, string text) =>
        $"modules:\n  {AcceptanceBinding.Quote(name)}: {AcceptanceBinding.Quote(text)}\n";

    /// <summary>A doc string as Rego source: LF line endings and one trailing newline, whatever the checkout's line endings.</summary>
    private static string Source(string docString) =>
        docString.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') + "\n";

    private static string Unescape(string text) =>
        text.Replace("\\n", "\n", StringComparison.Ordinal);

    private static List<object?> List(object? value) =>
        value.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().ToList();

    /// <summary>The capture's keys equal <c>CaptureBuilder.For(action).Keys</c>, in order, and their types match the catalog.</summary>
    private static void AssertCatalogKeys(string action, object capture)
    {
        AssertCatalogTypes(action, capture);
        var builder = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.CaptureBuilder", "For", action)!;
        var expected = ((IEnumerable<string>)AcceptanceBinding.Get(builder, "Keys")!).ToList();
        expected.Should().NotBeEmpty();
        ((IEnumerable<string>)AcceptanceBinding.Get(capture, "Keys")!).Should().Equal(expected, "{0} captures exactly the catalog keys", action);
    }

    /// <summary>Runs <paramref name="action"/> through the real handler and checks its capture against the catalog.</summary>
    private object Step(string action, string yaml)
    {
        var capture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!))!;
        AssertCatalogTypes(action, capture);
        return capture;
    }

    /// <summary>
    /// <c>CatalogShape.Check</c>, except that the keys in <see cref="NullableUnproducedKeys"/> may be
    /// <see langword="null"/>: <c>engine.eval</c> writes <c>error: null</c> and <c>metrics: null</c> when there is no error
    /// and no metrics were asked for, which the suites assert with <c>isNull: true</c> (01-rego-language.yml), while the
    /// catalog declares those keys <c>type: object</c> without <c>null</c>. Every other difference fails the step.
    /// </summary>
    private static void AssertCatalogTypes(string action, object capture)
    {
        var problems = ((IEnumerable<string>)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", action, capture)!).ToList();
        var unproduced = problems.Where(problem =>
        {
            var match = UnproducedKey.Match(problem);
            if (!match.Success)
            {
                return false;
            }

            var key = match.Groups["key"].Value;
            return NullableUnproducedKeys.Contains((action, key)) && AcceptanceBinding.Call(capture, "Value", key) is null;
        }).ToList();
        problems.Except(unproduced).Should().BeEmpty("the capture of {0} matches actions.catalog.yaml", action);
    }

    private object Case() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;

    private object Entry(string engine)
    {
        var key = (string)AcceptanceBinding.CallStatic("OpaNet.Acceptance.Drivers.EngineEntry", "KeyOf", engine)!;
        var items = (IDictionary)AcceptanceBinding.Get(this.Case(), "Items")!;
        items.Contains(key).Should().BeTrue("engine {0} was built in this case", engine);
        var entry = items[key]!;
        entry.GetType().FullName.Should().Be("OpaNet.Acceptance.Drivers.EngineEntry");
        return entry;
    }

    private object ScriptedClock(string engine)
    {
        var clock = AcceptanceBinding.Get(AcceptanceBinding.Get(this.Entry(engine), "Seams")!, "Clock")!;
        clock.GetType().FullName.Should().Be(ScriptedClockType);
        return clock;
    }

    /// <summary>The <c>BuiltinServices</c> of the product <c>RegoEngine</c> behind the bridge engine.</summary>
    private object ProductServices(string engine)
    {
        var bridge = AcceptanceBinding.Get(this.Entry(engine), "Engine")!;
        var regoEngine = Field(bridge, "engine");
        regoEngine.GetType().FullName.Should().Be("OpaNet.Rego.RegoEngine");
        return Field(regoEngine, "services");
    }

    private static object Field(object target, string name) =>
        (target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{target.GetType().FullName} has no field {name}.")).GetValue(target)
            ?? throw new InvalidOperationException($"{target.GetType().FullName}.{name} is null.");
}
