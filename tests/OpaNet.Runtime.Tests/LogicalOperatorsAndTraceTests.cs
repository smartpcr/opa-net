// -----------------------------------------------------------------------
// <copyright file="LogicalOperatorsAndTraceTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>Stage 4.2: <c>not</c>/<c>and</c>/<c>or</c> evaluator nodes (C-4) and trace emission with its cap.</summary>
[TestClass]
public sealed class LogicalOperatorsAndTraceTests
{
    private static readonly BuiltinServices Services = new(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));

    [TestMethod]
    [DataRow("true or t.count()", 0, true)]
    [DataRow("false or t.count()", 1, true)]
    [DataRow("false and t.count()", 0, false)]
    [DataRow("true and t.count()", 1, true)]
    public void LogicalOperators_ShortCircuit(string body, int expectedCalls, bool defined)
    {
        var calls = 0;
        var counting = new CountingBuiltin(() => calls++);
        var capabilities = WithBuiltin(Capabilities.Opa_1_23_0, "t.count");

        var result = Evaluate($"package x\n\np if {body}\n", "data.x.p", null, null, BuiltinRegistry.Create([counting]), capabilities);

        if (defined)
        {
            result.Results.Single().Expressions.Single().Value.Should().Be(RegoBoolean.True);
        }
        else
        {
            result.IsUndefined.Should().BeTrue();
        }

        calls.Should().Be(expectedCalls);
    }

    [TestMethod]
    public void Or_YieldsOneSolution_AndTraceShowsOneRuleExit()
    {
        const string Policy = "package x\n\ns contains 1 if input.a or input.b\n";

        var result = Evaluate(Policy, "data.x.s", """{"a":true,"b":true}""", new EvalOptions { Trace = TraceLevel.Full });

        result.Results.Single().Expressions.Single().Value.Should().Be(new RegoSet([RegoNumber.FromInt64(1)]));
        result.Trace!.Count(e => e.Op == TraceOp.Exit && e.Node == "s contains 1").Should().Be(1);
        result.TraceTruncated.Should().BeFalse();
    }

    [TestMethod]
    [DataRow("[1 | input.a or input.b]", "[1]")]
    [DataRow("[1 | input.a and input.b]", "[1]")]
    [DataRow("[1 | input.c or input.a]", "[1]")]
    [DataRow("[1 | input.a and input.c]", "[]")]
    [DataRow("[x | some x in input.xs; x > 1 or x < 0]", "[2,3]")]
    public void LogicalOperators_YieldAtMostOneSolutionPerBinding(string query, string expected)
    {
        var result = Evaluate("package x\n", query, """{"a":true,"b":true,"xs":[1,2,3]}""");

        result.Results.Single().Expressions.Single().Value.Should().Be(RegoJson.Parse(expected));
    }

    [TestMethod]
    public void FullTrace_NestsRuleQueriesUnderTheTopLevelQuery()
    {
        const string Policy = "package x\n\nallow if {\n\tinput.user.admin or input.user.suspended\n}\n";

        var trace = Evaluate(Policy, "data.x.allow", """{"user":{"admin":true}}""", new EvalOptions { Trace = TraceLevel.Full }).Trace!;

        trace[0].Op.Should().Be(TraceOp.Enter);
        var top = trace[0].QueryId;
        trace.Should().Contain(e => e.Op == TraceOp.Index && e.Message == "(matched 1 rule, early exit)");
        var ruleEnter = trace.Single(e => e.Op == TraceOp.Enter && e.Node == "allow := true");
        ruleEnter.ParentId.Should().Be(top);
        ruleEnter.QueryId.Should().NotBe(top);
        trace.Should().Contain(e => e.Op == TraceOp.Exit && e.Node == "input.user.admin" && e.Location!.Row == 4);
        trace.Should().Contain(e => e.Op == TraceOp.Eval && e.Node == "input.user.admin or input.user.suspended");
        trace.Should().NotContain(e => e.Node.Contains("suspended") && e.Op != TraceOp.Eval && e.Op != TraceOp.Redo);
        trace.Should().OnlyContain(e => e.Location != null);
        trace[^1].Op.Should().Be(TraceOp.Redo);
    }

    [TestMethod]
    public void FullTrace_RecordsFailAndUnify()
    {
        var trace = Evaluate("package x\n", "x := 1; x == 2", null, new EvalOptions { Trace = TraceLevel.Full }).Trace!;

        trace.Should().Contain(e => e.Op == TraceOp.Unify);
        trace.Should().Contain(e => e.Op == TraceOp.Fail && e.Node.Contains("2"));
        // Locals carry the compiler's rewritten names (e.g. __localq0__), as in OPA traces.
        trace.Should().Contain(e => e.Op == TraceOp.Eval && e.Locals.Values.Contains(RegoNumber.FromInt64(1)));
    }

    [TestMethod]
    public void TraceCap_KeepsExactlyMaxEvents()
    {
        const string Query = "n := count([i | some i in numbers.range(1, 100000)])";

        var full = Evaluate("package x\n", Query, null, new EvalOptions { Trace = TraceLevel.Full });
        full.Trace!.Count.Should().Be(EvalOptions.DefaultMaxTraceEvents);
        full.TraceTruncated.Should().BeTrue();
        full.Results.Single().Bindings["n"].Should().Be(RegoNumber.FromInt64(100000));

        var off = Evaluate("package x\n", Query, null, new EvalOptions { Trace = TraceLevel.Off });
        off.Trace.Should().BeNull();
        off.TraceTruncated.Should().BeFalse();

        var small = Evaluate("package x\n", "x := 1", null, new EvalOptions { Trace = TraceLevel.Full, MaxTraceEvents = 3 });
        small.Trace!.Count.Should().Be(3);
        small.TraceTruncated.Should().BeTrue();
    }

    [TestMethod]
    public void NotesLevel_RecordsOnlyNotes_WithTheirQuery()
    {
        const string Policy = "package x\n\np if {\n\ttrace(\"inside\")\n}\n";

        var notes = Evaluate(Policy, "data.x.p", null, new EvalOptions { Trace = TraceLevel.Notes }).Trace!;
        notes.Should().ContainSingle().Which.Message.Should().Be("inside");

        var full = Evaluate(Policy, "data.x.p", null, new EvalOptions { Trace = TraceLevel.Full }).Trace!;
        var note = full.Single(e => e.Op == TraceOp.Note);
        note.Node.Should().Be("trace(\"inside\")");
        full.Should().Contain(e => e.Op == TraceOp.Enter && e.Node == "p := true" && e.QueryId == note.QueryId);
    }

    [TestMethod]
    public void Note_HasTheSameQueryAndLocalsAtNotesAsAtFull()
    {
        const string Policy = "package x\n\np if {\n\tx := 42\n\ttrace(\"inside\")\n}\n";
        var bound = RegoNumber.FromInt64(42);

        var notesNote = Evaluate(Policy, "data.x.p", null, new EvalOptions { Trace = TraceLevel.Notes }).Trace!.Single();
        var full = Evaluate(Policy, "data.x.p", null, new EvalOptions { Trace = TraceLevel.Full }).Trace!;
        var fullNote = full.Single(e => e.Op == TraceOp.Note);

        var ruleEnter = full.Single(e => e.Op == TraceOp.Enter && e.Node == "p := true");
        fullNote.QueryId.Should().Be(ruleEnter.QueryId);
        fullNote.ParentId.Should().Be(ruleEnter.ParentId).And.NotBe(0);
        notesNote.QueryId.Should().Be(fullNote.QueryId);
        notesNote.ParentId.Should().Be(fullNote.ParentId);
        notesNote.Node.Should().Be(fullNote.Node);

        fullNote.Locals.Values.Should().Contain(bound);
        notesNote.Locals.Should().BeEquivalentTo(fullNote.Locals);
    }

    [TestMethod]
    public void Note_InAQueryOnlyCarriesThatQuerysBindings()
    {
        // After the rule query returns, the note in the enclosing query sees the outer frame again, not the rule's.
        const string Policy = "package x\n\np if {\n\ty := 7\n\ty > 0\n}\n";

        var note = Evaluate(Policy, "z := 5; data.x.p; trace(\"after\")", null, new EvalOptions { Trace = TraceLevel.Notes }).Trace!.Single();

        note.Locals.Values.Should().Contain(RegoNumber.FromInt64(5)).And.NotContain(RegoNumber.FromInt64(7));
    }

    [TestMethod]
    public void DefaultCompleteRule_IsTracedAsARuleQuery()
    {
        const string Policy = "package x\n\ndefault p := true\n\np if input.never\n";

        var result = Evaluate(Policy, "y := data.x.p", null, new EvalOptions { Trace = TraceLevel.Full });

        result.Results.Single().Bindings["y"].Should().Be(RegoBoolean.True);
        var trace = result.Trace!;
        var enter = trace.Single(e => e.Op == TraceOp.Enter && e.Node == "default p := true");
        enter.ParentId.Should().Be(trace[0].QueryId);
        trace.Should().Contain(e => e.Op == TraceOp.Exit && e.Node == "default p := true" && e.QueryId == enter.QueryId);
    }

    [TestMethod]
    public void DefaultFunction_IsTracedAsARuleQuery()
    {
        const string Policy = "package x\n\ndefault f(_) := 1\n\nf(x) := 2 if x > 10\n";

        var result = Evaluate(Policy, "y := data.x.f(2)", null, new EvalOptions { Trace = TraceLevel.Full });

        result.Results.Single().Bindings["y"].Should().Be(RegoNumber.FromInt64(1));
        var trace = result.Trace!;
        var enter = trace.Single(e => e.Op == TraceOp.Enter && e.Node.StartsWith("default f(", StringComparison.Ordinal));
        trace.Should().Contain(e => e.Op == TraceOp.Exit && e.Node == enter.Node && e.QueryId == enter.QueryId);
    }

    [TestMethod]
    public void BufferedTracer_DisablesItselfAtTheCap()
    {
        var tracer = new BufferedTracer(1);
        var e = new TraceEvent(TraceOp.Note, 0, 0, string.Empty, null, new Dictionary<string, RegoValue>(), "m");

        tracer.Trace(e);
        tracer.Enabled.Should().BeTrue();
        tracer.Trace(e);

        tracer.Events.Should().ContainSingle();
        tracer.Truncated.Should().BeTrue();
        tracer.Enabled.Should().BeFalse();
        NullTracer.Instance.Enabled.Should().BeFalse();
        ((Action)(() => _ = new BufferedTracer(-1))).Should().Throw<ArgumentOutOfRangeException>();
    }

    private static ResultSet Evaluate(string policy, string query, string? input, EvalOptions? options = null,
                                      BuiltinRegistry? builtins = null, Capabilities? capabilities = null)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parser.ParseText(policy));
        diagnostics.Should().BeEmpty();
        var compiled = CompilerPipeline.CreateDefault(capabilities ?? Capabilities.Opa_1_23_0)
            .Compile(new Dictionary<string, Module> { ["x.rego"] = module! });
        compiled.Errors.Should().BeEmpty();

        var (wrapper, queryDiagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {query} }}\n"));
        queryDiagnostics.Should().BeEmpty();
        var compiledQuery = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        compiledQuery.Errors.Should().BeEmpty();

        var evaluator = new Evaluator(compiled, builtins ?? DefaultBuiltins.Registry, new InMemoryStore(), Services);
        return evaluator.Evaluate(compiledQuery, input is null ? null : RegoJson.Parse(input), options);
    }

    // A capabilities profile with one extra zero-argument boolean builtin.
    private static Capabilities WithBuiltin(Capabilities baseline, string name)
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

    private sealed class CountingBuiltin(Action onCall) : IBuiltinImplementation
    {
        public string Name => "t.count";

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args)
        {
            onCall();
            return RegoBoolean.True;
        }
    }
}
