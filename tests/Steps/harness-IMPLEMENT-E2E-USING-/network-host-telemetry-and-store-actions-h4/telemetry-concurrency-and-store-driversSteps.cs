// -----------------------------------------------------------------------
// <copyright file="telemetry-concurrency-and-store-driversSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Trace;
using Reqnroll;

/// <summary>
/// Step definitions for <c>telemetry-concurrency-and-store-drivers.feature</c> (story harness:IMPLEMENT-E2E-USING-,
/// Phase "Network Host Telemetry and Store Actions H4", Stage 5.5). The real <c>case.*</c>, <c>telemetry.*</c>,
/// <c>store.*</c> and <c>engine.*</c> handlers run in-process through <see cref="AcceptanceBinding"/> (the binding loaded
/// from <c>OpaNet.Acceptance.UnitTest</c>'s output); harness objects are read by reflection. The OTLP receiver is the
/// binding's own <c>LoopbackHttpFixture</c> on <c>127.0.0.1:0</c>, fed by a real OpenTelemetry OTLP/HTTP exporter. The
/// repo-tree scenario reads git's merge of <c>origin/main</c> and HEAD; the build scenario checks the merged head out into
/// a fresh <c>--shared</c> clone, runs build.yml's restore and solution build there (never over this checkout's loaded
/// outputs), runs the test projects on the clone's HEAD-stamped outputs as child <c>dotnet test</c> processes with the TRX
/// logger, and takes the TRX evidence from HEAD's hosted <c>build-and-test</c> legs through gh when GitHub has a completed
/// run of HEAD (every leg, artifact and TRX required), else from that clean-checkout leg.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class TelemetryConcurrencyAndStoreDriversSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_telemetry_concurrency_and_store_drivers";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";

    private static readonly Regex BuildOutputLine = new(@"^\s*(?<project>[^\s>]+) -> (?<path>\S.*\.dll)\s*$", RegexOptions.Multiline);

    private static readonly Regex HostedLegName = new(@"^build-and-test \((?<os>[^,]+), (?<cfg>[^)]+)\)$");

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(15);

    private static readonly string BuildConfiguration =
        typeof(TelemetryConcurrencyAndStoreDriversSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private readonly IReqnrollOutputHelper output;
    private readonly ScenarioContext scenario;
    private readonly Dictionary<string, object> cases = new(StringComparer.Ordinal);
    private readonly List<object> captures = [];

    private object? run;
    private object? capture;
    private string? module;

    private object? otlpEntry;
    private string? endpoint;
    private TracerProvider? provider;

    private Evaluator? evaluator;
    private QueryCompileResult? query;
    private int wrong;
    private int maxInFlight;

    private string? evalManyYaml;
    private List<object> evalManyRuns = [];

    private string? headSha;
    private string? mainSha;
    private ProcessRun? mergeTree;
    private string? mergedTree;

    private TempDirFixture? scratch;
    private string? checkout;
    private string? builtCommit;
    private Dictionary<string, DateTime> outerOutputs = new(StringComparer.OrdinalIgnoreCase);
    private ProcessRun? restore;
    private ProcessRun? solutionBuild;
    private Dictionary<string, string> buildOutputs = new(StringComparer.Ordinal);
    private Dictionary<string, (ProcessRun Run, string Trx)> testRuns = new(StringComparer.Ordinal);
    private string? hostedRun;
    private string? hostedReason;
    private List<string> hostedLegs = [];
    private List<string> hostedProblems = [];

    public TelemetryConcurrencyAndStoreDriversSteps(IReqnrollOutputHelper output, ScenarioContext scenario)
    {
        this.output = output;
        this.scenario = scenario;
    }

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still ends its cases and stops their receivers.</summary>
    [AfterScenario]
    public void Cleanup()
    {
        this.provider?.Dispose();
        if (this.run is not null)
        {
            foreach (var name in this.cases.Keys.Where(this.IsLive).ToList())
            {
                AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run, name));
            }
        }

        if (this.checkout is not null && Directory.Exists(this.checkout))
        {
            // Objects git wrote in the clone (a merge commit) are read-only, which Directory.Delete refuses.
            foreach (var file in Directory.EnumerateFiles(Path.Combine(this.checkout, ".git"), "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
        }

        this.scratch?.Dispose();

        // An unbound or pending step would leave the scenario inconclusive; it must fail instead, never pass or skip.
        new[] { ScenarioExecutionStatus.UndefinedStep, ScenarioExecutionStatus.StepDefinitionPending, ScenarioExecutionStatus.BindingError, ScenarioExecutionStatus.Skipped }
            .Should().NotContain(this.scenario.ScenarioExecutionStatus, "every step of the feature is bound and runs");
    }

    // ---------------- shared: cases and case.end ----------------

    [Given("an AcceptanceRun with the cases {string} and {string} begun through {string}")]
    public void GivenTwoCases(string first, string second, string action) => this.BeginCases(action, first, second);

    [Given("an AcceptanceRun with the case {string} begun through {string}")]
    public void GivenOneCase(string name, string action) => this.BeginCases(action, name);

    [Then("{string} ends every case with no leaks")]
    public void ThenCaseEndEndsEveryCase(string action)
    {
        action.Should().Be("case.end");
        foreach (var name in this.cases.Keys)
        {
            var ended = this.Step(name, action, string.Empty);
            Strings(V(ended, "leaks")).Should().BeEmpty("nothing of case {0} is still running at case end (HC-11)", name);
        }

        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
    }

    // ---------------- Scenario: Telemetry ignores other cases' spans ----------------

    [Given("each case runs {string} and {string} over the module {string}")]
    public void GivenEachCaseListensAndBuilds(string listen, string build, string text)
    {
        listen.Should().Be("telemetry.listen");
        build.Should().Be("engine.build");
        this.module = Unescape(text);
        foreach (var name in this.cases.Keys)
        {
            this.Step(name, listen, string.Empty);
            this.Step(name, build, ModuleYaml(this.module));
        }
    }

    [When("both cases concurrently run {string} of {string} {int} times, case {string} with n {int} and case {string} with n {int}")]
    public async Task WhenBothCasesEvaluate(string action, string queryText, int repeat, string first, int firstN, string second, int secondN)
    {
        action.Should().Be("engine.eval");
        var results = await Task.WhenAll(new[] { (first, firstN), (second, secondN) }.Select(pair => Task.Run(() =>
            this.Step(pair.Item1, action, $"query: {queryText}\ninput: {{ n: {pair.Item2} }}\nrepeat: {repeat}"))));
        V(results[0], "value").Should().Be((long)firstN);
        V(results[1], "value").Should().Be((long)secondN);
    }

    [When("{string} runs in case {string}")]
    public void WhenCollectRuns(string action, string name)
    {
        action.Should().Be("telemetry.collect");
        this.capture = this.Step(name, action, string.Empty);
    }

    [Then("the capture holds at least one span, including {string}")]
    public void ThenTheCaptureHoldsSpans(string span)
    {
        var spans = Maps(V(this.capture!, "spans"));
        spans.Should().NotBeEmpty();
        spans.Select(s => (string)V(s, "name")!).Should().Contain(span);
    }

    [Then("every returned span has a TraceId started by case {string} and none started by case {string}")]
    public void ThenEverySpanIsTheCasesOwn(string owner, string other)
    {
        var own = this.TraceIds(owner);
        var others = this.TraceIds(other);
        own.Should().HaveCount(2, "engine.build and engine.eval each start one trace");
        own.Should().NotIntersectWith(others);
        Maps(V(this.capture!, "spans")).Select(s => (string)V(s, "traceId")!)
            .Should().OnlyContain(id => own.Contains(id) && !others.Contains(id));
    }

    [Then("{string} of span {string} in case {string} returns {int} spans, all in traces case {string} started")]
    public void ThenCollectOfSpanReturns(string action, string span, string name, int count, string owner)
    {
        action.Should().Be("telemetry.collect");
        var evals = this.Step(name, action, $"span: {span}");
        V(evals, "spanCount").Should().Be((long)count);
        var spans = Maps(V(evals, "spans"));
        spans.Should().HaveCount(count).And.OnlyContain(s => (string)V(s, "name")! == span);
        spans.Select(s => (string)V(s, "traceId")!).Should().OnlyContain(id => this.TraceIds(owner).Contains(id));
    }

    [Then("{string} in case {string} returns only spans of traces case {string} started")]
    public void ThenCollectInOtherCase(string action, string name, string owner)
    {
        action.Should().Be("telemetry.collect");
        var spans = Maps(V(this.Step(name, action, string.Empty), "spans"));
        spans.Should().NotBeEmpty();
        var own = this.TraceIds(owner);
        var others = this.cases.Keys.Where(k => k != owner).SelectMany(this.TraceIds).ToHashSet();
        spans.Select(s => (string)V(s, "traceId")!).Should().OnlyContain(id => own.Contains(id) && !others.Contains(id));
    }

    // ---------------- Scenario: OTLP export reaches the receiver ----------------

    [Given("{string} with otlp {string} captures a receiver endpoint on {string} with a non-zero port")]
    public void GivenAnOtlpReceiver(string action, string otlp, string prefix)
    {
        action.Should().Be("telemetry.listen");
        var name = this.SingleCase;
        this.endpoint = (string)V(this.Step(name, action, $"name: collector\notlp: {otlp}"), "endpoint")!;
        this.endpoint.Should().StartWith(prefix);
        var uri = new Uri(this.endpoint);
        uri.IsLoopback.Should().BeTrue();
        uri.IsDefaultPort.Should().BeFalse();
        uri.Port.Should().BeGreaterThan(0);
        this.otlpEntry = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Drivers.TelemetryDriver", "EntryOf", this.cases[name], "collector")!;
        AcceptanceBinding.Get(this.otlpEntry, "Otlp").Should().NotBeNull("otlp: http starts a receiver");
    }

    [Given("an engine built by {string} over the module {string}")]
    public void GivenAnEngine(string action, string text)
    {
        action.Should().Be("engine.build");
        this.module = Unescape(text);
        this.Step(this.SingleCase, action, ModuleYaml(this.module));
    }

    [Given(@"^an OpenTelemetry OTLP/HTTP exporter of the case's ""([^""]*)"" spans, configured to the receiver route ""([^""]*)""$")]
    public void GivenAnExporter(string source, string route)
    {
        route.Should().Be((string)AcceptanceBinding.Constant("OpaNet.Acceptance.Drivers.TelemetryDriver", "TracesPath")!);

        // Explicit endpoint and protocol: the gate runner's ambient OTEL_EXPORTER_OTLP_* variables must not apply.
        var options = new OtlpExporterOptions { Endpoint = new Uri(this.endpoint + route), Protocol = OtlpExportProtocol.HttpProtobuf };
        this.provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(source)
            .AddProcessor(new CaseOnly(this.cases[this.SingleCase], new SimpleActivityExportProcessor(new OtlpTraceExporter(options))))
            .Build()!;
    }

    [When("{string} of {string} with n {int} returns {int} and the exporter is flushed")]
    public void WhenEvaluatedAndFlushed(string action, string queryText, int n, int expected)
    {
        action.Should().Be("engine.eval");
        V(this.Step(this.SingleCase, action, $"query: {queryText}\ninput: {{ n: {n} }}"), "value").Should().Be((long)expected);
        var exporter = this.provider ?? throw new InvalidOperationException("No exporter was configured.");
        exporter.ForceFlush().Should().BeTrue("the exporter delivered its batch to the receiver");
        exporter.Dispose();
        this.provider = null;
    }

    [When("{string} runs on the receiver")]
    public void WhenCollectRunsOnTheReceiver(string action)
    {
        action.Should().Be("telemetry.collect");
        this.capture = this.Step(this.SingleCase, action, "name: collector");
    }

    [Then("the receiver journal holds exactly one {string} {string} with a non-empty body, matched by the route")]
    public void ThenTheJournalHoldsOnePost(string method, string path)
    {
        var journal = ((IEnumerable)AcceptanceBinding.Get(AcceptanceBinding.Get(this.otlpEntry!, "Otlp")!, "Requests")!).Cast<object>().ToList();
        journal.Should().ContainSingle();
        AcceptanceBinding.Get(journal[0], "Method").Should().Be(method);
        AcceptanceBinding.Get(journal[0], "Path").Should().Be(path);
        AcceptanceBinding.Get(journal[0], "Matched").Should().Be(true);
        ((byte[])AcceptanceBinding.Get(journal[0], "Body")!).Should().NotBeEmpty();
    }

    [Then("the capture reports {int} request and the one decoded span {string} in a trace the case started")]
    public void ThenTheCaptureReportsTheSpan(int requests, string span)
    {
        V(this.capture!, "requests").Should().Be((long)requests);
        var decoded = Maps(V(this.capture!, "spans")).Should().ContainSingle().Subject;
        V(decoded, "name").Should().Be(span);
        this.TraceIds(this.SingleCase).Should().Contain((string)V(decoded, "traceId")!);
    }

    [Then("the receiver is disposed")]
    public void ThenTheReceiverIsDisposed() =>
        AcceptanceBinding.Get(this.otlpEntry!, "IsDisposed").Should().Be(true, "case.end disposed the listener and stopped its receiver");

    // ---------------- Scenarios: store.contend and store.transact ----------------

    [Given("{string} with data {string}")]
    public void GivenAStore(string action, string json)
    {
        action.Should().Be("store.create");
        V(this.Step(this.SingleCase, action, $"data: {json}"), "ok").Should().NotBe(false);
    }

    [When("{string} runs on {string} with writers {int} and incrementsPerWriter {int}")]
    public void WhenContend(string action, string path, int writers, int increments)
    {
        action.Should().Be("store.contend");
        this.capture = this.Step(this.SingleCase, action, $"path: {path}\nwriters: {writers}\nincrementsPerWriter: {increments}");
        this.output.WriteLine(Json(this.capture));
    }

    [Then("the capture has writersCompleted {int}, maxOpenWriters {int}, exceptions {int} and final {int}")]
    public void ThenTheContendCapture(int writersCompleted, int maxOpenWriters, int exceptions, int final)
    {
        V(this.capture!, "writersCompleted").Should().Be((long)writersCompleted);
        V(this.capture!, "maxOpenWriters").Should().Be((long)maxOpenWriters, "InMemoryStore serializes writers on one lock");
        V(this.capture!, "exceptions").Should().Be((long)exceptions);
        V(this.capture!, "final").Should().Be((long)final, "no increment is lost");
    }

    [Then("the capture has exactly the catalog keys of {string}")]
    public void ThenTheCatalogKeys(string action)
    {
        var expected = ((IEnumerable)AcceptanceBinding.Get(AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.CaptureBuilder", "For", action)!, "Keys")!).Cast<string>();
        ((IEnumerable)AcceptanceBinding.Get(this.capture!, "Keys")!).Cast<string>().Should().Equal(expected);
    }

    [Then("a new read transaction sees {string} at {int}")]
    public void ThenAReadSees(string path, int value)
    {
        V(this.Step(this.SingleCase, "store.transact", "op: beginRead\ntransaction: R"), "started").Should().Be(true);
        V(this.Step(this.SingleCase, "store.transact", $"op: read\ntransaction: R\npath: {path}"), "value").Should().Be((long)value);
    }

    [Then("no capture of the case carries an invented conflict")]
    public void ThenNoInventedConflict() =>
        this.captures.Select(Json).Should().NotContain(text => text.Contains("conflict", StringComparison.OrdinalIgnoreCase), "ES-5.12 rejects a fabricated conflict");

    [Given("{string} op {string} opens the write transaction {string}")]
    public void GivenAWriteTransaction(string action, string op, string name)
    {
        action.Should().Be("store.transact");
        V(this.Step(this.SingleCase, action, $"op: {op}\ntransaction: {name}"), "started").Should().Be(true);
    }

    [When("{string} op {string} writes {int} to {string} in {string}")]
    public void WhenWrite(string action, string op, int value, string path, string name)
    {
        action.Should().Be("store.transact");
        this.capture = this.Step(this.SingleCase, action, $"op: {op}\ntransaction: {name}\npath: {path}\nvalue: {value}");
        this.output.WriteLine(Json(this.capture));
    }

    [Then("the step passes with ok false")]
    public void ThenOkFalse() => V(this.capture!, "ok").Should().Be(false, "the product's exception is data, not a step failure");

    [Then("the captured error has type {string}, code {string} and a non-empty message")]
    public void ThenTheError(string type, string code)
    {
        var error = V(this.capture!, "error")!;
        V(error, "type").Should().Be(type);
        V(error, "code").Should().Be(code);
        ((string)V(error, "message")!).Should().NotBeNullOrWhiteSpace();
    }

    // ---------------- Scenario: Concurrent evaluations each return their own result ----------------

    [Given("one Evaluator over the module {string} and the query {string}")]
    public void GivenAnEvaluator(string text, string queryText)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parser.ParseText(Unescape(text)));
        diagnostics.Should().BeEmpty();
        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).Compile(new Dictionary<string, OpaNet.Rego.Ast.Module>(StringComparer.Ordinal) { ["x.rego"] = module! });
        compiled.Errors.Should().BeEmpty();
        var (wrapper, wrapperDiagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {queryText} }}\n"));
        wrapperDiagnostics.Should().BeEmpty();
        this.query = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        this.query.Errors.Should().BeEmpty();
        var services = new BuiltinServices(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));
        this.evaluator = new Evaluator(compiled, DefaultBuiltins.Registry, new InMemoryStore(), services);
    }

    [When("{int} evaluations with distinct n run at parallelism {int}")]
    public void WhenEvaluationsRun(int count, int parallelism)
    {
        var inFlight = 0;
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = parallelism }, n =>
        {
            var now = Interlocked.Increment(ref inFlight);
            InterlockedMax(ref this.maxInFlight, now);
            try
            {
                var input = new RegoObject([new(new RegoString("n"), RegoNumber.FromInt64(n))]);
                var set = this.evaluator!.Evaluate(this.query!, input);
                if (set is null || set.IsUndefined || RegoJson.ToJsonString(set.Results.Single().Expressions.Single().Value) != n.ToString(CultureInfo.InvariantCulture))
                {
                    Interlocked.Increment(ref this.wrong);
                }
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
            }
        });
        this.output.WriteLine($"{count} evaluations, {this.wrong} wrong, at most {this.maxInFlight} in flight");
    }

    [Then("every result equals its own n")]
    public void ThenEveryResultIsItsOwn() => this.wrong.Should().Be(0, "each caller's work runs on its own pooled stack worker (D-24 (b))");

    [Then("more than one evaluation was in flight at once")]
    public void ThenConcurrent() => this.maxInFlight.Should().BeGreaterThan(1, "the evaluations really overlapped");

    // ---------------- Scenario: evalMany is deterministic under a seed ----------------

    [Given(@"^an ""([^""]*)"" step of (\d+) evaluations of ""([^""]*)"" from engine ""([^""]*)"" swapping to ""([^""]*)"" with seed (\d+) and cancelRatio ([0-9.]+)$")]
    public void GivenAnEvalManyStep(string action, int iterations, string queryText, string engine, string swapTo, int seed, string cancelRatio)
    {
        action.Should().Be("engine.evalMany");
        var ratio = double.Parse(cancelRatio, NumberStyles.Float, CultureInfo.InvariantCulture);
        this.evalManyYaml = $"engine: {engine}\nswapTo: {swapTo}\nquery: {queryText}\nparallelism: 16\niterations: {iterations}\n" +
            $"cancelRatio: {ratio.ToString(CultureInfo.InvariantCulture)}\nseed: {seed}";
    }

    [When("it runs twice, each run in a new case that builds {string} returning {string} and {string} returning {string}")]
    public void WhenEvalManyRunsTwice(string first, string firstValue, string second, string secondValue)
    {
        for (var i = 0; i < 2; i++)
        {
            this.BeginCases("case.begin", $"evalmany-{i}");
            var name = $"evalmany-{i}";
            this.Step(name, "engine.build", $"name: {first}\n" + ModuleYaml($"package p\nv := \"{firstValue}\"\n"));
            this.Step(name, "engine.build", $"name: {second}\n" + ModuleYaml($"package p\nv := \"{secondValue}\"\n"));
            var many = this.Step(name, "engine.evalMany", $"{this.evalManyYaml}\nexpect: [{firstValue}, {secondValue}]");
            this.output.WriteLine(Json(many));
            this.evalManyRuns.Add(many);
            Strings(V(this.Step(name, "case.end", string.Empty), "leaks")).Should().BeEmpty();
        }
    }

    [Then("each run reports total {int}, swapAt {int}, seed {int}, mismatches {int} and errors {int}, and saw both versions")]
    public void ThenEachRunReports(int total, int swapAt, int seed, int mismatches, int errors)
    {
        this.evalManyRuns.Should().HaveCount(2);
        foreach (var many in this.evalManyRuns)
        {
            V(many, "total").Should().Be((long)total);
            V(many, "swapAt").Should().Be((long)swapAt);
            V(many, "seed").Should().Be((long)seed);
            V(many, "mismatches").Should().Be((long)mismatches);
            V(many, "errors").Should().Be((long)errors);
            V(many, "versionsSeen").Should().Be(2L);
        }
    }

    [Then("each run's cancelPoints are non-empty, one per cancelled evaluation, and ok plus cancelled is {int}")]
    public void ThenCancelPoints(int total)
    {
        foreach (var many in this.evalManyRuns)
        {
            var cancelled = (long)V(many, "cancelled")!;
            Maps(V(many, "cancelPoints")).Should().NotBeEmpty().And.HaveCount((int)cancelled);
            ((long)V(many, "ok")! + cancelled).Should().Be(total);
        }
    }

    [Then("both runs return the same result multiset and the same cancellation points")]
    public void ThenBothRunsMatch()
    {
        Json(V(this.evalManyRuns[1], "values")).Should().Be(Json(V(this.evalManyRuns[0], "values")));
        Json(V(this.evalManyRuns[1], "cancelPoints")).Should().Be(Json(V(this.evalManyRuns[0], "cancelPoints")));
    }

    // ---------------- Scenario: the head merges into main ----------------

    [Given("the checked-out HEAD and {string} resolved by git")]
    public async Task GivenHeadAndMain(string main)
    {
        var head = await Git("rev-parse", "--verify", "HEAD^{commit}");
        head.ExitCode.Should().Be(0, head.Stderr);
        this.headSha = head.Stdout.Trim();
        var resolved = await Git("rev-parse", "--verify", $"{main}^{{commit}}");
        resolved.ExitCode.Should().Be(0, "{0} must be fetched (CI checks out with fetch-depth 0): {1}", main, resolved.Stderr);
        this.mainSha = resolved.Stdout.Trim();
        this.output.WriteLine($"HEAD {this.headSha}, {main} {this.mainSha}");
    }

    [When("{string} runs and the merged files are read from its tree")]
    public async Task WhenMergeTreeRuns(string command) => await this.RunMergeTree(command);

    [Given("{string} reports no conflicted file")]
    public async Task GivenMergeTreeReportsNoConflict(string command)
    {
        await this.RunMergeTree(command);
        this.ThenMergeTreeExits(0);
    }

    [Then("the merge-tree exits {int} and reports no conflicted file")]
    public void ThenMergeTreeExits(int exitCode)
    {
        this.mergeTree!.ExitCode.Should().Be(exitCode, "git merge-tree reports conflicts with exit 1: {0}", this.mergeTree.Stdout);
        this.mergeTree.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().ContainSingle("a clean merge prints only the tree id");
        this.mergedTree.Should().MatchRegex("^[0-9a-f]{40,64}$");
    }

    [Then("no merged file has a {string} or {string} line")]
    public async Task ThenNoConflictMarkers(string open, string close)
    {
        var grep = await Git("grep", "-n", "-E", $"^({Regex.Escape(open)}|{Regex.Escape(close)})( |$)", this.mergedTree!);
        grep.ExitCode.Should().Be(1, "git grep exits 1 when no line matches: {0}", grep.Stdout);
    }

    [Then("the merged {string} has the block openings {string} exactly once each, in that order, before the paragraph starting {string}")]
    public async Task ThenTheReadmeBlocks(string path, string names, string paragraph)
    {
        var lines = (await this.MergedFile(path)).Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var paragraphLine = lines.FindIndex(l => l.StartsWith(paragraph, StringComparison.Ordinal));
        paragraphLine.Should().BeGreaterThan(-1, "the README keeps the request.Ref paragraph");
        var previous = -1;
        foreach (var name in SplitList(names))
        {
            var openings = lines.Select((l, i) => (l, i)).Where(p => p.l.StartsWith($"`{name}` (", StringComparison.Ordinal)).Select(p => p.i).ToList();
            openings.Should().ContainSingle("the {0} block opens exactly once", name);
            openings[0].Should().BeGreaterThan(previous, "{0} follows the block before it", name).And.BeLessThan(paragraphLine);
            previous = openings[0];
        }
    }

    [Then("the merged {string} declares {string}")]
    public async Task ThenTheInterfaceDeclares(string type, string members)
    {
        type.Should().Be("IProductHost");
        var text = await this.MergedFile($"{BindingsDirectory}/OpaNet.Acceptance/Product/ProductContracts.cs");
        var body = Regex.Match(text, @"public interface IProductHost\s*\{(?<body>.*?)\n\}", RegexOptions.Singleline);
        body.Success.Should().BeTrue();
        foreach (var member in SplitList(members))
        {
            body.Groups["body"].Value.Should().MatchRegex($@"\b{member}\(", "IProductHost declares {0}", member);
        }
    }

    [Then(@"^the merged ""OpaNetActions\.Implemented"" contains every entry of origin/main's set plus ""([^""]*)""$")]
    public async Task ThenTheMergedImplementedSet(string added)
    {
        const string Source = $"{BindingsDirectory}/OpaNet.Acceptance/OpaNetActions.cs";
        var merged = ImplementedOf(await this.MergedFile(Source));
        var main = await Git("show", $"origin/main:{Source}");
        main.ExitCode.Should().Be(0, main.Stderr);
        merged.Should().Contain(ImplementedOf(main.Stdout)).And.Contain(SplitList(added));
    }

    [Then("the built binding's {string} contains those six Stage 5.5 actions")]
    public void ThenTheBuiltBindingImplements(string property)
    {
        property.Should().Be("OpaNetActions.Implemented");
        var implemented = (IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!;
        implemented.Should().Contain(["telemetry.listen", "telemetry.collect", "engine.evalMany", "store.create", "store.transact", "store.contend"]);
    }

    // ---------------- Scenario: the merged head builds and its tests pass ----------------

    [When("this host's leg of {string} checks the merged head out into a fresh clone and runs {string} and then {string} there in its configuration")]
    public async Task WhenTheSolutionBuilds(string job, string restoreCommand, string buildCommand)
    {
        // build.yml's "Restore dependencies" and "Build" steps, verbatim, in this test assembly's configuration, run on a
        // fresh checkout as actions/checkout gives the job: a --shared clone (git's objects through alternates, so nothing
        // is copied and Nerdbank.GitVersioning still reads the history) of the merged head. The clone's outputs are its own,
        // so the build never writes over an assembly this run, or any other process of this checkout, has loaded.
        job.Should().Be("build-and-test");
        restoreCommand.Should().Be("dotnet restore OpaNet.sln");
        buildCommand.Should().Be("dotnet build OpaNet.sln --no-restore");
        this.scratch ??= new TempDirFixture();
        this.checkout = this.scratch.Combine("checkout");
        this.outerOutputs = await OuterOutputs();
        var clone = await Git("clone", "--shared", "--no-checkout", "--quiet", AcceptanceBinding.RepoRoot, this.checkout);
        clone.ExitCode.Should().Be(0, clone.Stderr);
        var detach = await GitIn(this.checkout, "checkout", "--detach", "--quiet", this.headSha!);
        detach.ExitCode.Should().Be(0, detach.Stderr);
        if ((await Git("merge-base", "--is-ancestor", this.mainSha!, this.headSha!)).ExitCode != 0)
        {
            // The pull_request checkout is HEAD merged with main; build that merge, not the bare head.
            var merge = await GitIn(this.checkout, "-c", "user.name=forge-e2e", "-c", "user.email=forge-e2e@invalid", "merge", "--no-ff", "--no-edit", this.mainSha!);
            merge.ExitCode.Should().Be(0, merge.Stdout + merge.Stderr);
        }

        this.builtCommit = (await GitIn(this.checkout, "rev-parse", "HEAD")).Stdout.Trim();
        this.restore = await RunDotnet(["restore", "OpaNet.sln", "-nodeReuse:false"], null, this.checkout);
        this.output.WriteLine($"[{this.checkout} @ {this.builtCommit}] {this.restore.Command} -> exit {this.restore.ExitCode}");
        this.restore.ExitCode.Should().Be(0, "the solution restores: {0}", Tail(this.restore.Stdout + this.restore.Stderr));
        this.solutionBuild = await RunDotnet(["build", "OpaNet.sln", "--configuration", BuildConfiguration, "--no-restore", "-nodeReuse:false"], null, this.checkout);
        this.output.WriteLine($"[{this.checkout}] {this.solutionBuild.Command} -> exit {this.solutionBuild.ExitCode}");
        this.buildOutputs = BuildOutputLine.Matches(this.solutionBuild.Stdout)
            .GroupBy(m => m.Groups["project"].Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Path.GetFullPath(g.Last().Groups["path"].Value.Trim()), StringComparer.Ordinal);
    }

    [Then("the solution build exits {int} and its summary reports {int} errors")]
    public void ThenTheSolutionBuildSucceeds(int exitCode, int errors)
    {
        this.solutionBuild!.ExitCode.Should().Be(exitCode, "OpaNet.sln builds: {0}", Tail(this.solutionBuild.Stdout));
        this.solutionBuild.Stdout.Should().MatchRegex($@"(?m)^\s*{errors} Error\(s\)\s*$", "the solution build's summary reports its error count");
        this.solutionBuild.Stdout.Should().NotMatchRegex(@"(?m): error [A-Z]+\d+:", "no project of the solution logs an error");
    }

    [Then("the clone's commit has the merge-tree's tree, every output is inside the clone and no output of this checkout changed")]
    public async Task ThenTheBuildIsIsolated()
    {
        var tree = await GitIn(this.checkout!, "rev-parse", "HEAD^{tree}");
        tree.Stdout.Trim().Should().Be(this.mergedTree, "the clone built exactly the tree git merge-tree wrote for origin/main and HEAD");
        var root = Path.GetFullPath(this.checkout!) + Path.DirectorySeparatorChar;
        this.buildOutputs.Should().NotBeEmpty().And.OnlyContain(p => p.Value.StartsWith(root, StringComparison.OrdinalIgnoreCase), "the build wrote only inside the clone");
        this.outerOutputs.Should().NotBeEmpty("this run's own binding is built in this checkout");
        (await OuterOutputs()).Should().Equal(this.outerOutputs, "no output of this checkout was rewritten while the clone built");
        this.output.WriteLine($"Built {this.builtCommit} (tree {this.mergedTree}) in {this.checkout}; {this.outerOutputs.Count} outputs of this checkout untouched");
    }

    [Then("the build wrote an output for every project {string} names, each stamped with the clone's commit")]
    public async Task ThenEveryProjectIsBuiltFromHead(string listCommand)
    {
        listCommand.Should().Be("dotnet sln OpaNet.sln list");
        var list = await RunDotnet(["sln", "OpaNet.sln", "list"], null, this.checkout);
        list.ExitCode.Should().Be(0, list.Stderr);
        var projects = list.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(l => Path.GetFileNameWithoutExtension(l.Replace('\\', '/').Split('/')[^1]))
            .ToList();
        projects.Should().Contain(["OpaNet.Acceptance", "OpaNet.Acceptance.ProductBridge", "OpaNet.Acceptance.UnitTest", "OpaNet.Acceptance.MsTest", "OpaNet.Runtime.Tests"]);
        this.buildOutputs.Keys.Should().BeEquivalentTo(projects, "the solution build compiled every project of OpaNet.sln and nothing else");
        foreach (var (project, path) in this.buildOutputs)
        {
            File.Exists(path).Should().BeTrue("{0} wrote {1}", project, path);
            // Packable projects carry Nerdbank.GitVersioning's abbreviated commit, the others the SDK's full SourceRevisionId.
            var stamp = Regex.Match(FileVersionInfo.GetVersionInfo(path).ProductVersion ?? string.Empty, @"\+(?<commit>[0-9a-f]{7,40})$");
            stamp.Success.Should().BeTrue("{0}'s informational version ends with +<commit>", project);
            this.builtCommit.Should().StartWith(stamp.Groups["commit"].Value, "{0} was built from the clone's commit", project);
        }

        this.output.WriteLine($"OpaNet.sln: {projects.Count} projects built, each stamped with a prefix of {this.builtCommit}");
    }

    [Then("{string}, {string} and {string}, loaded from the clone's outputs, each implement every IProductHost member, including {string}")]
    public void ThenTheImplementersImplementEveryMember(string bridge, string throwing, string recording, string members)
    {
        // Loaded from byte copies into collectible contexts split as ProductLoadContext splits them, so no clone file stays
        // locked and the types are the ones this build compiled, not those this run's AcceptanceBinding loaded.
        var unitTest = this.buildOutputs["OpaNet.Acceptance.UnitTest"];
        var harness = new CopyLoadContext(unitTest, null, null);
        CopyLoadContext? product = null;
        try
        {
            var host = harness.LoadCopy(unitTest);
            var acceptance = harness.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance"));
            var loader = acceptance.GetType("OpaNet.Acceptance.Product.ProductLoadContext", throwOnError: true)!;
            string Constant(string name) => (string)loader.GetField(name)!.GetValue(null)!;
            var bridgePath = Path.Combine(Path.GetDirectoryName(unitTest)!, Constant("FolderName"), Constant("BridgeAssemblyName") + ".dll");
            File.ReadAllBytes(bridgePath).Should().Equal(File.ReadAllBytes(this.buildOutputs["OpaNet.Acceptance.ProductBridge"]), "the harness's product folder holds the bridge this build compiled");
            var isShared = loader.GetMethod("IsShared")!;
            product = new CopyLoadContext(bridgePath, harness, name => (bool)isShared.Invoke(null, [name])!);
            var bridgeType = product.LoadCopy(bridgePath).GetType(Constant("BridgeTypeName"), throwOnError: true)!;

            var contract = acceptance.GetType("OpaNet.Acceptance.Product.IProductHost", throwOnError: true)!;
            var methods = contract.GetMethods();
            methods.Select(m => m.Name).Should().Contain(SplitList(members));
            var implementers = new[] { bridgeType }.Concat(host.GetTypes().Where(t => t.Name == throwing || t.Name == recording)).ToList();
            implementers.Select(t => t.Name).Should().BeEquivalentTo([bridge, throwing, recording]);
            foreach (var type in implementers)
            {
                type.IsAbstract.Should().BeFalse();
                contract.IsAssignableFrom(type).Should().BeTrue("{0} implements the clone's IProductHost", type.Name);
                var map = type.GetInterfaceMap(contract);
                map.TargetMethods.Should().HaveCount(methods.Length).And.OnlyContain(m => m != null && !m.IsAbstract, "{0} implements every member", type.Name);
            }
        }
        finally
        {
            product?.Unload();
            harness.Unload();
        }
    }

    [When("the gate's dotnet test runs {string} on the clone's outputs with the TRX logger into a fresh results directory")]
    public async Task WhenTheGateTests(string projects)
    {
        var results = this.scratch!.Combine("TestResults");
        Directory.CreateDirectory(results);
        foreach (var project in SplitList(projects))
        {
            // --no-build, as build.yml's "Test" step: the solution build above wrote these outputs; the nested journal
            // replaces an outer gate's, so the child run never writes into it.
            var test = await RunDotnet(
                ["test", ProjectPath(this.checkout!, project), "--configuration", BuildConfiguration, "--no-build", "--logger", $"trx;LogFileName={project}.trx",
                    "--results-directory", results, "-nodeReuse:false"],
                new Dictionary<string, string> { ["OPANET_ACCEPTANCE_JOURNAL"] = Path.Combine(results, $"{project}-executed.jsonl") },
                this.checkout);
            this.output.WriteLine($"[{this.checkout}] {test.Command} -> exit {test.ExitCode}");
            this.testRuns[project] = (test, Path.Combine(results, $"{project}.trx"));
        }
    }

    [Then("every run exits {int} and its TRX reports {int} failed out of at least {int} executed")]
    public void ThenEveryTestRunPasses(int exitCode, int failed, int executed)
    {
        this.testRuns.Should().NotBeEmpty();
        foreach (var (project, (test, trx)) in this.testRuns)
        {
            test.ExitCode.Should().Be(exitCode, "{0} passes: {1}", project, Tail(test.Stdout));
            File.Exists(trx).Should().BeTrue("the TRX logger wrote {0}", trx);
            var (ran, failures) = Counters(XDocument.Load(trx));
            failures.Should().Be(failed, project);
            ran.Should().BeGreaterThanOrEqualTo(executed, project);
            this.output.WriteLine($"{project}: executed {ran}, failed {failures}");
        }
    }

    [Then("every TRX tested the solution build's own output of its project")]
    public void ThenEveryTrxTestedTheSolutionBuild()
    {
        foreach (var (project, (_, trx)) in this.testRuns)
        {
            var storages = XDocument.Load(trx).Descendants(XName.Get("UnitTest", TrxNamespace))
                .Select(u => Path.GetFullPath(u.Attribute("storage")!.Value)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            storages.Should().ContainSingle("{0}'s TRX tested one assembly", project)
                .Which.Should().BeEquivalentTo(this.buildOutputs[project], "{0} ran the clone's output the solution build wrote", project);
        }
    }

    [Then("the TRX of {string} reports {string} Passed")]
    public void ThenTheTrxReportsPassed(string project, string tests)
    {
        var results = XDocument.Load(this.testRuns[project].Trx).Descendants(XName.Get("UnitTestResult", TrxNamespace))
            .Select(r => (Name: r.Attribute("testName")!.Value, Outcome: r.Attribute("outcome")!.Value)).ToList();
        foreach (var test in SplitList(tests))
        {
            results.Where(r => r.Name == test || r.Name.EndsWith("." + test, StringComparison.Ordinal))
                .Select(r => r.Outcome).Should().NotBeEmpty("{0} ran in {1}", test, project).And.OnlyContain(o => o == "Passed", "{0} passed", test);
        }
    }

    [When("the hosted evidence of HEAD is read with gh: the {string} legs of the latest completed pull_request run of {string} and their test-results artifacts")]
    public async Task WhenTheHostedEvidenceIsRead(string job, string workflow)
    {
        job.Should().Be("build-and-test");
        workflow.Should().Be("build.yml");
        await this.GatherHostedAsync(this.testRuns.Keys);
    }

    [Then("the TRX evidence of HEAD's build-and-test reports {int} failed in every tested project: from every leg of that run when GitHub has one, with no leg, artifact or TRX missing, else from this host's clean-checkout leg")]
    public void ThenTheTrxEvidenceIsComplete(int failed)
    {
        if (this.hostedRun is not null)
        {
            // A completed run of HEAD is the evidence, all of it: a missing leg, artifact or TRX fails as a red one does.
            this.output.WriteLine($"EVIDENCE: hosted run {this.hostedRun}");
            this.hostedLegs.ForEach(this.output.WriteLine);
            this.hostedProblems.Should().BeEmpty("every build-and-test leg of HEAD's hosted run uploads one TRX of each tested project reporting {0} failed", failed);
            this.hostedLegs.Should().HaveCount(4, "build.yml runs build-and-test on two OSes in Debug and Release");
            return;
        }

        Environment.GetEnvironmentVariable("OPANET_E2E_REQUIRE_HOSTED_EVIDENCE").Should().NotBe(
            "1", "OPANET_E2E_REQUIRE_HOSTED_EVIDENCE=1 requires the hosted build-and-test legs of HEAD: {0}", this.hostedReason);

        // No completed hosted run of HEAD exists (a commit's own CI finishes only after it is pushed), so the evidence is
        // this host's leg: the fresh checkout of the merged head built and tested above, re-read here, never assumed.
        this.hostedReason.Should().NotBeNullOrWhiteSpace();
        this.output.WriteLine($"EVIDENCE: this host's clean-checkout leg of {this.builtCommit} ({BuildConfiguration}); no hosted run: {this.hostedReason}");
        this.testRuns.Keys.Should().BeEquivalentTo(["OpaNet.Acceptance.UnitTest", "OpaNet.Runtime.Tests", "OpaNet.Acceptance.MsTest"]);
        var root = Path.GetFullPath(this.checkout!) + Path.DirectorySeparatorChar;
        foreach (var (project, (test, trx)) in this.testRuns)
        {
            var document = XDocument.Load(trx);
            var (ran, failures) = Counters(document);
            this.output.WriteLine($"  {project}: exit {test.ExitCode}, executed {ran}, failed {failures}");
            test.ExitCode.Should().Be(0, project);
            failures.Should().Be(failed, project);
            ran.Should().BePositive(project);
            document.Descendants(XName.Get("UnitTest", TrxNamespace)).Select(u => Path.GetFullPath(u.Attribute("storage")!.Value))
                .Should().NotBeEmpty().And.OnlyContain(s => s.StartsWith(root, StringComparison.OrdinalIgnoreCase), "{0} tested the clean checkout's build", project);
        }
    }

    // ---------------- helpers ----------------

    private string SingleCase => this.cases.Keys.Single();

    private static object? V(object map, string key) => AcceptanceBinding.Call(map, "Value", key);

    private static List<object> Maps(object? list) => ((IEnumerable)list!).Cast<object>().ToList();

    private static List<string?> Strings(object? list) => list is null ? [] : ((IEnumerable)list).Cast<object?>().Select(o => o?.ToString()).ToList();

    private static string Json(object? value) => (string)AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.JsonText", "Write", value, "capture")!;

    private static string Unescape(string text) => text.Replace("\\n", "\n", StringComparison.Ordinal);

    private static string ModuleYaml(string module) => $"modules:\n  p.rego: {AcceptanceBinding.Quote(module)}";

    private static string[] SplitList(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];

    private static void InterlockedMax(ref int target, int value)
    {
        for (var current = Volatile.Read(ref target); value > current; current = Volatile.Read(ref target))
        {
            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                return;
            }
        }
    }

    private static HashSet<string> ImplementedOf(string source)
    {
        var body = Regex.Match(source, @"Implemented\s*\{\s*get;\s*\}\s*=\s*new\[\]\s*\{(?<body>.*?)\}", RegexOptions.Singleline);
        body.Success.Should().BeTrue("OpaNetActions declares its Implemented set");
        return Regex.Matches(body.Groups["body"].Value, "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static string ProjectPath(string root, string project) =>
        project.StartsWith("OpaNet.Acceptance", StringComparison.Ordinal)
            ? Path.Combine(root, "tests", "bdd", "bindings", "dotnet", project, project + ".csproj")
            : Path.Combine(root, "tests", project, project + ".csproj");

    private static (int Executed, int Failed) Counters(XDocument trx)
    {
        var counters = trx.Descendants(XName.Get("Counters", TrxNamespace)).Single();
        return (int.Parse(counters.Attribute("executed")!.Value, CultureInfo.InvariantCulture), int.Parse(counters.Attribute("failed")!.Value, CultureInfo.InvariantCulture));
    }

    // The last-write times of this checkout's own outputs (bin/<configuration>/<tfm>/<project>.dll of every project git
    // tracks), which the isolated build must leave as they were.
    private static async Task<Dictionary<string, DateTime>> OuterOutputs()
    {
        var files = await Git("ls-files", "*.csproj");
        files.ExitCode.Should().Be(0, files.Stderr);
        var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
        return files.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => Path.Combine(AcceptanceBinding.RepoRoot, Path.GetDirectoryName(p)!, "bin", BuildConfiguration, targetFramework, Path.GetFileNameWithoutExtension(p) + ".dll"))
            .Where(File.Exists)
            .ToDictionary(p => p, File.GetLastWriteTimeUtc, StringComparer.OrdinalIgnoreCase);
    }

    private static Task<ProcessRun> Git(params string[] args) => GitIn(AcceptanceBinding.RepoRoot, args);

    private static Task<ProcessRun> GitIn(string workingDirectory, params string[] args)
    {
        var info = NewStartInfo("git");
        info.WorkingDirectory = workingDirectory;
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return RunAsync(info);
    }

    private static Task<ProcessRun> RunDotnet(IEnumerable<string> args, Dictionary<string, string>? environment, string? workingDirectory)
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        var info = NewStartInfo(!string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet");
        info.WorkingDirectory = workingDirectory ?? AcceptanceBinding.RepoRoot;
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var name in info.Environment.Keys.Where(k =>
                     k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || k.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     k.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";

        // No MSBuild node, MSBuild server or compiler server may outlive a nested run and hold its output pipes.
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        foreach (var (key, value) in environment ?? [])
        {
            info.Environment[key] = value;
        }

        return RunAsync(info);
    }

    private static ProcessStartInfo NewStartInfo(string fileName)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = AcceptanceBinding.RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };

        // A hook's or worktree's own git environment must not redirect the repository git reads.
        foreach (var name in info.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        return info;
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}".TrimEnd();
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
            using var timeout = new CancellationTokenSource(ProcessTimeout);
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

                throw new TimeoutException($"{command} did not finish within {ProcessTimeout}.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    private void BeginCases(string action, params string[] names)
    {
        action.Should().Be("case.begin");
        this.run ??= AcceptanceBinding.StartRun(_ => null);
        foreach (var name in names)
        {
            var begun = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run, name))!;
            V(begun, "case").Should().Be($"fake/{name}");
            this.cases[name] = AcceptanceBinding.Call(this.run, "For", AcceptanceBinding.FakeRequest(action, string.Empty, this.run, name))!;
        }
    }

    private bool IsLive(string name) =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Any(c => ReferenceEquals(c, this.cases[name]));

    private object Step(string caseName, string action, string yaml)
    {
        var result = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run, caseName))!;
        lock (this.captures)
        {
            this.captures.Add(result);
        }

        return result;
    }

    private HashSet<string> TraceIds(string name) =>
        ((IEnumerable)AcceptanceBinding.Get(this.cases[name], "TraceIds")!).Cast<ActivityTraceId>().Select(t => t.ToHexString()).ToHashSet(StringComparer.Ordinal);

    private async Task RunMergeTree(string command)
    {
        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        args[0].Should().Be("git");
        this.mergeTree = await Git(args[1..]);
        this.output.WriteLine($"{this.mergeTree.Command} -> exit {this.mergeTree.ExitCode}: {this.mergeTree.Stdout.Trim()}");
        this.mergedTree = this.mergeTree.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
    }

    private async Task<string> MergedFile(string path)
    {
        this.mergeTree!.ExitCode.Should().Be(0, "the merged files are read from a clean merge's tree");
        var shown = await Git("show", $"{this.mergedTree}:{path}");
        shown.ExitCode.Should().Be(0, shown.Stderr);
        return shown.Stdout;
    }

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr);

    private static string FirstLine(string text) => text.Trim().Split('\n')[0].Trim();

    private static Task<ProcessRun> Gh(params string[] args)
    {
        var info = NewStartInfo("gh");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["GH_PROMPT_DISABLED"] = "1";
        info.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        return RunAsync(info);
    }

    // The build-and-test legs of the latest completed pull_request run of build.yml on HEAD, each read from its
    // test-results-<os>-<cfg> artifact (build.yml's "Upload test results"): the TRX of every tested project, found the way
    // build.yml's "Check the acceptance TRX files" finds it. Once such a run exists it is the evidence: a leg with no
    // artifact, a project with no single TRX, or a failed count above 0 is a problem that fails the scenario. Only when gh
    // cannot run or GitHub has no completed run of HEAD is hostedRun null, with the reason.
    private async Task GatherHostedAsync(IReadOnlyCollection<string> projects)
    {
        var repo = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") is { Length: > 0 } r ? r : "smartpcr/opa-net";
        ProcessRun list;
        try
        {
            list = await Gh("run", "list", "--repo", repo, "--workflow", "build.yml", "--event", "pull_request", "--commit", this.headSha!, "--status", "completed",
                "--limit", "50", "--json", "databaseId,headSha,url");
        }
        catch (InvalidOperationException exception)
        {
            this.hostedReason = exception.Message;
            return;
        }

        if (list.ExitCode != 0)
        {
            this.hostedReason = $"'{list.Command}' exited {list.ExitCode}: {FirstLine(list.Stderr)}";
            return;
        }

        var run = JsonNode.Parse(list.Stdout)!.AsArray().Where(n => (string?)n!["headSha"] == this.headSha).MaxBy(n => (long)n!["databaseId"]!);
        if (run is null)
        {
            this.hostedReason = $"GitHub has no completed pull_request run of build.yml on {this.headSha}";
            return;
        }

        this.hostedRun = (string?)run["url"];
        var id = run["databaseId"]!.ToJsonString();
        var view = await Gh("run", "view", id, "--repo", repo, "--json", "jobs");
        if (view.ExitCode != 0)
        {
            this.hostedProblems.Add($"'{view.Command}' exited {view.ExitCode}: {FirstLine(view.Stderr)}");
            return;
        }

        foreach (var job in JsonNode.Parse(view.Stdout)!["jobs"]!.AsArray())
        {
            var name = (string?)job!["name"] ?? string.Empty;
            var parts = HostedLegName.Match(name);
            if (!parts.Success)
            {
                continue;
            }

            this.hostedLegs.Add($"{name} {(string?)job["conclusion"]} {(string?)job["url"]}");
            var directory = this.scratch!.Combine($"hosted-{id}-{parts.Groups["os"].Value}-{parts.Groups["cfg"].Value}");
            var download = await Gh("run", "download", id, "--repo", repo, "--name", $"test-results-{parts.Groups["os"].Value}-{parts.Groups["cfg"].Value}", "--dir", directory);
            if (download.ExitCode != 0)
            {
                this.hostedProblems.Add($"'{name}' ({(string?)job["conclusion"]}) has no test-results artifact: {FirstLine(download.Stderr)}");
                continue;
            }

            var trxs = Directory.GetFiles(directory, "*.trx", SearchOption.AllDirectories).Select(XDocument.Load).ToList();
            foreach (var project in projects)
            {
                var mine = trxs.Where(d => d.Descendants(XName.Get("UnitTest", TrxNamespace)).Select(u => (string?)u.Attribute("storage") ?? string.Empty)
                        .Concat(d.Descendants(XName.Get("Text", TrxNamespace)).Select(t => t.Value))
                        .Any(s => s.Contains(project + ".dll", StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                if (mine.Count != 1)
                {
                    this.hostedProblems.Add($"'{name}' has {mine.Count} TRX of {project}");
                    continue;
                }

                var (ran, failures) = Counters(mine[0]);
                this.hostedLegs.Add($"  {project}: executed {ran}, failed {failures}");
                if (failures != 0 || ran == 0)
                {
                    this.hostedProblems.Add($"'{name}': {project} executed {ran}, failed {failures}");
                }
            }
        }
    }

    /// <summary>
    /// A collectible context that loads each assembly from a byte copy, resolving through <paramref name="mainAssemblyPath"/>'s
    /// deps.json, and takes the names <paramref name="shared"/> picks from <paramref name="parent"/> first.
    /// </summary>
    private sealed class CopyLoadContext(string mainAssemblyPath, AssemblyLoadContext? parent, Func<string?, bool>? shared)
        : AssemblyLoadContext($"e2e-checkout:{Path.GetFileName(mainAssemblyPath)}", isCollectible: true)
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);
        private readonly Dictionary<string, Assembly> loaded = new(StringComparer.OrdinalIgnoreCase);

        public Assembly LoadCopy(string path)
        {
            var name = AssemblyName.GetAssemblyName(path).Name!;
            if (!this.loaded.TryGetValue(name, out var assembly))
            {
                using var image = new MemoryStream(File.ReadAllBytes(path));
                this.loaded[name] = assembly = this.LoadFromStream(image);
            }

            return assembly;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is { } name && this.loaded.TryGetValue(name, out var assembly))
            {
                return assembly;
            }

            if (parent is not null && shared!(assemblyName.Name))
            {
                try
                {
                    return parent.LoadFromAssemblyName(assemblyName);
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException)
                {
                    // As ProductLoadContext: a shared-family assembly only the product uses loads from the product folder.
                }
            }

            // The framework is not in the deps.json, so it resolves to null and falls back to the default context.
            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadCopy(path);
        }
    }

    /// <summary>Exports only the spans of traces the case started, as the case-scoped listener does.</summary>
    private sealed class CaseOnly(object owner, BaseProcessor<Activity> inner) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data)
        {
            if ((bool)AcceptanceBinding.Call(owner, "StartedTrace", data.TraceId)!)
            {
                inner.OnEnd(data);
            }
        }

        protected override bool OnForceFlush(int timeoutMilliseconds) => inner.ForceFlush(timeoutMilliseconds);

        protected override bool OnShutdown(int timeoutMilliseconds) => inner.Shutdown(timeoutMilliseconds);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
