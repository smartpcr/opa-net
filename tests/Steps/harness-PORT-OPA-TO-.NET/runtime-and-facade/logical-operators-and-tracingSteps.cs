// -----------------------------------------------------------------------
// <copyright file="logical-operators-and-tracingSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.runtime_and_facade;

using System.Text;
using System.Text.Json;
using FluentAssertions;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>logical-operators-and-tracing.feature</c> (Stage 4.2). Policies are parsed at the requested
/// Rego version, compiled through <see cref="CompilerPipeline.CreateDefault"/> and evaluated by an
/// <see cref="Evaluator"/> with an injected <see cref="FakeClock"/> and <see cref="SeededRandom"/>; the v2 corpus runs
/// through <see cref="EvaluatorConformanceTarget"/> over the embedded corpus.
/// </summary>
[Binding]
public sealed class LogicalOperatorsAndTracingSteps
{
    private const string ModuleName = "x.rego";

    // Effectively uncapped (BufferedTracer does not preallocate) so the trace-cap policy's full trace completes untruncated.
    private const int RaisedTraceCap = int.MaxValue;

    // Number of cases in ExpectedV2Files in the vendored opa-1.23.0 corpus (testdata/opa-1.23.0/SOURCE.txt).
    private const int ExpectedV2Cases = 177;

    // The 24 v2 files of the vendored opa-1.23.0 corpus (design M3: "all 24 v2 files pass"): 21 logic_operators,
    // 2 negation, 1 indexing. They opt in with `import rego.v2` or `import future.keywords.and|or|not`. Ordinal order.
    private static readonly string[] ExpectedV2Files =
    [
        "indexing/data-collection-membership.yaml",
        "logic_operators/and_basic.yaml",
        "logic_operators/and_explicit_body.yaml",
        "logic_operators/and_short_circuit.yaml",
        "logic_operators/builtin_calls.yaml",
        "logic_operators/chained.yaml",
        "logic_operators/comprehension.yaml",
        "logic_operators/default_and_else.yaml",
        "logic_operators/every.yaml",
        "logic_operators/grouping.yaml",
        "logic_operators/iteration.yaml",
        "logic_operators/local_collision.yaml",
        "logic_operators/negation.yaml",
        "logic_operators/nesting.yaml",
        "logic_operators/or_basic.yaml",
        "logic_operators/or_explicit_body.yaml",
        "logic_operators/or_short_circuit.yaml",
        "logic_operators/or_single_result.yaml",
        "logic_operators/precedence.yaml",
        "logic_operators/rego_v2_import.yaml",
        "logic_operators/rule_head.yaml",
        "logic_operators/with_modifier.yaml",
        "negation/test-not-body-rego-v2.yaml",
        "negation/test-not-body.yaml",
    ];

    // The subset of ExpectedV2Files that ConformanceSummary.DiscoverV2Files matches (literal `import rego.v2`).
    private static readonly string[] ExpectedRegoV2ImportFiles =
    [
        "logic_operators/rego_v2_import.yaml",
        "negation/test-not-body-rego-v2.yaml",
    ];

    private static readonly System.Text.RegularExpressions.Regex V2OptInImport = new(
        @"^\s*import\s+(rego\.v2|future\.keywords\.(and|or|not))\s*$",
        System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly BuiltinServices Services = new(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));

    private readonly IReqnrollOutputHelper output;

    private string? policy;
    private RegoValue? input;
    private ResultSet? result;
    private ResultSet? v2Result;
    private ResultSet? v1Result;
    private string? countingName;
    private int calls;
    private IReadOnlyList<ConformanceCase>? v2Cases;
    private List<string>? v2Failures;

    public LogicalOperatorsAndTracingSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private string Policy => this.policy ?? throw new InvalidOperationException("No policy was given.");

    private IReadOnlyList<ConformanceCase> V2Cases => this.v2Cases ?? throw new InvalidOperationException("No v2 cases were discovered.");

    // ---------------- setup ----------------
    [Given(@"^the logical-operators policy:$")]
    public void GivenPolicy(string text)
    {
        this.policy = text;
    }

    [Given(@"^the logical-operators input is '(.*)'$")]
    public void GivenInput(string json)
    {
        this.input = RegoJson.Parse(json);
    }

    [Given(@"^a counting test builtin ""([^""]+)"" declared in the capabilities profile$")]
    public void GivenCountingBuiltin(string name)
    {
        this.countingName = name;
        Capabilities.Opa_1_23_0.ContainsBuiltin(name).Should().BeFalse("{0} must be a test-only builtin", name);
    }

    // ---------------- S2: v1 vs v2 not ----------------
    [When(@"^""([^""]+)"" is evaluated with the module parsed at V2 and at V1$")]
    public void WhenEvaluatedAtBothVersions(string query)
    {
        this.v2Result = this.Evaluate(query, RegoVersion.V2, this.input, null);
        this.v1Result = this.Evaluate(query, RegoVersion.V1, this.input, null);
    }

    [Then(@"^at V2 the logical-operators result is true$")]
    public void ThenV2True()
    {
        SingleValue(this.v2Result).Should().Be(RegoBoolean.True, "at v2 an undefined intermediate inside not makes the negation succeed");
    }

    [Then(@"^at V1 the logical-operators result is undefined$")]
    public void ThenV1Undefined()
    {
        var set = this.v1Result ?? throw new InvalidOperationException("Nothing was evaluated at V1.");
        set.IsUndefined.Should().BeTrue("at v1 the expanded count call is undefined, so the rule body fails");
        set.Results.Should().BeEmpty();
    }

    [Then(@"^with input '(.*)' both V2 and V1 yield true$")]
    public void ThenBothTrueWithInput(string json)
    {
        var other = RegoJson.Parse(json);
        SingleValue(this.Evaluate("data.neg.deny", RegoVersion.V2, other, null)).Should().Be(RegoBoolean.True);
        SingleValue(this.Evaluate("data.neg.deny", RegoVersion.V1, other, null)).Should().Be(RegoBoolean.True, "v1 negation itself works when roles is defined");
    }

    // ---------------- or short-circuits ----------------
    [When(@"^""([^""]+)"" is evaluated by the logical-operators evaluator$")]
    public void WhenEvaluated(string query)
    {
        this.result = this.Evaluate(query, RegoVersion.V2, this.input, null);
    }

    [Then(@"^the logical-operators result is true$")]
    public void ThenResultTrue()
    {
        SingleValue(this.result).Should().Be(RegoBoolean.True);
    }

    [Then(@"^""([^""]+)"" was invoked (\d+) times$")]
    public void ThenInvoked(string name, int expected)
    {
        name.Should().Be(this.countingName);
        this.calls.Should().Be(expected);
    }

    [Then(@"^with ""([^""]+)"" as the body ""([^""]+)"" is invoked (\d+) time$")]
    public void ThenInvokedWithBody(string body, string name, int expected)
    {
        name.Should().Be(this.countingName);
        this.policy = $"package x\n\np if {body}\n";
        this.calls = 0;
        SingleValue(this.Evaluate("data.x.p", RegoVersion.V2, this.input, null)).Should().Be(RegoBoolean.True);
        this.calls.Should().Be(expected, "the counter must observe the right operand when the left is false");
    }

    // ---------------- A3 v2 corpus ----------------
    [Given(@"^every discovered corpus file importing rego\.v2$")]
    public void GivenV2Files()
    {
        // Pinned to the vendored corpus so a discovery regression (matcher or dropped resource) cannot shrink the gate.
        ConformanceCorpus.Files.Keys.Should().Contain(ExpectedV2Files, "the vendored opa-1.23.0 corpus holds every v2 file");

        ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases)
            .Should().Equal(ExpectedRegoV2ImportFiles, "discovery must find exactly the corpus files importing rego.v2");

        var optedIn = ConformanceCorpus.Cases
            .Where(c => c.Modules.Any(m => V2OptInImport.IsMatch(m)))
            .Select(c => c.File)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        optedIn.Should().Equal(ExpectedV2Files, "the design's v2 coverage is the 24 files opting in by import");

        var files = ExpectedV2Files.ToHashSet(StringComparer.Ordinal);
        this.v2Cases = ConformanceCorpus.Cases.Where(c => files.Contains(c.File)).ToList();
        this.v2Cases.Select(c => c.File).Distinct(StringComparer.Ordinal).Should().HaveCount(ExpectedV2Files.Length, "every v2 file contributes cases");
        this.v2Cases.Should().HaveCount(ExpectedV2Cases, "the v2 case count is pinned to the vendored corpus");
        this.output.WriteLine($"v2_files={files.Count} v2_cases={this.v2Cases.Count}");
    }

    [When(@"^each of their cases is run through the evaluator with the skeleton builtins$")]
    public void WhenRunV2Cases()
    {
        var target = new EvaluatorConformanceTarget();
        this.v2Failures = this.V2Cases
            .Select(c => (c.Id, Outcome: ConformanceRunner.Run(c, target, ConformanceCorpus.Exclusions)))
            .Where(r => r.Outcome.Kind != ConformanceOutcomeKind.Passed)
            .Select(r => $"{r.Id}: {r.Outcome.Kind}: {r.Outcome.Message}")
            .ToList();
        this.output.WriteLine($"v2_passed={this.V2Cases.Count - this.v2Failures.Count} v2_failed={this.v2Failures.Count}");
    }

    [Then(@"^no v2 case is excluded or skipped$")]
    public void ThenNoneExcluded()
    {
        this.V2Cases.Where(c => ConformanceCorpus.Exclusions.ContainsKey(c.Id)).Select(c => c.Id)
            .Should().BeEmpty("architecture.md 2.3.1: v2 cases may not be excluded");
        this.V2Cases.Where(c => c.Skip).Select(c => c.Id).Should().BeEmpty("v2 cases may not be skipped");
    }

    [Then(@"^every v2 case passes$")]
    public void ThenEveryV2Passes()
    {
        var failures = this.v2Failures ?? throw new InvalidOperationException("The v2 cases were not run.");
        failures.Should().BeEmpty("every v2 case must pass (none unsupported)");
    }

    // ---------------- trace cap ----------------
    [When(@"^""([^""]+)"" is evaluated by the logical-operators evaluator with Trace = Full$")]
    public void WhenEvaluatedWithFullTrace(string query)
    {
        this.result = this.Evaluate(query, RegoVersion.V2, this.input, new EvalOptions { Trace = TraceLevel.Full });
    }

    [Then(@"^ResultSet\.Trace holds exactly (\d+) events$")]
    public void ThenTraceCount(int expected)
    {
        EvalOptions.DefaultMaxTraceEvents.Should().Be(expected);
        var set = this.result ?? throw new InvalidOperationException("Nothing was evaluated.");
        set.Trace.Should().NotBeNull().And.HaveCount(expected);
    }

    [Then(@"^ResultSet\.TraceTruncated is true$")]
    public void ThenTraceTruncated()
    {
        (this.result ?? throw new InvalidOperationException("Nothing was evaluated.")).TraceTruncated.Should().BeTrue();
    }

    [Then(@"^the logical-operators result is the number (\d+)$")]
    public void ThenResultNumber(long expected)
    {
        SingleValue(this.result).Should().Be(RegoNumber.FromInt64(expected), "truncating the trace must not change the answer");
    }

    [Then(@"^the same policy produces more than (\d+) trace events when the cap is raised$")]
    public void ThenMoreEventsWhenRaised(int threshold)
    {
        var raised = this.Evaluate("data.x.n", RegoVersion.V2, this.input, new EvalOptions { Trace = TraceLevel.Full, MaxTraceEvents = RaisedTraceCap });
        this.output.WriteLine($"raised-cap trace events={raised.Trace!.Count} truncated={raised.TraceTruncated}");
        raised.TraceTruncated.Should().BeFalse("the raised cap is above the policy's real event count, so nothing is dropped");
        raised.Trace.Count.Should().BeGreaterThan(threshold);
        SingleValue(raised).Should().Be(RegoNumber.FromInt64(100_000), "an untruncated trace yields the same answer");
    }

    // ---------------- helpers ----------------
    private static RegoValue SingleValue(ResultSet? set)
    {
        var s = set ?? throw new InvalidOperationException("Nothing was evaluated.");
        s.IsUndefined.Should().BeFalse();
        return s.Results.Should().ContainSingle().Which.Expressions.Should().ContainSingle().Which.Value;
    }

    // A capabilities profile whose only builtin is one zero-argument boolean test builtin.
    private static Capabilities WithOnlyBuiltin(Capabilities baseline, string name)
    {
        var json = JsonSerializer.Serialize(new
        {
            builtins = new[] { new { name, decl = new { type = "function", args = Array.Empty<object>(), result = new { type = "boolean" } } } },
            features = baseline.Features,
            future_keywords = baseline.FutureKeywords,
        });
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return Capabilities.Load(stream);
    }

    private ResultSet Evaluate(string query, RegoVersion version, RegoValue? inputDoc, EvalOptions? options)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parser.ParseText(this.Policy, new ParserOptions(version)));
        diagnostics.Should().BeEmpty("the policy must parse cleanly");

        var capabilities = Capabilities.Opa_1_23_0;
        var builtins = DefaultBuiltins.Registry;
        if (this.countingName is { } name)
        {
            capabilities = WithOnlyBuiltin(capabilities, name);
            builtins = BuiltinRegistry.Create([new CountingBuiltin(name, () => this.calls++)]);
        }

        var compiled = CompilerPipeline.CreateDefault(capabilities)
            .Compile(new Dictionary<string, Module>(StringComparer.Ordinal) { [ModuleName] = module! });
        compiled.Errors.Should().BeEmpty("the policy must compile cleanly");

        var (wrapper, queryDiagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {query} }}\n"));
        queryDiagnostics.Should().BeEmpty("the query must parse cleanly");
        var compiledQuery = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        compiledQuery.Errors.Should().BeEmpty("the query must compile cleanly");

        return new Evaluator(compiled, builtins, new InMemoryStore(), Services).Evaluate(compiledQuery, inputDoc, options);
    }

    private sealed class CountingBuiltin(string name, Action onCall) : IBuiltinImplementation
    {
        public string Name { get; } = name;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args)
        {
            onCall();
            return RegoBoolean.True;
        }
    }
}
