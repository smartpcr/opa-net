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
    }

    [TestMethod]
    public void CandidateSoundness_GeneratedAndOrRules_NeverExcludeASatisfiableRule()
    {
        var random = new Random(20250123);
        string?[] domain = ["x", "y", "z", null];

        // 2^6 combinations of `or` alternatives: past the 32-path cap, which falls back to the unconditional indices.
        var wide = new Cond.And([.. Enumerable.Range(0, 6).Select(i =>
            (Cond)new Cond.Or([new Cond.Leaf(0, i % 2 == 0 ? "a" : "b", "x"), new Cond.Leaf(0, i % 2 == 0 ? "a" : "b", "y")]))]);
        for (var policy = 0; policy < 40; policy++)
        {
            var conds = Enumerable.Range(0, 6).Select(_ => Cond.Generate(random, 3)).Append(wide).ToList();
            var source = "package p\nimport rego.v2\n" + string.Concat(conds.Select(c => $"allow if {c.Rego()}\n"));
            var (result, index) = Compile(source, "allow");
            var rules = Rules(result, "allow");

            foreach (var a in domain)
            {
                foreach (var b in domain)
                {
                    var input = new Dictionary<string, string?> { ["a"] = a, ["b"] = b };
                    var fields = input.Where(f => f.Value is not null).Select(f => (f.Key, f.Value!)).ToArray();
                    var candidates = index.Lookup(Input(fields)).Rules;
                    for (var i = 0; i < conds.Count; i++)
                    {
                        if (conds[i].Holds(input))
                        {
                            candidates.Should().Contain(rules[i], $"`{conds[i].Rego()}` holds for a={a ?? "<undefined>"}, b={b ?? "<undefined>"}");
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

    private static Ref Path(string rule) =>
        new([new Term(new Var("data")), new Term(new StringValue("p")), new Term(new StringValue(rule))]);

    private static InputResolver Input(params (string Key, string Value)[] fields) =>
        new(Obj([.. fields.Select(f => (f.Key, (AstValue)new StringValue(f.Value)))]));

    private static ObjectValue Obj(params (string Key, AstValue Value)[] fields) =>
        new([.. fields.Select(f => new ObjectItem(new Term(new StringValue(f.Key)), new Term(f.Value)))]);

    /// <summary>Resolves <c>input.*</c> and <c>data.*</c> refs against objects; anything else is undefined.</summary>
    private sealed class InputResolver(ObjectValue input, ObjectValue? data = null) : IValueResolver
    {
        public bool TryResolve(Ref reference, out AstValue? value)
        {
            value = null;
            AstValue? current = reference.Terms[0].Value switch
            {
                Var { Name: "input" } => input,
                Var { Name: "data" } => data,
                _ => null,
            };
            if (current is null)
            {
                return true;
            }

            foreach (var term in reference.Terms.Skip(1))
            {
                var item = (current as ObjectValue)?.Items.FirstOrDefault(i => RegoText.Equal(i.Key.Value, term.Value));
                if (item is null)
                {
                    return true;
                }

                current = item.Value.Value;
            }

            value = current;
            return true;
        }
    }

    /// <summary>A generated rule body condition over input.a and input.b, and an oracle for it independent of OPA.</summary>
    private abstract record Cond
    {
        private static readonly string[] Values = ["x", "y", "z"];

        public static Cond Generate(Random random, int depth)
        {
            if (depth == 0 || random.Next(3) == 0)
            {
                return new Leaf(random.Next(5), random.Next(2) == 0 ? "a" : "b", Values[random.Next(Values.Length)]);
            }

            var ops = Enumerable.Range(0, 2 + random.Next(2)).Select(_ => Generate(random, depth - 1)).ToList();
            return random.Next(2) == 0 ? new And(ops) : new Or(ops);
        }

        public abstract string Rego();

        public abstract bool Holds(Dictionary<string, string?> input);

        // A braced body is an operand already, and cannot be parenthesised.
        protected static string Wrap(Cond c) => c is Leaf { Kind: 3 } ? c.Rego() : $"({c.Rego()})";

        /// <summary>
        /// Kind 0: `input.f == v`; 1: `input.f in {v, w}`; 2: `input.f != v` and 4: `count(input.f) == 1` (neither
        /// indexable on a value); 3: `some e in {v, w}; input.f == e` (iteration over a literal).
        /// </summary>
        public sealed record Leaf(int Kind, string Field, string Value) : Cond
        {
            private string Next => Values[(Array.IndexOf(Values, this.Value) + 1) % Values.Length];

            public override string Rego() => this.Kind switch
            {
                0 => $"input.{this.Field} == \"{this.Value}\"",
                1 => $"input.{this.Field} in {{\"{this.Value}\", \"{this.Next}\"}}",
                2 => $"input.{this.Field} != \"{this.Value}\"",
                3 => $"{{ some e in {{\"{this.Value}\", \"{this.Next}\"}}; input.{this.Field} == e }}",
                _ => $"count(input.{this.Field}) == 1",
            };

            public override bool Holds(Dictionary<string, string?> input) => input[this.Field] is { } v && this.Kind switch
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

            public override bool Holds(Dictionary<string, string?> input) => this.Ops.All(o => o.Holds(input));
        }

        public sealed record Or(List<Cond> Ops) : Cond
        {
            public override string Rego() => string.Join(" or ", this.Ops.Select(Wrap));

            public override bool Holds(Dictionary<string, string?> input) => this.Ops.Any(o => o.Holds(input));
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
