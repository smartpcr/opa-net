// -----------------------------------------------------------------------
// <copyright file="AstJsonWriterTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Ast;

using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;

[TestClass]
public sealed class AstJsonWriterTests
{
    [TestMethod]
    public void Write_GeneratedBodyRule_MatchesOpaParseShape()
    {
        // `package a.b` + `p := 1` as `opa parse --format json` prints it.
        var module = Module(Rule(Head("p", Num("1"), assign: true), GeneratedTrueBody()));

        var expected = """
            {"package":{"path":[{"type":"var","value":"data"},{"type":"string","value":"a"},{"type":"string","value":"b"}]},"rules":[{"head":{"name":"p","ref":[{"type":"var","value":"p"}],"value":{"type":"number","value":1},"assign":true},"body":[{"index":0,"generated":true,"terms":{"type":"boolean","value":true}}]}]}
            """;
        Compact(AstJsonWriter.Write(module)).Should().Be(expected);
    }

    [TestMethod]
    public void Write_SetAndObject_EmittedInUpstreamCompareOrderNotSourceOrder()
    {
        // "Source order is truth" breaks here: upstream sorts sets and object keys by ast.Compare.
        var set = new Term(new SetValue([Str("b"), Num("10"), Num("9.5"), new Term(NullValue.Instance), Str("a")]));
        var obj = new Term(new ObjectValue([new ObjectItem(Str("z"), Num("1")), new ObjectItem(Num("2"), Num("3"))]));
        var module = Module(Rule(Head("p", new Term(new ArrayValue([set, obj]))), GeneratedTrueBody()));

        var value = JsonNode.Parse(AstJsonWriter.Write(module))!["rules"]![0]!["head"]!["value"]!["value"]!;

        value[0]!["value"]!.ToJsonString().Should().Be(
            """[{"type":"null","value":{}},{"type":"number","value":9.5},{"type":"number","value":10},{"type":"string","value":"a"},{"type":"string","value":"b"}]""");
        value[1]!["value"]!.ToJsonString().Should().Be(
            """[[{"type":"number","value":2},{"type":"number","value":3}],[{"type":"string","value":"z"},{"type":"number","value":1}]]""");
    }

    [TestMethod]
    public void Write_CallExprAndComment_UseArrayTermsAndBase64CommentWithLocation()
    {
        var call = new Expr { Index = 0, Terms = new CallTerms([Ref(Var("eq")), Var("x"), Num("1")]) };
        var module = new Module
        {
            Package = new Package { Path = new Ref([Var("data"), Str("a")]) },
            Rules = [Rule(Head("p", True()), new Body([call]))],
            Comments = [new Comment { Text = Encoding.UTF8.GetBytes(" hi"), Location = new Location("x.rego", 2, 1, 0, " hi") }],
        };

        var json = JsonNode.Parse(AstJsonWriter.Write(module))!;

        json["rules"]![0]!["body"]![0]!["terms"]!.AsArray().Should().HaveCount(3);
        json["comments"]!.ToJsonString().Should().Be("""[{"Text":"IGhp","Location":{"file":"x.rego","row":2,"col":1}}]""");
    }

    [TestMethod]
    public void Write_NumberBeyondDouble_KeptAsRawText()
    {
        var module = Module(Rule(Head("p", Num("1e400")), GeneratedTrueBody()));

        Compact(AstJsonWriter.Write(module)).Should().Contain("\"value\":1e400");
    }

    [TestMethod]
    public void Write_SchemaAnnotation_EmitsPathWithoutLocationsEvenWhenLocationsRequested()
    {
        var located = new Term(new Var("input")) { Location = new Location("x.rego", 3, 13, 0, "input") };
        var schema = new SchemaAnnotation { Path = new Ref([located]), Schema = new Ref([Var("schema"), Str("user")]) };
        var annotations = new Annotations { Scope = "rule", Schemas = [schema] };
        var rule = new Rule { Head = Head("p", True()), Body = GeneratedTrueBody(), Annotations = [annotations] };

        var json = JsonNode.Parse(AstJsonWriter.Write(Module(rule), includeLocations: true))!;

        json["rules"]![0]!["annotations"]![0]!.ToJsonString().Should().Be(
            """{"schemas":[{"path":[{"type":"var","value":"input"}],"schema":[{"type":"var","value":"schema"},{"type":"string","value":"user"}]}],"scope":"rule"}""");
    }

    [TestMethod]
    public void Compare_NumbersAndUtf8Strings_FollowGoOrder()
    {
        AstComparer.CompareNumbers("1.0", "1").Should().Be(0);
        AstComparer.CompareNumbers("1e400", "1e399").Should().BePositive();
        AstComparer.CompareNumbers("-1e400", "-1e399").Should().BeNegative();
        AstComparer.CompareNumbers("0.1", "1e-2").Should().BePositive();
        AstComparer.CompareNumbers("-0", "0").Should().Be(0);
        AstComparer.CompareNumbers("1e99999999999999999999", "1e400").Should().BePositive();

        // U+1F600 (surrogate pair) is above U+FFFD in UTF-8 byte order, below it in UTF-16 order.
        AstComparer.CompareUtf8("\U0001F600", "\uFFFD").Should().BePositive();
    }

    [TestMethod]
    public void CompareNumbers_ExtremeExponents_KeepExactOrder()
    {
        // long.MinValue exponent: previously Math.Abs overflowed.
        AstComparer.CompareNumbers("1e-9223372036854775808", "0").Should().BePositive();
        AstComparer.CompareNumbers("-1e-9223372036854775808", "0").Should().BeNegative();

        // Distinct exponents beyond 2^60: previously both saturated to the same value and compared equal.
        AstComparer.CompareNumbers("1e1152921504606846977", "1e1152921504606846976").Should().BePositive();
        AstComparer.CompareNumbers("1e-1152921504606846977", "1e-1152921504606846976").Should().BeNegative();
        AstComparer.CompareNumbers("10e1152921504606846976", "1e1152921504606846977").Should().Be(0);
    }

    private static string Compact(string json) => JsonNode.Parse(json)!.ToJsonString();

    private static Term Var(string name) => new(new Var(name));

    private static Term Str(string value) => new(new StringValue(value));

    private static Term Num(string text) => new(new NumberValue(text));

    private static Term True() => new(new BooleanValue(true));

    private static Term Ref(params Term[] terms) => new(new Ref(terms));

    private static Head Head(string name, Term value, bool assign = false) =>
        new() { Name = name, Reference = new Ref([Var(name)]), Value = value, Assign = assign };

    private static Body GeneratedTrueBody() =>
        new([new Expr { Index = 0, Generated = true, Terms = True() }]);

    private static Rule Rule(Head head, Body body) => new() { Head = head, Body = body };

    private static Module Module(params Rule[] rules) => new()
    {
        Package = new Package { Path = new Ref([Var("data"), Str("a"), Str("b")]) },
        Rules = rules,
    };
}
