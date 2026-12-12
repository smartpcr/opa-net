// -----------------------------------------------------------------------
// <copyright file="EngineDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.Loader;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 2.3: <c>engine.build</c>, <c>engine.eval</c>, <c>engine.inspect</c> and <c>engine.dispose</c> through their
/// handlers, against <c>RegoEngineBuilder</c> in the product load context: captures, errors as data, the seeded
/// services, the options refused (F-13), rebuilds and cleanup.
/// </summary>
[TestClass]
public sealed class EngineDriverTests
{
    private const string Allow = "modules:\n  p.rego: \"package p\\nallow if input.x == 1\\n\"";

    [TestMethod]
    public void BuildAndEval_InMemoryModule_IsTrueWithExactlyTheCatalogKeys()
    {
        var (run, _) = Begin();

        var built = Step(run, "engine.build", Allow);
        var eval = Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }");

        built.Keys.Should().Equal(CaptureBuilder.For("engine.build").Keys);
        built.Value("ok").Should().Be(true);
        built.Value("name").Should().Be("default");
        built.Value("errorCount").Should().Be(0L);
        ((List<object?>)built.Value("profile")!).Should().Contain("count");
        eval.Keys.Should().Equal(CaptureBuilder.For("engine.eval").Keys);
        eval.Value("defined").Should().Be(true);
        eval.Value("value").Should().Be(true);
        eval.Value("resultCount").Should().Be(1L);
        eval.Value("error").Should().BeNull();
        eval.Value("ndCacheEntries").Should().Be(0L);
    }

    [TestMethod]
    public void Eval_WithoutInput_IsUndefined()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);

        var eval = Step(run, "engine.eval", "query: data.p.allow\nnoInput: true");

        eval.Value("defined").Should().Be(false);
        eval.Value("value").Should().BeNull();
        eval.Value("resultCount").Should().Be(0L);
    }

    // time.now_ns and rand.intn are not in the product yet (PG-08), so the clock is proven by its reads (D-16): the
    // product reads BuiltinServices.Clock once per evaluation (Evaluator.Run), that clock is the case's scripted one,
    // and SystemClock is never handed to the engine, so the real clock is read 0 times.
    [TestMethod]
    public void SeededServices_TheProductReadsTheScriptedClock_OnEveryEvaluation()
    {
        var (run, context) = Begin();
        Step(run, "engine.build", Allow + "\nservices: { seed: 7, clock: \"2024-01-01T00:00:00Z\" }");
        var entry = (EngineEntry)context.Items[EngineEntry.KeyOf("default")];
        var clock = (ScriptedClock)entry.Seams.Clock;
        clock.Reads.Should().Be(0);

        Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }").Value("value").Should().Be(true);
        Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }").Value("value").Should().Be(true);

        clock.Reads.Should().Be(2);
        entry.Engine!.ServicesClock.Should().BeSameAs(clock);
        entry.Engine.ServicesClock.Should().NotBeOfType<NodaTime.SystemClock>();
    }

    // The facade cannot enable print statements yet (printStatements, PG-17), so print() is erased at compile time:
    // printOutput is always [] and the sink receives nothing (D-16).
    [TestMethod]
    public void SeededServices_PrintErasedByTheFacade_PrintOutputIsEmpty()
    {
        const string Module = "modules:\n  p.rego: \"package p\\nallow if {\\n  print(\\\"x\\\")\\n}\\n\"\nservices: { printSink: true }";
        var (run, context) = Begin();
        Step(run, "engine.build", Module);

        var eval = Step(run, "engine.eval", "query: data.p.allow");

        eval.Value("value").Should().Be(true);
        ((List<object?>)eval.Value("printOutput")!).Should().BeEmpty();
        ((EngineEntry)context.Items[EngineEntry.KeyOf("default")]).Seams.PrintSink!.Lines.Should().BeEmpty();
        var withPrint = () => Step(run, "engine.build", Module + "\nprintStatements: true");
        withPrint.Should().Throw<ActionException>().Which.Message.Should().Contain("printStatements");
    }

    [TestMethod]
    public void Build_UndefinedFunction_IsATypeErrorCapturedAsData()
    {
        var (run, _) = Begin();

        var built = Step(run, "engine.build", "modules:\n  p.rego: \"package p\\nallow if undefined_fn(1)\\n\"");

        built.Value("ok").Should().Be(false);
        built.Value("errorCount").Should().Be(1L);
        ((OrderedMap)((List<object?>)built.Value("errors")!)[0]!).Value("code").Should().Be("rego_type_error");
        var eval = () => Step(run, "engine.eval", "query: data.p.allow");
        eval.Should().Throw<ActionException>().Which.Message.Should().Contain("did not build");
    }

    [TestMethod]
    [DataRow("regoVersion: 0", "opanet_invalid_rego_version", "")]
    [DataRow("options: { addData: [ { value: { a: { x: 1 } } }, { value: { x: 2 }, path: a } ] }", "opanet_invalid_argument", "Data conflict: data.a.x is already defined.")]
    [DataRow("data: [1]", "opanet_invalid_argument", "Data mounted at the root of data must be a JSON object.")]
    public void Build_OptionsTheProductRejects_AreErrorsCapturedAsData(string yaml, string code, string message)
    {
        var (run, _) = Begin();

        var built = Step(run, "engine.build", yaml);

        built.Value("ok").Should().Be(false);
        var error = (OrderedMap)((List<object?>)built.Value("errors")!).Single()!;
        error.Value("code").Should().Be(code);
        if (message.Length > 0)
        {
            error.Value("message").Should().Be(message);
        }
    }

    [TestMethod]
    [DataRow("printStatements: true", "engine.build.printStatements: not supported by OpaNet yet (PG-17)")]
    [DataRow("interQueryCache: { maxSizeBytes: 1 }", "engine.build.interQueryCache: not supported by OpaNet yet (PG-17)")]
    [DataRow("strict: true", "engine.build.strict: not supported by OpaNet yet (PG-18)")]
    [DataRow("unsafeBuiltins: [http.send]", "engine.build.unsafeBuiltins: not supported by OpaNet yet (PG-18)")]
    [DataRow("options: { optimize: 2 }", "engine.build.options.optimize: not supported by OpaNet yet (PG-17)")]
    [DataRow("builtinPackages: [ldap]", "unknown package 'ldap'")]
    [DataRow("builtinPackages: [crypto]", "engine.build.builtinPackages: not supported by OpaNet yet (PG-17)")]
    [DataRow("builtinPackages: []", "engine.build.builtinPackages: not supported by OpaNet yet (PG-17)")]
    [DataRow("services: { timeProvider: fake }", "engine.build.services.timeProvider: not supported by OpaNet yet (PG-17)")]
    [DataRow("services: { timeProvider: fake, autoAdvance: true }", "engine.build.services.timeProvider: not supported by OpaNet yet (PG-17)")]
    [DataRow("services: { autoAdvance: true }", "engine.build.services.autoAdvance: not supported by OpaNet yet (PG-17)")]
    [DataRow("services: { autoAdvanceMs: 100 }", "engine.build.services.autoAdvanceMs: not supported by OpaNet yet (PG-17)")]
    public void Build_OptionsTheFacadeCannotHonour_FailTheStep(string yaml, string message)
    {
        var (run, _) = Begin();

        var act = () => Step(run, "engine.build", yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    // Directory and YAML data fail the step until the switch-on stage that first reaches them adds them (D-17 (g)).
    [TestMethod]
    [DataRow("dataPaths: [data]", "'dataPaths': data is a directory or YAML file")]
    [DataRow("dataPaths: [data.yaml]", "'dataPaths': data.yaml is a directory or YAML file")]
    public void Build_FolderOrYamlPaths_FailTheStep(string yaml, string message)
    {
        using var temp = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(temp.Path, "data"));
        File.WriteAllText(Path.Combine(temp.Path, "data.yaml"), "a: 1\n");
        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });

        var act = () => Step(run, "engine.build", yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    // A folder loads every .rego file below it, named as opa names it (D-17 (g), CMP-004).
    [TestMethod]
    public void Build_FolderModulePath_LoadsEachRegoFileNamedByTheFolderPath()
    {
        using var temp = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(temp.Path, "set", "sub"));
        File.WriteAllText(Path.Combine(temp.Path, "set", "a.rego"), "package a\np if data.b.q\n");
        File.WriteAllText(Path.Combine(temp.Path, "set", "sub", "b.rego"), "package b\nq := true\n");
        File.WriteAllText(Path.Combine(temp.Path, "set", "notes.txt"), "not rego\n");
        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });

        var built = Step(run, "engine.build", "modulePaths: [set]");
        built.Value("ok").Should().Be(true);
        var evaluated = Step(run, "engine.eval", "query: data.a.p");
        evaluated.Value("defined").Should().Be(true);

        var twice = Step(run, "engine.build", "name: twice\nmodulePaths: [set]\nmodules:\n  set/sub/b.rego: \"package b\\nq := true\\n\"");
        twice.Value("ok").Should().Be(false);
        ((OrderedMap)((List<object?>)twice.Value("errors")!)[0]!).Value("message")
            .Should().Be("A module named 'set/sub/b.rego' was already added.");
    }

    // The facade always type-checks annotations; the catalog default (false) is refused only where it would differ.
    [TestMethod]
    [DataRow("", true)]
    [DataRow("\ntypeCheckAnnotations: false", true)]
    [DataRow("\ntypeCheckAnnotations: true", false)]
    public void Build_AnnotatedModule_TypeCheckAnnotationsOtherThanTrue_FailsTheStep(string option, bool fails)
    {
        const string Annotated = "modules:\n  p.rego: \"package p\\n\\n# METADATA\\n# title: allow\\nallow if input.x == 1\\n\"";
        var (run, _) = Begin();

        var act = () => Step(run, "engine.build", Annotated + option);

        if (fails)
        {
            act.Should().Throw<ActionException>().Which.Message.Should().Contain("engine.build.typeCheckAnnotations: not supported by OpaNet yet (PG-17)");
        }
        else
        {
            act().Value("ok").Should().Be(true);
        }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("\ntypeCheckAnnotations: false")]
    public void Build_UnannotatedModule_TypeCheckAnnotationsDefault_Builds(string option)
    {
        var (run, _) = Begin();

        Step(run, "engine.build", Allow + option).Value("ok").Should().Be(true);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Build_AnnotatedBundle_TypeCheckAnnotationsDefault_FailsTheStep(bool archive)
    {
        using var temp = new TempDirFixture();
        var policy = Path.Combine(temp.Path, "policy");
        Directory.CreateDirectory(policy);
        File.WriteAllText(Path.Combine(policy, "p.rego"), "package p\n\n# METADATA\n# title: allow\nallow if input.x == 1\n");
        var bundle = "policy";
        if (archive)
        {
            bundle = "policy.tar.gz";
            using var file = File.Create(Path.Combine(temp.Path, bundle));
            using var gzip = new GZipStream(file, CompressionLevel.Fastest);
            TarFile.CreateFromDirectory(policy, gzip, includeBaseDirectory: false);
        }

        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });

        var act = () => Step(run, "engine.build", $"bundles: [{bundle}]");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("engine.build.typeCheckAnnotations: not supported by OpaNet yet (PG-17)");
    }

    [TestMethod]
    public void Eval_CancelWhenBuiltinEntered_NotATestBuiltinOfTheEngine_FailsTheStep()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);

        var act = () => Step(run, "engine.eval", "query: data.p.allow\ncancelWhenBuiltinEntered: test.block");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("cancelWhenBuiltinEntered").And.Contain("'test.block' is not a test builtin of engine 'default'");
    }

    [TestMethod]
    public void Build_HonouredOptions_Build()
    {
        var (run, _) = Begin();

        var built = Step(run, "engine.build", Allow + "\ntypeCheckAnnotations: true\nbuiltinPackages: [net, crypto, jsonschema, graphql]\ncapabilities: supported");

        built.Value("ok").Should().Be(true);
        ((List<object?>)built.Value("missingBuiltins")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Build_OpaProfileTheProductDoesNotImplement_ReportsMissingBuiltins()
    {
        var (run, _) = Begin();

        var built = Step(run, "engine.build", Allow + "\ncapabilities: v1.23.0");

        built.Value("ok").Should().Be(false);
        ((OrderedMap)((List<object?>)built.Value("errors")!).Single()!).Value("code").Should().Be("opanet_missing_builtins");
        ((List<object?>)built.Value("missingBuiltins")!).Should().Contain("time.now_ns").And.NotContain("count");
    }

    [TestMethod]
    public void Eval_CancelledBeforeItStarts_IsACancelErrorCapturedAsData()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);

        var eval = Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }\ncancelAfterMs: 0");

        eval.Value("defined").Should().Be(false);
        var error = (OrderedMap)eval.Value("error")!;
        error.Value("code").Should().Be("eval_cancel_error");
        error.Value("type").Should().Be("RegoEvalException", "the cancellation reached the caller as the product's exception, not OperationCanceledException");
    }

    // The cancel error must come from the product, which records it as opanet.eval.duration{outcome=cancelled}; a
    // harness-made error would leave the histogram untouched.
    [TestMethod]
    public void Eval_CancelledBeforeItStarts_TheProductRaisesAndRecordsTheCancellation()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);
        var cancelled = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "OpaNet.Rego" && instrument.Name == "opanet.eval.duration")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == "outcome" && Equals(tag.Value, "cancelled"))
                {
                    Interlocked.Increment(ref cancelled);
                }
            }
        });
        listener.Start();

        var eval = Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }\ncancelAfterMs: 0");

        ((OrderedMap)eval.Value("error")!).Value("code").Should().Be("eval_cancel_error");
        ((OrderedMap)eval.Value("builtinCalls")!).Keys.Should().BeEmpty();
        Volatile.Read(ref cancelled).Should().Be(1);
    }

    [TestMethod]
    public void Eval_TraceMetricsAndRepeat_AreCaptured()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", "modules:\n  p.rego: \"package p\\nn := count(input.xs)\\n\"");

        var eval = Step(run, "engine.eval", "query: data.p.n\ninput: { xs: [1, 2] }\ntrace: full\nmetrics: true\nrepeat: 3");

        eval.Value("value").Should().Be(2L);
        var trace = (List<object?>)eval.Value("trace")!;
        trace.Should().NotBeEmpty();
        var first = (OrderedMap)trace[0]!;
        first.Keys.Should().Contain(["op", "message", "location"]);
        var counts = (OrderedMap)eval.Value("traceCounts")!;
        counts.Keys.Sum(op => (long)counts.Value(op)!).Should().Be(trace.Count);
        ((OrderedMap)eval.Value("metrics")!).Keys.Should().Contain("ruleEvaluations");
        ((OrderedMap)eval.Value("builtinCalls")!).Value("count").Should().Be(1L, "builtinCalls covers the last evaluation only");
        var again = Step(run, "engine.eval", "query: data.p.n\ninput: { xs: [1] }");
        ((OrderedMap)again.Value("builtinCalls")!).Value("count").Should().Be(1L, "every evaluation gets its own counters");
        CatalogShape.AssertMatches("engine.eval", eval);
    }

    // walk is a relation builtin: counting it must keep its many results (the root and data.a here).
    [TestMethod]
    public void Eval_RelationBuiltin_IsCountedAndKeepsEveryResult()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", "modules:\n  p.rego: \"package p\\n\"");

        var eval = Step(run, "engine.eval", "query: 'walk({\"a\": 1}, [p, v])'\nmetrics: true");

        eval.Value("error").Should().BeNull();
        eval.Value("resultCount").Should().Be(2L);
        ((OrderedMap)eval.Value("builtinCalls")!).Value("walk").Should().Be(1L);
    }

    [TestMethod]
    public void Eval_RuntimeError_KeepsTheBuiltinCallsMadeBeforeIt()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", "modules:\n  p.rego: \"package p\\n\"");

        var eval = Step(run, "engine.eval", "query: count(input)\ninput: 1\nstrictBuiltinErrors: true\nmetrics: true");

        ((OrderedMap)eval.Value("error")!).Value("code").Should().Be("eval_type_error");
        ((OrderedMap)eval.Value("builtinCalls")!).Value("count").Should().Be(1L);
    }

    // A partial value would otherwise be completed from the real calendar and the local offset (HC-8).
    [TestMethod]
    [DataRow("'03:04:05'")]
    [DataRow("'2024-01-02'")]
    [DataRow("'2024-01-02T03:04:05'")]
    [DataRow("'Jan 2 2024 03:04:05'")]
    [DataRow("'2024-01-02 03:04:05Z'")]
    public void Eval_NowWithoutADateATimeAndAnOffset_FailsTheStep(string now)
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);

        var act = () => Step(run, "engine.eval", $"query: 'true'\nnow: {now}");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("engine.eval.now").And.Contain("is not an ISO-8601 time");
    }

    [TestMethod]
    [DataRow("'2024-01-02T03:04:05Z'")]
    [DataRow("'2024-01-02T03:04:05.250+02:00'")]
    public void Eval_NowWithAnOffset_Evaluates(string now)
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);

        Step(run, "engine.eval", $"query: 'true'\nnow: {now}").Value("value").Should().Be(true);
    }

    [TestMethod]
    [DataRow("path: 123", "parameter 'options.addData[0].path' must be a string")]
    [DataRow("path: [a]", "parameter 'options.addData[0].path' must be a string")]
    [DataRow("pth: a", "parameter 'options.addData[0].pth' is unknown")]
    public void Build_MistypedAddDataEntry_FailsTheStep(string extra, string message)
    {
        var (run, _) = Begin();

        var act = () => Step(run, "engine.build", $"options: {{ addData: [ {{ value: {{ a: 1 }}, {extra} }} ] }}");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    [TestMethod]
    public void Build_AddDataEntryWithoutValue_FailsTheStep()
    {
        var (run, _) = Begin();

        var act = () => Step(run, "engine.build", "options: { addData: [ { path: a } ] }");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("parameter 'options.addData[0].value' is required");
    }

    [TestMethod]
    public void Inspect_ReportsTheBuildsFacts()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", "modules:\n  p.rego: \"package p\\nn := count(input.xs)\\n\"");

        var options = Step(run, "engine.inspect", "what: options");
        var required = Step(run, "engine.inspect", "what: requiredCapabilities");
        var stages = Step(run, "engine.inspect", "what: stages");
        var annotations = () => Step(run, "engine.inspect", "what: annotations");
        var ruleIndex = () => Step(run, "engine.inspect", "what: ruleIndex");

        options.Value("defaultRegoVersion").Should().Be("V2");
        options.Value("version").Should().Be(1L);
        ((OrderedMap)((List<object?>)options.Value("modules")!).Single()!).Value("text").Should().Be("package p\nn := count(input.xs)\n");
        ((List<object?>)((OrderedMap)required).Value("builtins")!).Should().Contain("count");
        ((List<object?>)stages.Value("stages")!).Should().Contain("CheckTypes");
        annotations.Should().Throw<ActionException>().Which.Message.Should().Contain("'what: annotations' is not supported by OpaNet yet");
        ruleIndex.Should().Throw<ActionException>().Which.Message.Should().Contain("'what: ruleIndex' is not supported by OpaNet yet");
    }

    [TestMethod]
    public void Rebuild_SameName_IncrementsTheVersionAndReleasesThePreviousEngine()
    {
        var (run, context) = Begin();
        Step(run, "engine.build", Allow);

        Step(run, "engine.build", "modules:\n  p.rego: \"package p\\nallow := false\\n\"");

        Step(run, "engine.inspect", "what: options").Value("version").Should().Be(2L);
        context.Resources.Names.Should().Equal("engine default");
        Step(run, "engine.eval", "query: data.p.allow").Value("value").Should().Be(false);
    }

    [TestMethod]
    public void Rebuild_SameNameThatFails_KeepsThePreviousEngine()
    {
        var (run, context) = Begin();
        Step(run, "engine.build", Allow);

        var failed = Step(run, "engine.build", "modules:\n  p.rego: \"package p\\nallow if undefined_fn(1)\\n\"");

        failed.Value("ok").Should().Be(false);
        Step(run, "engine.inspect", "what: options").Value("version").Should().Be(1L);
        context.Resources.Names.Should().Equal("engine default");
        Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }").Value("value").Should().Be(true);
    }

    [TestMethod]
    public void Eval_TraceOff_IsNullAndQueryIsThePreparedText()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);

        var eval = Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }");

        eval.Value("trace").Should().BeNull();
        ((OrderedMap)eval.Value("traceCounts")!).Keys.Should().BeEmpty();
        eval.Value("query").Should().Be("data.p.allow");
        CatalogShape.AssertMatches("engine.eval", eval);
    }

    [TestMethod]
    public void Eval_QueryThatDoesNotPrepare_IsAnErrorWithNullQueryAndTrace()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);

        var eval = Step(run, "engine.eval", "query: nope(1)\ntrace: full");

        ((OrderedMap)eval.Value("error")!).Value("code").Should().Be("rego_type_error");
        eval.Value("query").Should().BeNull("the query did not prepare");
        eval.Value("trace").Should().BeNull("nothing was evaluated");
        CatalogShape.AssertMatches("engine.eval", eval);
    }

    [TestMethod]
    public void Build_ModulePathInsideTheWorkspace_IsNamedByItsWorkspaceRelativePath()
    {
        using var temp = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        var file = Path.Combine(temp.Path, "src", "example.rego");
        File.WriteAllText(file, "package example\nallow := true\n");
        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });

        var built = Step(run, "engine.build", $"modulePaths: ['{file}']\nmodules:\n  src/example.rego: \"package example\\nallow := true\\n\"");

        built.Value("ok").Should().Be(false);
        ((OrderedMap)((List<object?>)built.Value("errors")!)[0]!).Value("message")
            .Should().Be("A module named 'src/example.rego' was already added.");
    }

    [TestMethod]
    public void Dispose_ThenCaseEnd_ReleasesTheEngineWithoutLeaks()
    {
        var (run, context) = Begin();
        Step(run, "engine.build", "name: gone\n" + Allow);
        Step(run, "engine.build", "name: kept\n" + Allow);
        Step(run, "engine.eval", "engine: gone\nquery: data.p.allow\ninput: { x: 1 }");

        var disposed = Step(run, "engine.dispose", "engine: gone");

        disposed.Keys.Should().Equal("disposed", "unreachable", "liveActivities", "threadDelta");
        disposed.Value("disposed").Should().Be(true);
        disposed.Value("unreachable").Should().Be(true);
        disposed.Value("liveActivities").Should().Be(0L);
        context.Resources.Names.Should().Equal("engine kept");
        var eval = () => Step(run, "engine.eval", "engine: gone\nquery: data.p.allow");
        eval.Should().Throw<ActionException>().Which.Message.Should().Contain("no engine named 'gone'");

        var end = Step(run, "case.end", string.Empty);

        end.Value("disposed").Should().Be(1L, "only the engine still on the case is disposed at case.end");
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Dispose_AnOpaNetRegoActivityStillRunning_IsReportedAsLive()
    {
        using var source = new ActivitySource(LeftBehindProbe.ActivitySourceName);
        LeftBehindProbe.Start();
        var (run, _) = Begin();
        using var before = source.StartActivity("rego.eval");
        Step(run, "engine.build", Allow);
        Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }");
        using var leaked = source.StartActivity("rego.eval");

        var disposed = Step(run, "engine.dispose", string.Empty);

        before.Should().NotBeNull("the probe's listener samples OpaNet.Rego");
        leaked.Should().NotBeNull();
        disposed.Value("liveActivities").Should().Be(1L, "only the activity started after engine.build counts");
        leaked!.Stop();
        Step(run, "engine.build", Allow);
        Step(run, "engine.dispose", string.Empty).Value("liveActivities").Should().Be(0L);
    }

    [TestMethod]
    public void Dispose_AnActivityThatStopsWithinTimeoutSec_IsNotLive()
    {
        using var source = new ActivitySource(LeftBehindProbe.ActivitySourceName);
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);
        var activity = source.StartActivity("rego.eval");
        using var stop = new Timer(_ => activity?.Stop(), null, TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan);

        var disposed = Step(run, "engine.dispose", "timeoutSec: 10");

        disposed.Value("liveActivities").Should().Be(0L);
    }

    [TestMethod]
    public void Dispose_ThreadsStartedAfterTheBuildStillAlive_AreInTheThreadDelta()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);
        using var release = new ManualResetEventSlim();
        var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() => release.Wait()) { IsBackground = true }).ToList();
        threads.ForEach(t => t.Start());

        try
        {
            var disposed = Step(run, "engine.dispose", string.Empty);

            ((long)disposed.Value("threadDelta")!).Should().BeGreaterThanOrEqualTo(1L);
        }
        finally
        {
            release.Set();
            threads.ForEach(t => t.Join());
        }
    }

    [TestMethod]
    public void Dispose_IdlePoolWorkersLeftByABurst_AreNotInTheThreadDelta_ButBusyOnesAre()
    {
        // CON-014: 200 blocked evaluations grow the pool, which keeps the idle workers for about 20 s.
        const int Burst = 24;
        var (run, _) = Begin();
        Step(run, "engine.build", "name: idle\n" + Allow);
        Step(run, "engine.build", "name: busy\n" + Allow);
        ThreadPool.GetMinThreads(out var minWorkers, out var minIo);
        using var release = new ManualResetEventSlim();
        using var entered = new CountdownEvent(Burst);
        ThreadPool.SetMinThreads(minWorkers + Burst, minIo).Should().BeTrue();
        List<Task> burst;
        try
        {
            burst = [.. Enumerable.Range(0, Burst).Select(_ => Task.Factory.StartNew(
                () => { entered.Signal(); release.Wait(); }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default))];
            entered.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue("the raised minimum starts every worker at once");
        }
        finally
        {
            ThreadPool.SetMinThreads(minWorkers, minIo);
        }

        try
        {
            var busy = Step(run, "engine.dispose", "engine: busy\ntimeoutSec: 1");

            ((long)busy.Value("threadDelta")!).Should().BeGreaterThanOrEqualTo(Burst, "workers running work are in use");
        }
        finally
        {
            release.Set();
            Task.WaitAll([.. burst]);
        }

        var idle = Step(run, "engine.dispose", "engine: idle\ntimeoutSec: 5");

        ((long)idle.Value("threadDelta")!).Should().BeLessThanOrEqualTo(0L, "the idle workers the burst left are the pool's cache");
    }

    [TestMethod]
    public void Dispose_EvaluationWorkersParkedAfterABurst_AreNotInTheThreadDelta()
    {
        // CON-014 run alone: the evaluator parks up to one large-stack worker per processor for reuse, so a burst
        // wider than that leaves the parked ones alive until the process ends although no evaluation runs.
        var parallelism = Environment.ProcessorCount + 4;
        var (run, _) = Begin();
        Step(run, "engine.build", "modules:\n  b.rego: \"package b\\nr if test.block()\\n\"\ncustomBuiltins:\n  - { name: test.block, decl: { args: [], result: boolean }, behavior: block }");

        Step(run, "engine.evalMany", $"query: data.b.r\nparallelism: {parallelism}\niterations: {parallelism}\ncancelRatio: 1.0");
        var disposed = Step(run, "engine.dispose", "timeoutSec: 5");

        LeftBehindProbe.ParkedEvaluationWorkers().Should().BeGreaterThan(0, "the burst's workers park in the product's evaluator");
        ((long)disposed.Value("threadDelta")!).Should().BeLessThanOrEqualTo(0L, "a parked worker runs no evaluation");
    }

    [TestMethod]
    public void ParkedWorkerCounter_ResolvesInTheProductEvaluator()
    {
        // Guards LeftBehindProbe's by-name read of a private product counter (CON-014, SDK-017, REL-024): a moved
        // assembly would read as 0 parked workers and a renamed or retyped counter would throw mid-scenario.
        var (run, _) = Begin();
        Step(run, "engine.build", Allow);
        Step(run, "engine.eval", "query: data.p.allow\ninput: { x: 1 }");

        var evaluators = AssemblyLoadContext.All.SelectMany(c => c.Assemblies)
            .Where(a => a.GetName().Name == LeftBehindProbe.EvaluatorAssemblyName && a.GetType(LeftBehindProbe.EvaluatorTypeName) is not null)
            .ToList();

        evaluators.Should().Contain(
            a => AssemblyLoadContext.GetLoadContext(a) == ProductLoadContext.Shared,
            $"the product's {LeftBehindProbe.EvaluatorTypeName} must load from {LeftBehindProbe.EvaluatorAssemblyName}; " +
            $"if it moved, update {nameof(LeftBehindProbe)}.{nameof(LeftBehindProbe.EvaluatorAssemblyName)}/{nameof(LeftBehindProbe.EvaluatorTypeName)}");
        foreach (var evaluator in evaluators)
        {
            var resolve = () => LeftBehindProbe.ParkedWorkerCounter(evaluator);
            resolve.Should().NotThrow("LeftBehindProbe reads the evaluator's parked-worker counter by name");
        }

        LeftBehindProbe.ParkedEvaluationWorkers().Should().BeGreaterThan(0, "the evaluation just run parks its worker");
    }

    private static (AcceptanceRun Run, AcceptanceCase Case) Begin()
    {
        var run = FakeActionRequest.NewRun();
        return (run, run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run))));
    }

    private static OrderedMap Step(AcceptanceRun run, string action, string yaml)
    {
        var request = FakeActionRequest.For(action, yaml, run);
        return (OrderedMap)(action switch
        {
            "engine.build" => OpaNetActions.EngineBuild(request),
            "engine.eval" => OpaNetActions.EngineEval(request),
            "engine.inspect" => OpaNetActions.EngineInspect(request),
            "engine.evalMany" => OpaNetActions.EngineEvalMany(request),
            "engine.dispose" => OpaNetActions.EngineDispose(request),
            "case.end" => OpaNetActions.CaseEnd(request),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        })!;
    }
}
