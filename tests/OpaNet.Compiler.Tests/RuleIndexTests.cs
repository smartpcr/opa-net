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
    public void BuildRuleIndices_FullCompile_AttachesIndices()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np if input.a == 1\n"));

        result.Errors.Should().BeEmpty();
        result.ExecutedStages.Should().Contain(StageNames.BuildRuleIndices);
        result.HasRuleIndices.Should().BeTrue();
    }

    private static (CompileResult Result, IRuleIndex Index) Compile(string source, string rule)
    {
        var result = Pipeline.Compile(PipelineTestModules.ParseNamed(new ParserOptions(RegoVersion.V1), ("m.rego", source)));
        result.Errors.Should().BeEmpty();
        var index = result.RuleIndex(Path(rule));
        index.Should().NotBeNull();
        return (result, index!);
    }

    private static List<Rule> Rules(CompileResult result, string rule) =>
        result.RuleTree!.Find(Path(rule).Terms)!.Values.Where(r => !r.Default).ToList();

    private static Ref Path(string rule) =>
        new([new Term(new Var("data")), new Term(new StringValue("p")), new Term(new StringValue(rule))]);

    private static InputResolver Input(params (string Key, string Value)[] fields) =>
        new(new ObjectValue([.. fields.Select(f => new ObjectItem(new Term(new StringValue(f.Key)), new Term(new StringValue(f.Value))))]));

    /// <summary>Resolves <c>input.*</c> refs against an object; anything else is undefined.</summary>
    private sealed class InputResolver(ObjectValue input) : IValueResolver
    {
        public bool TryResolve(Ref reference, out AstValue? value)
        {
            value = null;
            if (reference.Terms[0].Value is not Var { Name: "input" })
            {
                return true;
            }

            AstValue current = input;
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
