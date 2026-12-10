// -----------------------------------------------------------------------
// <copyright file="EvaluatorTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using System.Globalization;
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

/// <summary>Stage 4.1 evaluator core: documents, rules, comprehensions, with, errors, cancellation and depth.</summary>
[TestClass]
public sealed class EvaluatorTests
{
    // C-43: no test reads the real clock or random source.
    private static readonly BuiltinServices Services = new(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));

    private static readonly BuiltinRegistry Builtins = BuiltinRegistry.Create(
    [
        new TestBuiltin("equal", (_, a) => RegoBoolean.Of(a[0] == a[1])),
        new TestBuiltin("neq", (_, a) => RegoBoolean.Of(a[0] != a[1])),
        new TestBuiltin("count", (_, a) => a[0] is IReadOnlyCollection<RegoValue> c ? RegoNumber.FromInt64(c.Count) : null),
    ]);

    private static readonly BuiltinRegistry MockBuiltins = BuiltinRegistry.Create(
    [
        new TestBuiltin("equal", (_, a) => RegoBoolean.Of(a[0] == a[1])),
        new TestBuiltin("count", (_, a) => a[0] is IReadOnlyCollection<RegoValue> c ? RegoNumber.FromInt64(c.Count) : null),
        new TestBuiltin("array.reverse", (_, a) => new RegoArray(((RegoArray)a[0]).Items.Reverse())),
        new TestBuiltin("object.union_n", (_, a) => ((RegoArray)a[0]).Items.Cast<RegoObject>().Aggregate(
            RegoObject.Empty, (acc, o) => o.Aggregate(acc, (m, kv) => m.SetItem(kv.Key, kv.Value)))),
    ]);

    [TestMethod]
    public void PartialSet_IsSortedAndDeduplicated()
    {
        var value = Eval("package p\n\ns contains x if { some x in input.xs }", "data.p.s", """{"xs":[3,1,2,1]}""");

        RegoJson.ToJsonString(value!).Should().Be("[1,2,3]");
    }

    [TestMethod]
    public void CompleteRules_DistinctOutputs_RaiseConflict()
    {
        var act = () => Eval("package x\n\np := 1 if true\np := 2 if true", "data.x.p");

        var error = act.Should().Throw<RegoEvalException>().Which;
        (error.Code, error.Message).Should().Be(("eval_conflict_error", "rule data.x.p produced conflicting values"));
    }

    [TestMethod]
    public void PartialObject_DuplicateKeyWithDistinctValues_RaisesConflict()
    {
        var act = () => Eval("package x\n\no[k] := v if { some k, v in input.a }\no[k] := 0 if { some k, _ in input.a }", "data.x.o",
                             """{"a":{"k":1}}""");

        var error = act.Should().Throw<RegoEvalException>().Which;
        (error.Code, error.Message).Should().Be(("eval_conflict_error", "object keys must be unique"));
    }

    [TestMethod]
    public void WithInput_OverridesEmptyInput()
    {
        var value = Eval("package x\n\nallow if input.user == \"alice\"", "data.x.allow with input.user as \"alice\"", "{}");

        value.Should().Be(RegoBoolean.True);
        Eval("package x\n\nallow if input.user == \"alice\"", "data.x.allow", "{}").Should().BeNull();
    }

    [TestMethod]
    public void WithData_AndFunctionMock_AreScopedToTheExpression()
    {
        const string Policy = "package x\n\np := data.cfg.limit\nq := count([1, 2])";
        var store = new InMemoryStore((RegoObject)RegoJson.Parse("""{"cfg":{"limit":3}}"""));

        Eval(Policy, "data.x.p", store: store).Should().Be(RegoNumber.FromInt64(3));
        Eval(Policy, "data.x.p with data.cfg.limit as 5", store: store).Should().Be(RegoNumber.FromInt64(5));
        Eval(Policy, "data.x.q with count as 42").Should().Be(RegoNumber.FromInt64(42));
        Evaluate(Policy, "data.x.q with count as 42; data.x.q", null, Builtins, null).Results.Single().Expressions
            .Select(e => e.Value).Should().Equal(RegoNumber.FromInt64(42), RegoNumber.FromInt64(2));
    }

    [TestMethod]
    public void Functions_Else_And_Default()
    {
        const string Policy = """
            package x

            f(v) := "one" if v == 1
            else := "other"

            default d := 7
            d := 8 if input.eight
            """;

        Eval(Policy, "[data.x.f(1), data.x.f(2), data.x.d]").Should().Be(RegoJson.Parse("""["one","other",7]"""));
        Eval(Policy, "data.x.d", """{"eight":true}""").Should().Be(RegoNumber.FromInt64(8));
    }

    [TestMethod]
    public void Comprehensions_Every_Not_AndPackageDocument()
    {
        const string Policy = """
            package x

            arr := [y | some y in input.xs; y != 2]
            obj := {k: v | some k, v in input.m}
            all_positive if { every x in input.xs { x != 0 } }
            no_flag if not input.flag
            groups := [g | some key in input.keys; g := [p | some p in input.pairs; p[0] == key]]
            """;
        const string Input = """{"xs":[3,2,1],"m":{"a":1},"keys":["a","b"],"pairs":[["a",1],["b",2],["a",3]]}""";

        Eval(Policy, "data.x.arr", Input).Should().Be(RegoJson.Parse("[3,1]"));
        Eval(Policy, "data.x.obj", Input).Should().Be(RegoJson.Parse("""{"a":1}"""));
        Eval(Policy, "data.x.all_positive", Input).Should().Be(RegoBoolean.True);
        Eval(Policy, "data.x.all_positive", """{"xs":[1,0]}""").Should().BeNull();
        Eval(Policy, "data.x.no_flag", Input).Should().Be(RegoBoolean.True);
        Eval(Policy, "data.x.groups", Input).Should().Be(RegoJson.Parse("""[[["a",1],["a",3]],[["b",2]]]"""));
        Evaluate(Policy, "data.x.groups", RegoJson.Parse(Input), Builtins, new EvalOptions { Metrics = true })
            .Metrics!.CacheHits.Should().Be(1, "the indexed comprehension is built once and answers the second key from its groups");
        RegoJson.ToJsonString(Eval(Policy, "data.x", """{"xs":[]}""")!)
            .Should().Be("""{"all_positive":true,"arr":[],"groups":[],"no_flag":true,"obj":{}}""");
    }

    [TestMethod]
    public void QueryBindings_UseOriginalNames()
    {
        var set = Evaluate("package x\n\nxs := [1, 2]", "some i; data.x.xs[i] == 2", null, Builtins, null);

        set.Results.Should().ContainSingle().Which.Bindings.Should().ContainKey("i").WhoseValue.Should().Be(RegoNumber.FromInt64(1));
    }

    [TestMethod]
    public void BuiltinError_StrictRaises_NonStrictIsUndefined()
    {
        var failing = BuiltinRegistry.Create([new TestBuiltin("count", (_, _) => throw new BuiltinException("boom"))]);

        Evaluate("package x\n\np := count([1])", "data.x.p", null, failing, null).IsUndefined.Should().BeTrue();
        var act = () => Evaluate("package x\n\np := count([1])", "data.x.p", null, failing, new EvalOptions { StrictBuiltinErrors = true });

        var error = act.Should().Throw<RegoEvalException>().Which;
        (error.Code, error.Message).Should().Be(("eval_builtin_error", "count: boom"));
    }

    [TestMethod]
    public void Cancellation_AfterBuiltinEntered_RaisesCancelError()
    {
        using var entered = new ManualResetEventSlim();
        using var cts = new CancellationTokenSource();
        var blocking = BuiltinRegistry.Create([new TestBuiltin("count", (ctx, _) =>
        {
            entered.Set();
            ctx.CancellationToken.WaitHandle.WaitOne();
            ctx.CancellationToken.ThrowIfCancellationRequested();
            return RegoNumber.FromInt64(1);
        })]);
        ResultSet? result = null;

        var task = Task.Run(() => result = Evaluate("package x\n\np := count([1])", "data.x.p", null, blocking, null, cts.Token));
        entered.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
        cts.Cancel();

        var error = task.Invoking(t => t.GetAwaiter().GetResult()).Should().Throw<RegoEvalException>().Which;
        (error.Code, error.Message).Should().Be(("eval_cancel_error", "caller cancelled query execution"));
        result.Should().BeNull();
    }

    [TestMethod]
    public void Timeout_RaisesCancelError()
    {
        var blocking = BuiltinRegistry.Create([new TestBuiltin("count", (ctx, _) =>
        {
            ctx.CancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            return RegoNumber.FromInt64(1);
        })]);

        var act = () => Evaluate("package x\n\np := count([1])", "data.x.p", null, blocking, new EvalOptions { Timeout = TimeSpan.FromMilliseconds(50) });

        act.Should().Throw<RegoEvalException>().Which.Code.Should().Be("eval_cancel_error");
    }

    [TestMethod]
    public void MaxDepth_IsEnforcedAtTheBoundary()
    {
        const string Policy = "package x\n\na := b\nb := c\nc := 1";

        Evaluate(Policy, "data.x.a", null, Builtins, null, maxDepth: 3).Results.Should().ContainSingle();
        var act = () => Evaluate(Policy, "data.x.a", null, Builtins, null, maxDepth: 2);

        act.Should().Throw<RegoEvalException>().Which.Code.Should().Be("eval_internal_error");
        new Evaluator(Compile(Policy), Builtins, new InMemoryStore(), Services).MaxDepth.Should().Be(1_000);
    }

    [TestMethod]
    public void ObjectUnification_BindsVariablesOnBothSides()
    {
        var set = Evaluate("package x\n\np := 1", """{"a": x, "b": 1} = {"a": 2, "b": y}""", null, Builtins, null);

        var bindings = set.Results.Should().ContainSingle().Which.Bindings;
        (bindings["x"], bindings["y"]).Should().Be((RegoNumber.FromInt64(2), RegoNumber.FromInt64(1)));
        Evaluate("package x\n\np := 1", """{"a": x} = input.o""", RegoJson.Parse("""{"o":{"b":2}}"""), Builtins, null).IsUndefined.Should().BeTrue();
    }

    [TestMethod]
    [DataRow("[x, y] = [y, 1]")]
    [DataRow("""{"a": x, "b": y} = {"a": y, "b": 1}""")]
    [DataRow("[[x], y] = [[y], [1][0]]")]
    public void Unification_VariableAliases_AreResolvedByLaterPairs(string query)
    {
        var bindings = Evaluate("package x\n\np := 1", query, null, Builtins, null).Results.Should().ContainSingle().Which.Bindings;

        (bindings["x"], bindings["y"]).Should().Be((RegoNumber.FromInt64(1), RegoNumber.FromInt64(1)));
    }

    [TestMethod]
    public void WithBuiltinMock_ReplacementDoesNotCallOtherMock()
    {
        // withkeyword/test-with-builtin-mock.yaml "mock will not call other mock": g's count must reach the real
        // builtin, not the outer `count as f` replacement (f would raise an object key conflict).
        const string Policy = """
            package x

            f(x) := object.union_n(x) if {x: i | x := ["a", "a"][i]}

            g(x) := count(x)

            p if {
                q with count as f
            }

            q if {
                r with object.union_n as g
            }

            r if {
                object.union_n([{}])
            }
            """;

        Evaluate(Policy, "data.x.p", null, MockBuiltins, null).Results.Single().Expressions.Single().Value.Should().Be(RegoBoolean.True);
    }

    [TestMethod]
    public void WithBuiltinMock_NestedScopeHandling()
    {
        // withkeyword/test-with-builtin-mock.yaml "nested scope handling".
        const string Policy = """
            package x

            f(x) := object.union_n(x)

            g(x) := 123 if {
                count(x)
                s with array.reverse as h
            }

            h(_) := ["replaced"]

            p if q with object.union_n as f

            q if r with count as g

            r if {
                x := [{"foo": 4}, {"baz": 5}]
                count(x) == 123
                object.union_n(x) == {"foo": 4, "baz": 5}
            }

            s if {
                x := [{}]
                array.reverse(x) == ["replaced"]
            }
            """;

        Evaluate(Policy, "data.x.p", null, MockBuiltins, null).Results.Single().Expressions.Single().Value.Should().Be(RegoBoolean.True);
    }

    [TestMethod]
    public void WithRootData_OverridesThenRestores()
    {
        var set = Evaluate("package x\n\np := 1", """a := data.x.p with data as {"x": {"p": 2}}; b := data.x.p""", null, Builtins, null);

        var bindings = set.Results.Should().ContainSingle().Which.Bindings;
        (bindings["a"], bindings["b"]).Should().Be((RegoNumber.FromInt64(2), RegoNumber.FromInt64(1)));
    }

    [TestMethod]
    public void WithFunctionMock_ReplacementCallingOriginal_DoesNotRecurse()
    {
        // withkeyword/test-with-function-mock.yaml "simple scope handling (no recursion here)".
        var value = Eval("package x\n\nf(_) := 2\n\ng(x) := f(x)\n\np := y if { y := f(1) with f as g }", "data.x.p");

        value.Should().Be(RegoNumber.FromInt64(2));
    }

    [TestMethod]
    [DataRow("1")]
    [DataRow("\"abc\"")]
    [DataRow("true")]
    [DataRow("null")]
    public void Every_NonIterableDomain_Fails(string domain)
    {
        const string Policy = "package x\n\np if { every v in input.xs { true } }";

        Eval(Policy, "data.x.p", $$"""{"xs":{{domain}}}""").Should().BeNull();
        Eval(Policy, "data.x.p", """{"xs":[]}""").Should().Be(RegoBoolean.True);
    }

    [TestMethod]
    public void CompleteRules_AgreeingConstantHeads_StopAtFirstRuleThatHolds()
    {
        // q is never evaluated: entering it would exceed MaxDepth = 1.
        Evaluate("package x\n\np if true\n\np if q\n\nq if true", "data.x.p", null, Builtins, null, maxDepth: 1)
            .Results.Single().Expressions.Single().Value.Should().Be(RegoBoolean.True);
        var act = () => Evaluate("package x\n\np := 1 if true\n\np := 2 if q\n\nq if true", "data.x.p", null, Builtins, null, maxDepth: 2);
        act.Should().Throw<RegoEvalException>().Which.Code.Should().Be("eval_conflict_error");
    }

    [TestMethod]
    public void Timeout_WithoutBuiltins_RaisesCancelError()
    {
        var xs = new RegoArray(Enumerable.Range(0, 1_000_000).Select(i => (RegoValue)RegoNumber.FromInt64(i)));
        var input = new RegoObject([new(new RegoString("xs"), xs)]);
        var options = new EvalOptions { Timeout = TimeSpan.FromMilliseconds(10) };

        var act = () => Evaluate("package x\n\np if { every v in input.xs { v = v } }", "data.x.p", input, BuiltinRegistry.Create([]), options);

        act.Should().Throw<RegoEvalException>().Which.Code.Should().Be("eval_cancel_error");
    }

    [TestMethod]
    public void ConcurrentEvaluations_EachReturnTheirOwnResult()
    {
        var compiled = Compile("package x\n\np := input.n");
        var (wrapper, _) = AstLowerer.Lower(Parser.ParseText("package __q\n\n__r if { data.x.p }\n"));
        var query = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        var evaluator = new Evaluator(compiled, Builtins, new InMemoryStore(), Services);
        var wrong = 0;

        // Callers racing for pooled stack workers must each wait for their own work, not a previous caller's signal.
        Parallel.For(0, 4000, new ParallelOptions { MaxDegreeOfParallelism = 16 }, n =>
        {
            var input = new RegoObject([new(new RegoString("n"), RegoNumber.FromInt64(n))]);
            var set = evaluator.Evaluate(query, input);
            if (set is null || RegoJson.ToJsonString(set.Results.Single().Expressions.Single().Value) != n.ToString(CultureInfo.InvariantCulture))
            {
                Interlocked.Increment(ref wrong);
            }
        });

        wrong.Should().Be(0);
    }

    [TestMethod]
    public void Evaluate_OnAReusedStackWorker_RunsUnderEachCallersExecutionContext()
    {
        var caller = new AsyncLocal<string?>();
        var builtins = BuiltinRegistry.Create([new TestBuiltin("count", (_, _) => new RegoString(caller.Value ?? "none"))]);
        var compiled = Compile("package x\n\np := count([])");
        var (wrapper, _) = AstLowerer.Lower(Parser.ParseText("package __q\n\n__r if { data.x.p }\n"));
        var query = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        var evaluator = new Evaluator(compiled, builtins, new InMemoryStore(), Services);

        // Sequential callers reuse one pooled worker; each must see its own AsyncLocal (and Activity.Current) values.
        var seen = new List<string>();
        foreach (var name in new[] { "a", "b", "c" })
        {
            caller.Value = name;
            seen.Add(RegoJson.ToJsonString(evaluator.Evaluate(query, null).Results.Single().Expressions.Single().Value));
        }

        caller.Value = null;
        seen.Should().Equal("\"a\"", "\"b\"", "\"c\"");
    }

    private static RegoValue? Eval(string policy, string query, string? input = null, InMemoryStore? store = null)
    {
        var set = Evaluate(policy, query, input is null ? null : RegoJson.Parse(input), Builtins, null, store: store);
        return set.IsUndefined ? null : set.Results.Single().Expressions.Single().Value;
    }

    private static ResultSet Evaluate(string policy, string query, RegoValue? input, BuiltinRegistry builtins, EvalOptions? options,
                                      CancellationToken cancellationToken = default, int maxDepth = Evaluator.DefaultMaxDepth,
                                      InMemoryStore? store = null)
    {
        var compiled = Compile(policy);
        var (wrapper, diagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {query} }}\n"));
        diagnostics.Should().BeEmpty();
        var compiledQuery = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        compiledQuery.Errors.Should().BeEmpty();

        var evaluator = new Evaluator(compiled, builtins, store ?? new InMemoryStore(), Services) { MaxDepth = maxDepth };
        return evaluator.Evaluate(compiledQuery, input, options, cancellationToken);
    }

    private static CompileResult Compile(string policy)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parser.ParseText(policy));
        diagnostics.Should().BeEmpty();
        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).Compile(new Dictionary<string, Module> { ["x.rego"] = module! });
        compiled.Errors.Should().BeEmpty();
        return compiled;
    }

    private sealed class TestBuiltin(string name, Func<BuiltinContext, RegoValue[], RegoValue?> body) : IBuiltinImplementation
    {
        public string Name { get; } = name;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args) => body(context, args.ToArray());
    }
}
