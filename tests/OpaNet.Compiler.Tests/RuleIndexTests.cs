// -----------------------------------------------------------------------
// <copyright file="RuleIndexTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Compiler.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Indexing;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Syntax;

/// <summary>Stage 3.5: <c>BuildRuleIndices</c> and the <see cref="RuleIndex"/> lookups it enables.</summary>
[TestClass]
public sealed class RuleIndexTests
{
    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    public void EqualityIndexing_HundredDistinctMethods_ReturnsExactlyTheMatchingRule()
    {
        var methods = Enumerable.Range(0, 100).Select(i => i == 37 ? "GET" : $"M{i}").ToList();
        var source = "package p\n" + string.Concat(methods.Select(m => $"allow if input.method == \"{m}\"\n"));
        var (result, index) = Compile(source, "allow");

        var rules = Rules(result, "allow");
        rules.Should().HaveCount(100);
        var lookup = index.Lookup(Input(("method", "GET")));

        lookup.Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[37]);
        lookup.Else.Should().BeEmpty();
        lookup.EarlyExit.Should().BeTrue();
        index.Lookup(Input(("method", "M5"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[5]);
        index.Lookup(Input(("method", "PUT"))).Empty.Should().BeTrue();
        index.AllRules(null).Rules.Should().HaveCount(100);
    }

    [TestMethod]
    public void OrOperandIndexing_V2_OnlyTheRuleWithTheMatchingAlternativeIsACandidate()
    {
        var (result, index) = Compile(
            "package p\nimport rego.v2\n" +
            "allow if input.method == \"GET\" or input.method == \"HEAD\"\n" +
            "allow if input.method == \"POST\"\n",
            "allow");
        var rules = Rules(result, "allow");

        index.Lookup(Input(("method", "HEAD"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Input(("method", "GET"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Input(("method", "POST"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[1]);
        index.Lookup(Input(("method", "PUT"))).Rules.Should().BeEmpty();
    }

    [TestMethod]
    public void AndOperandIndexing_V2_EveryOperandConstrainsTheRule()
    {
        var (result, index) = Compile(
            "package p\nimport rego.v2\n" +
            "allow if input.method == \"GET\" and input.user == \"alice\"\n" +
            "allow if input.method == \"POST\"\n",
            "allow");
        var rules = Rules(result, "allow");

        index.Lookup(Input(("method", "GET"), ("user", "alice"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Input(("method", "GET"), ("user", "bob"))).Rules.Should().BeEmpty();
    }

    [TestMethod]
    public void MembershipIndexing_RefInLiteralSet_IsACandidateForEachMember()
    {
        var (result, index) = Compile(
            "package p\n" +
            "allow if input.method in {\"GET\", \"HEAD\"}\n" +
            "allow if input.method == \"POST\"\n",
            "allow");
        var rules = Rules(result, "allow");

        index.Lookup(Input(("method", "HEAD"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Input(("method", "POST"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[1]);
        index.Lookup(Input(("method", "DELETE"))).Rules.Should().BeEmpty();
    }

    [TestMethod]
    public void RefBasedIndexing_UndefinedRef_ExcludesTheRulesRequiringIt_AndUnknownKeepsEveryRule()
    {
        var (result, index) = Compile(
            "package p\n" +
            "allow if input.admin\n" +
            "allow if input.method == \"GET\"\n" +
            "default allow := false\n",
            "allow");
        var rules = Rules(result, "allow");

        var lookup = index.Lookup(Input(("method", "GET")));
        lookup.Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[1]);
        lookup.Default.Should().NotBeNull();
        index.Lookup(Input(("admin", "yes"), ("method", "PUT"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(new UnknownResolver()).Rules.Should().HaveCount(2);
    }

    [TestMethod]
    public void ElseBranches_AreGroupedUnderTheirRule()
    {
        var (result, index) = Compile(
            "package p\n" +
            "r := 1 if input.x == \"a\"\n" +
            "else := 2 if input.x == \"b\"\n",
            "r");
        var rule = Rules(result, "r").Single();

        var lookup = index.Lookup(new UnknownResolver());
        lookup.Rules.Should().ContainSingle().Which.Should().BeSameAs(rule);
        lookup.Else[rule].Should().ContainSingle().Which.Should().BeSameAs(rule.Else);

        // As upstream, the first rule of a group the lookup reaches is the candidate, an else branch included.
        index.Lookup(Input(("x", "b"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rule.Else);
    }

    [TestMethod]
    public void IterationIndexing_SomeXInLiteralSet_IndexesEveryElement()
    {
        var (result, index) = Compile(
            "package p\n" +
            "allow if { some method in {\"GET\", \"HEAD\"}; input.method == method }\n" +
            "allow if input.method == \"POST\"\n",
            "allow");
        var rules = Rules(result, "allow");

        index.Lookup(Input(("method", "HEAD"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Input(("method", "GET"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Input(("method", "POST"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[1]);
        index.Lookup(Input(("method", "DELETE"))).Rules.Should().BeEmpty();
    }

    [TestMethod]
    public void CollectionKeyIndexing_DataKeyedByInput_OnlyTheCollectionHoldingTheKeyIsACandidate()
    {
        var (result, index) = Compile(
            "package p\n" +
            "r := 1 if data.groups.g1[input.subject]\n" +
            "r := 2 if data.groups.g2[input.subject]\n",
            "r");
        var rules = Rules(result, "r");
        var groups = Obj(("g1", Obj(("alice", new BooleanValue(true)))), ("g2", Obj(("bob", new BooleanValue(true)))));
        var data = Obj(("groups", groups));

        index.Lookup(new InputResolver(Obj(("subject", new StringValue("alice"))), data)).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(new InputResolver(Obj(("subject", new StringValue("bob"))), data)).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[1]);
        index.Lookup(new InputResolver(Obj(("subject", new StringValue("carol"))), data)).Rules.Should().BeEmpty();
        index.Lookup(new UnknownResolver()).Rules.Should().HaveCount(2);
        index.AllRules(null).EarlyExit.Should().BeFalse("the rules disagree on their value");
    }

    [TestMethod]
    public void CollectionKeyIndexing_RulesAgreeOnValue_SkipMembershipUnlessEveryCandidateIsEvaluated()
    {
        var (result, index) = Compile(
            "package p\n" +
            "allow if data.groups.g1[input.subject]\n" +
            "allow if data.groups.g2[input.subject]\n",
            "allow");
        var rules = Rules(result, "allow");
        var data = Obj(("groups", Obj(("g1", Obj(("alice", new BooleanValue(true)))), ("g2", Obj(("bob", new BooleanValue(true)))))));
        var alice = Obj(("subject", new StringValue("alice")));

        // Both rules produce `true`, so evaluation stops at the first that holds: asking the collections is wasted.
        var lookup = index.Lookup(new InputResolver(alice, data));
        lookup.Rules.Should().Equal(rules[0], rules[1]);
        lookup.EarlyExit.Should().BeTrue();
        index.Lookup(new InputResolver(alice, data, everyCandidateEvaluated: false)).Rules.Should().HaveCount(2);
        index.AllRules(null).EarlyExit.Should().BeTrue();

        index.Lookup(new InputResolver(alice, data, everyCandidateEvaluated: true)).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(new InputResolver(Obj(("subject", new StringValue("carol"))), data, everyCandidateEvaluated: true)).Rules.Should().BeEmpty();
    }

    [TestMethod]
    public void FunctionOperandIndexing_ArgEqualsValue_IsIndexedAsArgsN()
    {
        // args[0] and input.y tie on rule count, so Sorted() falls back to locations, and args[0] has none.
        var (result, index) = Compile(
            "package p\n" +
            "f(x) := 1 if { x == \"a\"; input.y == \"q\" }\n" +
            "f(x) := 2 if { x == \"b\"; input.y == \"r\" }\n",
            "f");
        var rules = Rules(result, "f");
        InputResolver Call(string arg, string y) => new(Obj(("y", new StringValue(y))), args: Arr(arg));

        index.Lookup(Call("a", "q")).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Call("b", "r")).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[1]);
        index.Lookup(Call("b", "q")).Rules.Should().BeEmpty();
        index.Lookup(Call("c", "q")).Rules.Should().BeEmpty();
        index.Lookup(new UnknownResolver()).Rules.Should().HaveCount(2);
    }

    [TestMethod]
    public void WildcardRefIndexing_ElementEqualsValue_RequiresTheValueInTheCollection()
    {
        var (result, index) = Compile(
            "package p\n" +
            "allow if input.xs[_] == \"v\"\n" +
            "allow if input.method == \"POST\"\n",
            "allow");
        var rules = Rules(result, "allow");
        InputResolver Xs(AstValue xs, string method = "GET") => new(Obj(("xs", xs), ("method", new StringValue(method))));

        index.Lookup(Xs(Arr("a", "v"))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Xs(new SetValue([new Term(new StringValue("v"))]))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Xs(Obj(("k", new StringValue("v"))))).Rules.Should().ContainSingle().Which.Should().BeSameAs(rules[0]);
        index.Lookup(Xs(Obj(("v", new StringValue("k"))))).Rules.Should().BeEmpty("an object's keys are not its elements");
        index.Lookup(Xs(Arr("a"))).Rules.Should().BeEmpty();
        index.Lookup(Xs(Arr("v"), "POST")).Rules.Should().Equal(rules[0], rules[1]);
    }

    [TestMethod]
    public void BuildRuleIndices_GeneralRef_IndexesEveryRuleInItsExtentTogether()
    {
        var result = Compile(
            "package p\n" +
            "b.c[x].e := 1 if some x in [\"k\"]\n" +
            "b.c.d := 2\n" +
            "b.c.d2.e[x] := 3 if some x in [\"k\"]\n");

        var index = result.RuleIndex(Path("b", "c"));
        index.Should().NotBeNull();
        index!.AllRules(null).Rules.Select(r => r.Head.Value!.Value.ToString()).Should().BeEquivalentTo("1", "2", "3");
        result.RuleIndex(Path("b", "c", "d")).Should().BeNull();
        result.RuleIndex(Path("b", "c", "d2", "e")).Should().BeNull();
    }

    [TestMethod]
    public void CandidateSoundness_GeneratedAndOrRules_NeverExcludeASatisfiableRule()
    {
        var random = new Random(20250123);
        string?[] domain = ["x", "y", "z", null];
        string[] args = ["x", "y", "z"];
        string[]?[] xss = [null, [], ["x"], ["y", "z"]];

        // 2^6 combinations of `or` alternatives: past the 32-path cap, which falls back to the unconditional indices.
        var wide = new Cond.And([.. Enumerable.Range(0, 6).Select(i =>
            (Cond)new Cond.Or([new Cond.Leaf(0, i % 2 == 0 ? "a" : "b", "x"), new Cond.Leaf(0, i % 2 == 0 ? "a" : "b", "y")]))]);
        for (var policy = 0; policy < 40; policy++)
        {
            var conds = Enumerable.Range(0, 6).Select(_ => Cond.Generate(random, 3)).Append(wide).ToList();
            var source = "package p\nimport rego.v2\n" + string.Concat(conds.Select(c => $"f(c) if {c.Rego()}\n"));
            var (result, index) = Compile(source, "f");
            var rules = Rules(result, "f");

            foreach (var a in domain)
            {
                foreach (var b in domain)
                {
                    foreach (var c in args)
                    {
                        foreach (var xs in xss)
                        {
                            var env = new Cond.Env(new Dictionary<string, string?> { ["a"] = a, ["b"] = b, ["c"] = c }, xs);
                            var candidates = index.Lookup(env.Resolver()).Rules;
                            for (var i = 0; i < conds.Count; i++)
                            {
                                if (conds[i].Holds(env))
                                {
                                    candidates.Should().Contain(rules[i], $"`{conds[i].Rego()}` holds for {env}");
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    [TestMethod]
    public void ComprehensionIndex_OuterVarTheBodyOutputs_IsTheKey()
    {
        var result = Compile("package p\nq contains ys if { x := data.foo[_]; ys := [y | data.bar[y] = x] }\n");

        var index = result.ComprehensionIndices.Values.Should().ContainSingle().Subject;
        index.Term.Value.Should().BeOfType<ArrayComprehension>();
        var key = index.Keys.Should().ContainSingle().Subject.Value.Should().BeOfType<Var>().Subject;
        result.RewrittenVars[key.Name].Should().Be("x");
    }

    [TestMethod]
    [DataRow("x := data.foo[_]; ys := [y | y := x[0]]", DisplayName = "unsafe: closes over x it does not output")]
    [DataRow("x := data.foo[_]; ys := [y | data.bar[y]]", DisplayName = "no outer var to key on")]
    [DataRow("x := data.foo[_]; ys := [y | data.bar[x][y]]", DisplayName = "regression: iterates over a candidate")]
    [DataRow("x := data.foo[_]; ys := [y | data.bar[y] = x; zs := [z | z := x]]", DisplayName = "nested comprehension closes over x")]
    [DataRow("x := data.foo[_]; not [y | data.bar[y] = x] == []; ys := 1", DisplayName = "not an assignment")]
    public void ComprehensionIndex_UnindexableComprehension_IsNotIndexed(string body)
    {
        var result = Compile($"package p\nq contains ys if {{ {body} }}\n");

        result.ComprehensionIndices.Should().BeEmpty();
    }

    [TestMethod]
    public void BuildRuleIndices_FullCompile_AttachesIndices()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np if input.a == 1\n"));

        result.Errors.Should().BeEmpty();
        result.ExecutedStages.Should().Contain(StageNames.BuildRuleIndices);
        result.HasRuleIndices.Should().BeTrue();
    }

    private static CompileResult Compile(string source)
    {
        var result = Pipeline.Compile(PipelineTestModules.ParseNamed(new ParserOptions(RegoVersion.V1), ("m.rego", source)));
        result.Errors.Should().BeEmpty();
        return result;
    }

    private static (CompileResult Result, IRuleIndex Index) Compile(string source, string rule)
    {
        var result = Compile(source);
        var index = result.RuleIndex(Path(rule));
        index.Should().NotBeNull();
        return (result, index!);
    }

    private static List<Rule> Rules(CompileResult result, string rule) =>
        result.RuleTree!.Find(Path(rule).Terms)!.Values.Where(r => !r.Default).ToList();

    private static Ref Path(params string[] segments) =>
        new([new Term(new Var("data")), new Term(new StringValue("p")), .. segments.Select(s => new Term(new StringValue(s)))]);

    private static InputResolver Input(params (string Key, string Value)[] fields) =>
        new(Obj([.. fields.Select(f => (f.Key, (AstValue)new StringValue(f.Value)))]));

    private static ObjectValue Obj(params (string Key, AstValue Value)[] fields) =>
        new([.. fields.Select(f => new ObjectItem(new Term(new StringValue(f.Key)), new Term(f.Value)))]);

    private static ArrayValue Arr(params string[] elements) => new([.. elements.Select(e => new Term(new StringValue(e)))]);

    /// <summary>
    /// Resolves <c>input.*</c>, <c>data.*</c> and <c>args[n]</c> refs against values; anything else is undefined.
    /// <paramref name="everyCandidateEvaluated"/> set implements <see cref="IIndexEveryCandidateEvaluated"/>.
    /// </summary>
    private sealed class InputResolver(ObjectValue input, ObjectValue? data = null, ArrayValue? args = null, bool? everyCandidateEvaluated = null)
        : IValueResolver, IIndexEveryCandidateEvaluated
    {
        public bool IndexEveryCandidateEvaluated => everyCandidateEvaluated ?? false;

        public bool TryResolve(Ref reference, out AstValue? value)
        {
            value = null;
            AstValue? current = reference.Terms[0].Value switch
            {
                Var { Name: "input" } => input,
                Var { Name: "data" } => data,
                Var { Name: "args" } => args,
                _ => null,
            };

            foreach (var term in reference.Terms.Skip(1))
            {
                current = current switch
                {
                    ObjectValue o => o.Items.FirstOrDefault(i => RegoText.Equal(i.Key.Value, term.Value))?.Value.Value,
                    ArrayValue a when term.Value is NumberValue n && int.TryParse(n.Text, out var i) && i >= 0 && i < a.Elements.Count => a.Elements[i].Value,
                    _ => null,
                };
            }

            value = current;
            return true;
        }
    }

    /// <summary>
    /// A generated function body condition over input.a, input.b, input.xs and the operand c, and an oracle for it
    /// independent of OPA.
    /// </summary>
    private abstract record Cond
    {
        private static readonly string[] Values = ["x", "y", "z"];
        private static readonly string[] Fields = ["a", "b", "c"];

        public static Cond Generate(Random random, int depth)
        {
            if (depth == 0 || random.Next(3) == 0)
            {
                return new Leaf(random.Next(6), Fields[random.Next(Fields.Length)], Values[random.Next(Values.Length)]);
            }

            var ops = Enumerable.Range(0, 2 + random.Next(2)).Select(_ => Generate(random, depth - 1)).ToList();
            return random.Next(2) == 0 ? new And(ops) : new Or(ops);
        }

        public abstract string Rego();

        public abstract bool Holds(Env env);

        // A braced body is an operand already, and cannot be parenthesised.
        protected static string Wrap(Cond c) => c is Leaf { Kind: 3 or 5 } ? c.Rego() : $"({c.Rego()})";

        /// <summary>The input fields (c is the function operand, always defined) and input.xs, an array.</summary>
        public sealed record Env(Dictionary<string, string?> Fields, string[]? Xs)
        {
            public InputResolver Resolver()
            {
                var input = this.Fields.Where(f => f.Key != "c" && f.Value is not null).Select(f => (f.Key, (AstValue)new StringValue(f.Value!)));
                if (this.Xs is not null)
                {
                    input = input.Append(("xs", Arr(this.Xs)));
                }

                return new InputResolver(Obj([.. input]), args: Arr(this.Fields["c"]!));
            }

            public override string ToString() =>
                string.Join(", ", this.Fields.Select(f => $"{f.Key}={f.Value ?? "<undefined>"}")) +
                $", xs={(this.Xs is null ? "<undefined>" : $"[{string.Join(", ", this.Xs)}]")}";
        }

        /// <summary>
        /// Kind 0: `input.f == v`; 1: `input.f in {v, w}`; 2: `input.f != v` and 4: `count(input.f) == 1` (neither
        /// indexable on a value); 3: `some e in {v, w}; input.f == e` (iteration over a literal); 5: `input.xs[_] == v`, braced because a bare operand cannot hold the wildcard var.
        /// Field c is the operand itself, indexed as args[0].
        /// </summary>
        public sealed record Leaf(int Kind, string Field, string Value) : Cond
        {
            private string Next => Values[(Array.IndexOf(Values, this.Value) + 1) % Values.Length];

            private string Operand => this.Field == "c" ? "c" : $"input.{this.Field}";

            public override string Rego() => this.Kind switch
            {
                0 => $"{this.Operand} == \"{this.Value}\"",
                1 => $"{this.Operand} in {{\"{this.Value}\", \"{this.Next}\"}}",
                2 => $"{this.Operand} != \"{this.Value}\"",
                3 => $"{{ some e in {{\"{this.Value}\", \"{this.Next}\"}}; {this.Operand} == e }}",
                5 => $"{{ input.xs[_] == \"{this.Value}\" }}",
                _ => $"count({this.Operand}) == 1",
            };

            public override bool Holds(Env env) => this.Kind == 5
                ? env.Xs?.Contains(this.Value) == true
                : env.Fields[this.Field] is { } v && this.Kind switch
                {
                    0 => v == this.Value,
                    1 or 3 => v == this.Value || v == this.Next,
                    2 => v != this.Value,
                    _ => true,
                };
        }

        public sealed record And(List<Cond> Ops) : Cond
        {
            public override string Rego() => string.Join(" and ", this.Ops.Select(Wrap));

            public override bool Holds(Env env) => this.Ops.All(o => o.Holds(env));
        }

        public sealed record Or(List<Cond> Ops) : Cond
        {
            public override string Rego() => string.Join(" or ", this.Ops.Select(Wrap));

            public override bool Holds(Env env) => this.Ops.Any(o => o.Holds(env));
        }
    }

    /// <summary>Answers nothing, as partial evaluation does for unknowns.</summary>
    private sealed class UnknownResolver : IValueResolver
    {
        public bool TryResolve(Ref reference, out AstValue? value)
        {
            value = null;
            return false;
        }
    }
}
