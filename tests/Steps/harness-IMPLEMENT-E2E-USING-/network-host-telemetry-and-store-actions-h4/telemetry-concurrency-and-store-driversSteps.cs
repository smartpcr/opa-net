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
using System.Text;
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
/// repo-tree scenario reads git's merge of <c>origin/main</c> and HEAD; the build scenario compiles into a private output
/// and runs the test projects as child <c>dotnet test</c> processes with the TRX logger.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class TelemetryConcurrencyAndStoreDriversSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_telemetry_concurrency_and_store_drivers";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";

    // Project-reference calls drop the private paths, so references resolve to their shared, already-built outputs; the
    // product copy is the bridge's own build, compiled here as a project of its own, so it is not repeated.
    private const string PrivateOutputTargets = """
        <Project>
          <ItemDefinitionGroup>
            <ProjectReference>
              <GlobalPropertiesToRemove>%(GlobalPropertiesToRemove);OutputPath;IntermediateOutputPath;CustomAfterMicrosoftCommonTargets</GlobalPropertiesToRemove>
            </ProjectReference>
          </ItemDefinitionGroup>
          <Target Name="AcceptanceProductCopy" />
        </Project>

        """;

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
    private ProcessRun? mergeTree;
    private string? mergedTree;

    private TempDirFixture? scratch;
    private List<(string Project, ProcessRun Run, string Bin)> builds = [];
    private Dictionary<string, (ProcessRun Run, string Trx)> testRuns = new(StringComparer.Ordinal);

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
        this.output.WriteLine($"HEAD {this.headSha}, {main} {resolved.Stdout.Trim()}");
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

    [When("this host's leg of {string} compiles {string} into a private output")]
    public async Task WhenPrivateBuild(string job, string projects)
    {
        job.Should().Be("build-and-test");
        this.scratch ??= new TempDirFixture();
        var targets = this.scratch.WriteFile("private-output.targets", PrivateOutputTargets);
        foreach (var project in SplitList(projects))
        {
            var root = this.scratch.Combine(project);
            var bin = Path.Combine(root, "bin") + Path.DirectorySeparatorChar;
            var build = await RunDotnet(
                ["build", ProjectPath(project), "--configuration", BuildConfiguration, "--no-restore", "--no-dependencies", "--disable-build-servers",
                    "-nodeReuse:false", "-v:n", $"-p:OutputPath={bin}", $"-p:IntermediateOutputPath={Path.Combine(root, "obj")}{Path.DirectorySeparatorChar}",
                    $"-p:CustomAfterMicrosoftCommonTargets={targets}"],
                null);
            this.output.WriteLine($"{build.Command} -> exit {build.ExitCode}");
            this.builds.Add((project, build, bin));
        }
    }

    [Then("every build exits {int} and reports {int} errors")]
    public void ThenEveryBuildSucceeds(int exitCode, int errors)
    {
        this.builds.Should().NotBeEmpty();
        foreach (var (project, build, bin) in this.builds)
        {
            build.ExitCode.Should().Be(exitCode, "{0} compiles: {1}", project, Tail(build.Stdout));
            build.Stdout.Should().MatchRegex($@"(?m)^\s*{errors} Error\(s\)", "the build summary of {0} reports its error count", project);
            File.Exists(Path.Combine(bin, project + ".dll")).Should().BeTrue("{0} compiled into the private output", project);
        }
    }

    [Then("{string}, {string} and {string} each implement every IProductHost member, including {string}")]
    public void ThenTheImplementersImplementEveryMember(string bridge, string throwing, string recording, string members)
    {
        var contract = AcceptanceBinding.Type("OpaNet.Acceptance.Product.IProductHost");
        var methods = contract.GetMethods();
        methods.Select(m => m.Name).Should().Contain(SplitList(members));
        var host = AcceptanceBinding.Type("OpaNet.Acceptance.Product.ProductLoadContext").GetProperty("Host")!.GetValue(null)!;
        var implementers = new[] { host.GetType() }
            .Concat(AcceptanceBinding.Host.GetTypes().Where(t => t.Name == throwing || t.Name == recording))
            .ToList();
        implementers.Select(t => t.Name).Should().BeEquivalentTo([bridge, throwing, recording]);
        foreach (var type in implementers)
        {
            type.IsAbstract.Should().BeFalse();
            contract.IsAssignableFrom(type).Should().BeTrue("{0} implements IProductHost", type.Name);
            var map = type.GetInterfaceMap(contract);
            map.TargetMethods.Should().HaveCount(methods.Length).And.OnlyContain(m => m != null && !m.IsAbstract, "{0} implements every member", type.Name);
        }
    }

    [When("the gate's dotnet test runs {string} with the TRX logger into a fresh results directory")]
    public async Task WhenTheGateTests(string projects)
    {
        this.scratch ??= new TempDirFixture();
        var results = this.scratch.Combine("TestResults");
        Directory.CreateDirectory(results);
        foreach (var project in SplitList(projects))
        {
            // --no-build: built in this configuration by this project's build-order references; the nested journal
            // replaces an outer gate's, so the child run never writes into it.
            var test = await RunDotnet(
                ["test", ProjectPath(project), "--configuration", BuildConfiguration, "--no-build", "--logger", $"trx;LogFileName={project}.trx",
                    "--results-directory", results, "-nodeReuse:false"],
                new Dictionary<string, string> { ["OPANET_ACCEPTANCE_JOURNAL"] = Path.Combine(results, $"{project}-executed.jsonl") });
            this.output.WriteLine($"{test.Command} -> exit {test.ExitCode}");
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
            var counters = XDocument.Load(trx).Descendants(XName.Get("Counters", TrxNamespace)).Single();
            int.Parse(counters.Attribute("failed")!.Value, CultureInfo.InvariantCulture).Should().Be(failed, project);
            int.Parse(counters.Attribute("executed")!.Value, CultureInfo.InvariantCulture).Should().BeGreaterThanOrEqualTo(executed, project);
            this.output.WriteLine($"{project}: executed {counters.Attribute("executed")!.Value}, failed {counters.Attribute("failed")!.Value}");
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

    private static string ProjectPath(string project) =>
        project.StartsWith("OpaNet.Acceptance", StringComparison.Ordinal)
            ? Path.Combine(AcceptanceBinding.RepoRoot, "tests", "bdd", "bindings", "dotnet", project, project + ".csproj")
            : Path.Combine(AcceptanceBinding.RepoRoot, "tests", project, project + ".csproj");

    private static Task<ProcessRun> Git(params string[] args)
    {
        var info = NewStartInfo("git");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return RunAsync(info);
    }

    private static Task<ProcessRun> RunDotnet(IEnumerable<string> args, Dictionary<string, string>? environment)
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        var info = NewStartInfo(!string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet");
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
