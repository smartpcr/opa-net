// -----------------------------------------------------------------------
// <copyright file="ParserTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Parsing;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

/// <summary>Stage 2.2 parser scenarios (implementation-plan.md, e2e-scenarios.md E2E-P2-02..08).</summary>
[TestClass]
public sealed class ParserTests
{
    private const string Shapes = """
        package example.authz

        import rego.v2
        import data.lib.helpers as h

        default allow := false

        allow if input.user.admin or not (input.user.suspended or input.user.locked)

        deny contains msg if {
            some i, role in input.roles
            role == "guest"; i > 0
            msg := $"user {input.user.name} denied"
        }

        a.b.c[x] := y if { x := "k"; y := 1 }
        f(x, y) := x + y * 2 - 1

        tier := "gold" if input.n > 10
        else := "silver" if input.n > 5
        else := "bronze"

        all_ok if every k, v in input.items { v.ok == true; k != "" }
        q := [x | x := input.xs[_]; x % 2 == 0]
        s := {x | some x in input.xs}
        o := {k: v | some k, v in input.m}
        lit := {"a": [1, -2.5, null], "b": {true, false}, "c": set()}
        u := input.s & {1} | {2}
        m if { count(input.xs) > 0 } and { input.y in ["a", "b"] }
        w if data.p with input as {"x": 1} with data.q as true
        kw := input.if.contains["else"]
        """;

    [TestMethod]
    public void ManyRuleShapes_ParseWithoutDiagnosticsAndRoundTrip()
    {
        var tree = Parser.ParseText(Shapes);

        tree.Diagnostics.Should().BeEmpty();
        tree.ToFullString().Should().Be(Shapes);
        tree.EffectiveVersion.Should().Be(RegoVersion.V2);
        var statements = tree.Root.ChildNodes().ToList();
        statements.Select(n => n.Kind).Take(3).Should().Equal(
            SyntaxKind.PackageDeclaration, SyntaxKind.ImportDeclaration, SyntaxKind.ImportDeclaration);
        statements.Skip(3).Should().OnlyContain(n => n.Kind == SyntaxKind.Rule).And.HaveCount(15);
        statements[3].ChildTokens().First().Kind.Should().Be(SyntaxKind.DefaultKeyword);
        statements[8].ChildNodes().Count(n => n.Kind == SyntaxKind.ElseClause).Should().Be(2);
        statements[7].DescendantNodesAndSelf().Should().Contain(n => n.Kind == SyntaxKind.RuleArguments);
        Kinds(tree).Should().Contain([
            SyntaxKind.SomeDeclaration, SyntaxKind.EveryExpression, SyntaxKind.TemplateString, SyntaxKind.ArrayComprehension,
            SyntaxKind.SetComprehension, SyntaxKind.ObjectComprehension, SyntaxKind.ObjectLiteral, SyntaxKind.SetLiteral,
            SyntaxKind.WithModifier, SyntaxKind.Call, SyntaxKind.UnaryExpression, SyntaxKind.LogicalAndExpression]);
    }

    [TestMethod]
    public void V2Precedence_OrBindsLooserThanAndWhichBindsLooserThanNot()
    {
        var tree = Parser.ParseText("package p\nallow if input.a or not input.b and input.c");

        tree.Diagnostics.Should().BeEmpty();
        var literal = tree.Root.DescendantNodesAndSelf().Single(n => n.Kind == SyntaxKind.Literal);
        var or = literal.ChildNodes().Single();
        or.Kind.Should().Be(SyntaxKind.LogicalOrExpression);
        var and = or.ChildNodes().Last();
        and.Kind.Should().Be(SyntaxKind.LogicalAndExpression);
        var negated = and.ChildNodes().First();
        negated.Kind.Should().Be(SyntaxKind.NotExpression);
        negated.ChildNodes().Single().ToString().Should().Be("input.b");
    }

    [TestMethod]
    public void ExplicitBodies_AreOperandsOfOrAndNot()
    {
        var tree = Parser.ParseText("allow if { x := input.n; x > 1 } or not { input.blocked }");

        tree.Diagnostics.Should().BeEmpty();
        var operands = tree.Root.DescendantNodesAndSelf().Single(n => n.Kind == SyntaxKind.LogicalOrExpression).ChildNodes().ToList();
        operands[0].Kind.Should().Be(SyntaxKind.BracedBody);
        operands[1].Kind.Should().Be(SyntaxKind.NotExpression);
        operands[1].ChildNodes().Single().Kind.Should().Be(SyntaxKind.BracedBody);
    }

    [TestMethod]
    public void UnterminatedBody_YieldsErrorNodeAndOneDiagnosticOnLine1()
    {
        SyntaxTree? tree = null;
        var parse = () => tree = Parser.ParseText("allow if {");

        parse.Should().NotThrow();
        tree!.Root.DescendantNodesAndSelf().Should().Contain(n => n.Kind == SyntaxKind.ErrorNode);
        var diagnostic = tree.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Code.Should().Be(DiagnosticCodes.ParseError);
        diagnostic.Message.Should().Be("unexpected eof token");
        diagnostic.Location!.Row.Should().Be(1);
        tree.ToFullString().Should().Be("allow if {");
    }

    [DataTestMethod]
    [DataRow("package p\nallow if {", 2, "unexpected eof token")]
    [DataRow("package p\nallow if input.a ==", 2, "unexpected eof token")]
    [DataRow("package p\nallow if input.a or", 2, "unexpected eof token")]
    [DataRow("package", 1, "expected path")]
    [DataRow("package p\nallow if { every x in input.xs { } }", 2, "found empty body")]
    [DataRow("package p\nallow if { a b }", 2, "unexpected identifier token: expected \\n or ; or }")]
    public void BrokenInput_YieldsTreeWithErrorNodeAndParseErrorAtRow(string source, int row, string message)
    {
        var tree = Parser.ParseText(source);

        tree.Root.DescendantNodesAndSelf().Should().Contain(n => n.Kind == SyntaxKind.ErrorNode);
        var first = tree.Diagnostics.Should().NotBeEmpty().And.Subject.First();
        first.Code.Should().Be(DiagnosticCodes.ParseError);
        first.Message.Should().Be(message);
        first.Location!.Row.Should().Be(row);
        tree.ToFullString().Should().Be(source);
    }

    [DataTestMethod]
    [DataRow("package p\nx := [1, 2", SyntaxKind.CloseBracketToken, "unexpected eof token: expected \",\" or \"]\"")]
    [DataRow("package p\nx := ((1)", SyntaxKind.CloseParenToken, "non-terminated expression")]
    public void UnclosedDelimiter_InsertsMissingCloserAndReportsParseError(string source, SyntaxKind closer, string message)
    {
        var tree = Parser.ParseText(source);

        var missing = tree.Root.DescendantTokens().Should().ContainSingle(t => t.IsMissing).Subject;
        missing.Kind.Should().Be(closer);
        missing.Span.Start.Should().Be(source.Length);
        var diagnostic = tree.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Code.Should().Be(DiagnosticCodes.ParseError);
        diagnostic.Message.Should().Be(message);
        diagnostic.Location!.Row.Should().Be(2);
        tree.ToFullString().Should().Be(source);
    }

    [DataTestMethod]
    [DataRow("x := [a | b, c]", SyntaxKind.ArrayLiteral)]
    [DataRow("x := {a | b, c}", SyntaxKind.SetLiteral)]
    [DataRow("x := {\"a\": a | b, \"b\": c}", SyntaxKind.ObjectLiteral)]
    [DataRow("x := [a | b]", SyntaxKind.ArrayComprehension)]
    [DataRow("x := {a | b}", SyntaxKind.SetComprehension)]
    [DataRow("x := {\"a\": a | b}", SyntaxKind.ObjectComprehension)]
    public void BarInCollection_IsAComprehensionUnlessItsBodyFailsAtAComma(string rule, SyntaxKind expected)
    {
        var source = $"package p\n{rule}\n";
        var tree = Parser.ParseText(source);

        tree.Diagnostics.Should().BeEmpty();
        var collections = new[]
        {
            SyntaxKind.ArrayLiteral, SyntaxKind.SetLiteral, SyntaxKind.ObjectLiteral,
            SyntaxKind.ArrayComprehension, SyntaxKind.SetComprehension, SyntaxKind.ObjectComprehension,
        };
        Kinds(tree).Where(collections.Contains).Should().Equal(expected);
        tree.ToFullString().Should().Be(source);
    }

    [DataTestMethod]
    [DataRow("import rego.v2\n", "or := 1", RegoVersion.V1, "or keyword cannot be used for rule name")]
    [DataRow("", "and := 1", RegoVersion.V2, "and keyword cannot be used for rule name")]
    [DataRow("", "if := 1", RegoVersion.V1, "if keyword cannot be used for rule name")]
    [DataRow("", "not if true", RegoVersion.V2, "not keyword cannot be used for rule name")]
    [DataRow("", "and := 1", RegoVersion.V1, null)]
    public void ReservedWords_DependOnBaseline(string header, string rule, RegoVersion baseline, string? message)
    {
        var source = $"package p\n{header}{rule}";
        var tree = Parser.Instance.Parse(SourceText.From(source), new ParserOptions(baseline));

        if (message is null)
        {
            tree.Diagnostics.Should().BeEmpty();
        }
        else
        {
            var diagnostic = tree.Diagnostics.Should().ContainSingle().Subject;
            diagnostic.Code.Should().Be(DiagnosticCodes.ParseError);
            diagnostic.Message.Should().Be(message);
            diagnostic.Span!.Value.Start.Should().Be(source.IndexOf(rule, StringComparison.Ordinal));
        }

        tree.ToFullString().Should().Be(source);
    }

    // rego_v1.go checkRegoV1Rule at both baselines: the PAR-014 shapes (goldens cli/parse-v1-*.json.stderr) fail at the
    // rule's start (3:1), and the rule still parses as before.
    [DataTestMethod]
    [DataRow("p { true }", RegoVersion.V1, "`if` keyword is required before rule body")]
    [DataRow("p { true }", RegoVersion.V2, "`if` keyword is required before rule body")]
    [DataRow("deny[msg] { msg := \"x\" }", RegoVersion.V1, "`if` keyword is required before rule body|`contains` keyword is required for partial set rules")]
    [DataRow("deny[msg] { msg := \"x\" }", RegoVersion.V2, "`if` keyword is required before rule body|`contains` keyword is required for partial set rules")]
    [DataRow("q[k] = v { k := \"a\"; v := 1 }", RegoVersion.V1, "`if` keyword is required before rule body")]
    [DataRow("q[k] = v { k := \"a\"; v := 1 }", RegoVersion.V2, "`if` keyword is required before rule body")]
    [DataRow("f(x) = 1 { x > 0 }", RegoVersion.V1, "`if` keyword is required before function body")]
    [DataRow("deny[msg]", RegoVersion.V1, "`contains` keyword is required for partial set rules")]
    [DataRow("p if { true }", RegoVersion.V1, "")]
    [DataRow("p if { true }", RegoVersion.V2, "")]
    [DataRow("deny contains msg if { msg := \"x\" }", RegoVersion.V1, "")]
    [DataRow("deny contains msg if { msg := \"x\" }", RegoVersion.V2, "")]
    [DataRow("q[k] := 1 if { k := \"a\" }", RegoVersion.V1, "")]
    [DataRow("p := 1 if { false } else := 2 { true }", RegoVersion.V1, "")]
    [DataRow("p := 1 if { false } { true }", RegoVersion.V1, "")]
    [DataRow("default p := false", RegoVersion.V1, "")]
    public void RuleWithoutV1Keywords_ReportsTheUpstreamParseErrors(string rule, RegoVersion baseline, string expected)
    {
        var source = $"package p\n\n{rule}\n";
        var tree = Parser.Instance.Parse(SourceText.From(source), new ParserOptions(baseline));

        tree.Diagnostics.Where(d => d.Code != DiagnosticCodes.ParseError || d.Severity != DiagnosticSeverity.Error).Should().BeEmpty();
        string.Join("|", tree.Diagnostics.Select(d => d.Message)).Should().Be(expected);
        tree.Diagnostics.Select(d => (d.Location!.Row, d.Location.Col)).Should().AllBeEquivalentTo((3, 1));
        tree.Diagnostics.Should().NotContain(d => !d.OmitsParserDetail);
        tree.ContainsErrors.Should().Be(expected.Length > 0);
        tree.ToFullString().Should().Be(source);
    }

    [TestMethod]
    public void RuleWithSyntaxErrors_GetsNoV1KeywordCheck()
    {
        var tree = Parser.ParseText("package p\n\np { x := }\n");

        tree.Diagnostics.Should().NotBeEmpty().And.NotContain(d => d.Message.Contains("keyword is required", StringComparison.Ordinal))
            .And.NotContain(d => d.OmitsParserDetail);
    }

    [DataTestMethod]
    [DataRow("import rego.v9", RegoVersion.V1, "rego.v9", "invalid import `rego.v9`, must be one of: `rego.v1`, `rego.v2`")]
    [DataRow("import rego.v2 as r", RegoVersion.V1, "r", "`rego` imports cannot be aliased")]
    [DataRow("import rego.v1 as r", RegoVersion.V2, "r", "`rego` imports cannot be aliased")]
    [DataRow("import future.stuff", RegoVersion.V1, "future.stuff", "invalid import, must be `future.keywords`")]
    [DataRow("import future.keywords.and as y", RegoVersion.V1, "y", "`future` imports cannot be aliased")]
    [DataRow("import future.keywords.foo", RegoVersion.V1, "future.keywords.foo", "unexpected keyword, must be one of [and contains every if in not or]")]
    [DataRow("import future.keywords.and", RegoVersion.V2, "future.keywords.and", "unexpected keyword, must be one of []")]
    [DataRow("import future.keywords.in", RegoVersion.V2, "future.keywords.in", "unexpected keyword, must be one of []")]
    [DataRow("import foo.bar", RegoVersion.V1, "foo.bar", "unexpected import path, must begin with one of: {data, future, input, rego}, got: foo (hint: if this is unexpected, try updating OPA)")]
    [DataRow("import data[7]", RegoVersion.V1, "7", "unexpected number token: expecting string")]
    [DataRow("import data[y]", RegoVersion.V2, "y", "unexpected var token: expecting string")]
    [DataRow("import input.a[true]", RegoVersion.V1, "true", "unexpected boolean token: expecting string")]
    [DataRow("import data.a[[\"b\"]]", RegoVersion.V1, "[\"b\"]", "unexpected array token: expecting string")]
    [DataRow("import rego[9]", RegoVersion.V1, "9", "unexpected number token: expecting string")]
    [DataRow("import rego[\"\\ud800\"]", RegoVersion.V1, "rego[\"\\ud800\"]", "invalid import `rego[\"\uFFFD\"]`, must be one of: `rego.v1`, `rego.v2`")]
    [DataRow("import future[\"\\udc00\"]", RegoVersion.V1, "future[\"\\udc00\"]", "invalid import, must be `future.keywords`")]
    [DataRow("import data[\"\\ud800\"]", RegoVersion.V1, null, null)]
    [DataRow("import rego[(\"v9\")]", RegoVersion.V1, "rego[(\"v9\")]", "invalid import `rego.v9`, must be one of: `rego.v1`, `rego.v2`")]
    [DataRow("import rego[(\"v2\")] as r", RegoVersion.V1, "r", "`rego` imports cannot be aliased")]
    [DataRow("import future.keywords[((\"foo\"))]", RegoVersion.V1, "future.keywords[((\"foo\"))]", "unexpected keyword, must be one of [and contains every if in not or]")]
    [DataRow("import future[(`stuff`)]", RegoVersion.V1, "future[(`stuff`)]", "invalid import, must be `future.keywords`")]
    [DataRow("import future.keywords[(\"in\")]", RegoVersion.V1, null, null)]
    [DataRow("import rego[(\"v1\")]", RegoVersion.V2, null, null)]
    [DataRow("import data[\"\\uZZZZ\"]", RegoVersion.V1, "\"\\uZZZZ\"", "illegal string literal: \"\\uZZZZ\"")]
    [DataRow("import rego[\"\\u00G1\"]", RegoVersion.V1, "\"\\u00G1\"", "illegal string literal: \"\\u00G1\"")]
    [DataRow("import input.a[\"b\\u12x4\"]", RegoVersion.V2, "\"b\\u12x4\"", "illegal string literal: \"b\\u12x4\"")]
    [DataRow("import data[\"\\udc00\"].b[`c`]", RegoVersion.V2, null, null)]
    [DataRow("import future.keywords[\"in\"]", RegoVersion.V1, null, null)]
    [DataRow("import future.keywords.in", RegoVersion.V1, null, null)]
    [DataRow("import future.keywords", RegoVersion.V2, null, null)]
    [DataRow("import rego.v1", RegoVersion.V2, null, null)]
    [DataRow("import data.x.y as z", RegoVersion.V2, null, null)]
    public void SpecialImports_AreValidated(string import, RegoVersion baseline, string? at, string? message)
    {
        var source = $"package p\n{import}\nx := 1\n";
        var tree = Parser.Instance.Parse(SourceText.From(source), new ParserOptions(baseline));

        if (message is null)
        {
            tree.Diagnostics.Should().BeEmpty();
        }
        else
        {
            var diagnostic = tree.Diagnostics.Should().ContainSingle().Subject;
            diagnostic.Code.Should().Be(DiagnosticCodes.ParseError);
            diagnostic.Message.Should().Be(message);
            diagnostic.Span.Should().Be(new TextSpan(source.LastIndexOf(at!, StringComparison.Ordinal), at!.Length));
        }

        tree.ToFullString().Should().Be(source);
    }

    [TestMethod]
    [DataRow("x := \"\\uZZZZ\"", "\"\\uZZZZ\"")]
    [DataRow("x := {\"a\\u00zz\": 1}", "\"a\\u00zz\"")]
    [DataRow("allow if input.a == \"\\u-123\"", "\"\\u-123\"")]
    public void MalformedUnicodeEscape_ReportsIllegalStringLiteral(string rule, string literal)
    {
        var source = $"package p\n{rule}\n";
        var tree = Parser.Instance.Parse(SourceText.From(source), new ParserOptions(RegoVersion.V1));

        var diagnostic = tree.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Code.Should().Be(DiagnosticCodes.ParseError);
        diagnostic.Message.Should().Be($"illegal string literal: {literal}");
        diagnostic.Span.Should().Be(new TextSpan(source.IndexOf(literal, StringComparison.Ordinal), literal.Length));
        tree.Root.ContainsErrors.Should().BeTrue();
        tree.ToFullString().Should().Be(source);
    }

    [TestMethod]
    public void FutureKeywordAnd_IsTheLogicalOperatorAtV1()
    {
        var tree = Parser.Instance.Parse(
            SourceText.From("package p\nimport future.keywords.and\np if input.a and input.b"), new ParserOptions(RegoVersion.V1));

        tree.Diagnostics.Should().BeEmpty();
        tree.EffectiveVersion.Should().Be(RegoVersion.V1);
        Kinds(tree).Should().Contain(SyntaxKind.LogicalAndExpression);
    }

    [DataTestMethod]
    [DataRow(RegoVersion.V1, "", RegoVersion.V1)]
    [DataRow(RegoVersion.V1, "import rego.v2\n", RegoVersion.V2)]
    [DataRow(RegoVersion.V1, "import rego[((\"v2\"))]\n", RegoVersion.V2)]
    [DataRow(RegoVersion.V2, "", RegoVersion.V2)]
    public void EffectiveVersion_IsV2AtV2BaselineOrWithRegoV2Import(RegoVersion baseline, string import, RegoVersion expected)
    {
        var tree = Parser.Instance.Parse(SourceText.From($"package p\n{import}x := 1\n"), new ParserOptions(baseline));

        tree.EffectiveVersion.Should().Be(expected);
        tree.Diagnostics.Should().BeEmpty();
    }

    [DataTestMethod]
    [DataRow("x := {0}1{1}")]
    [DataRow("allow if {0}input.a{1}")]
    public void NestingBeyondLimit_IsADiagnosticNotAStackOverflow(string template)
    {
        var source = "package p\n" + string.Format(template, new string('(', 1001), new string(')', 1001));

        var tree = Parser.ParseText(source);

        tree.Diagnostics.Should().ContainSingle().Which.Message.Should().Be("max parsing recursion depth exceeded");
        tree.ToFullString().Should().Be(source);
        Parser.ParseText("package p\nx := " + new string('(', 100) + "1" + new string(')', 100)).Diagnostics.Should().BeEmpty();
    }

    [TestMethod]
    public void EveryPrefixOfAModule_ParsesWithoutThrowingAndRoundTrips()
    {
        for (var length = 0; length <= Shapes.Length; length++)
        {
            var prefix = Shapes[..length];
            Parser.ParseText(prefix).ToFullString().Should().Be(prefix);
        }
    }

    [TestMethod]
    public void IncrementalReparse_ReusesRulesOutsideTheEdit()
    {
        const string source = "package p\n\nr1 := 1\n\nr2 if input.x\n\nr3 := \"old\"\n";
        var tree = Parser.ParseText(source);
        var before = tree.GreenRoot.Children;
        var at = source.IndexOf("\"old\"", StringComparison.Ordinal);

        var edited = tree.WithChanges(new TextChange(new TextSpan(at, 5), "[1, 2]"));

        edited.ToFullString().Should().Be(source.Replace("\"old\"", "[1, 2]", StringComparison.Ordinal));
        edited.Diagnostics.Should().BeEmpty();
        var after = edited.GreenRoot.Children;
        after[1].Should().BeSameAs(before[1]);
        after[2].Should().BeSameAs(before[2]);
        after[3].Should().NotBeSameAs(before[3]);
        after[3].ToFullString().Should().Contain("[1, 2]");
    }

    [TestMethod]
    public void IncrementalReparse_EqualsAFullParseForEveryEdit()
    {
        var tree = Parser.ParseText(Shapes);
        var reused = 0;
        for (var at = 0; at < Shapes.Length; at += 3)
        {
            foreach (var change in new[]
            {
                new TextChange(new TextSpan(at, 0), "x"),
                new TextChange(new TextSpan(at, 1), string.Empty),
                new TextChange(new TextSpan(at, 1), "{"),
                new TextChange(new TextSpan(at, 0), "\n"),
            })
            {
                var incremental = tree.WithChanges(change);
                var full = Parser.Instance.Parse(incremental.Source, tree.Options);

                Dump(incremental.GreenRoot).Should().Be(Dump(full.GreenRoot), $"edit {change} must parse as from scratch");
                incremental.Diagnostics.Select(d => (d.Message, d.Span)).Should().Equal(full.Diagnostics.Select(d => (d.Message, d.Span)));
                reused += incremental.GreenRoot.Children.Intersect(tree.GreenRoot.Children).Count();
            }
        }

        reused.Should().BePositive();
    }

    private static string Dump(GreenNode root)
    {
        var builder = new System.Text.StringBuilder();
        var stack = new Stack<(GreenNode Node, int Depth)>();
        stack.Push((root, 0));
        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();
            builder.Append(' ', depth).Append(node.Kind).Append(' ').Append(node.FullWidth);
            if (node is GreenToken token)
            {
                builder.Append(" '").Append(token.Text).Append('\'');
            }

            builder.AppendLine();
            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push((node.Children[i], depth + 1));
            }
        }

        return builder.ToString();
    }

    private static IEnumerable<SyntaxKind> Kinds(SyntaxTree tree) => tree.Root.DescendantNodesAndSelf().Select(n => n.Kind);
}
