// -----------------------------------------------------------------------
// <copyright file="FormatterTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Formatting;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

/// <summary>Stage 2.4 formatter scenarios: range formatting (LSP, BlockEditPlanner), v2 layout and error handling.</summary>
[TestClass]
public sealed class FormatterTests
{
    private const string Rule1 = "a   :=   1";
    private const string Rule2 = "b if {\n  input.x   ==   1\n  input.y\n}";
    private const string Rule3 = "c   :=   [1,2]";
    private const string Module = "package p\n\n" + Rule1 + "\n\n" + Rule2 + "\n\n" + Rule3 + "\n";

    [TestMethod]
    public void FormatRange_OverRule2_ReplacesOnlyRule2AndPreservesThePrefixAndSuffixBytes()
    {
        var tree = Parse(Module);
        var start = Module.IndexOf(Rule2, StringComparison.Ordinal);
        var span = new TextSpan(start, Rule2.Length);

        var changes = Formatter.FormatRange(tree, span);

        changes.Should().ContainSingle();
        span.Contains(changes[0].Span).Should().BeTrue();
        var result = tree.Source.WithChanges(changes).Text;
        var suffixLength = Module.Length - span.End;
        result[..span.Start].Should().Be(Module[..span.Start]);
        result[^suffixLength..].Should().Be(Module[^suffixLength..]);
        result.Should().Be(Module.Replace(Rule2, "b if {\n\tinput.x == 1\n\tinput.y\n}", StringComparison.Ordinal));
    }

    [TestMethod]
    public void FormatRange_WholeRuleWithAnInnerComment_KeepsTheComment()
    {
        const string Source = "package p\n\np if { input.a # keep me\n}\n";
        var tree = Parse(Source);
        var start = Source.IndexOf("p if", StringComparison.Ordinal);
        var span = TextSpan.FromBounds(start, Source.Length - 1);

        var result = tree.Source.WithChanges(Formatter.FormatRange(tree, span)).Text;

        result.Should().Contain("# keep me");
        result.Should().Be(Formatter.Format(tree));
    }

    [TestMethod]
    public void FormatRange_ExpressionWhileAnUnrelatedRuleNormalizes_StillFormatsTheExpression()
    {
        const string Source = "package p\n\np if { true }\n\nq if {\n input.x   ==  1\n}\n";
        const string Expression = "input.x   ==  1";
        var tree = Parse(Source);
        var span = new TextSpan(Source.IndexOf(Expression, StringComparison.Ordinal), Expression.Length);

        var result = tree.Source.WithChanges(Formatter.FormatRange(tree, span)).Text;

        result.Should().Be(Source.Replace(Expression, "input.x == 1", StringComparison.Ordinal));
    }

    [TestMethod]
    public void FormatRange_LogicalOperand_FormatsOnlyTheOperand()
    {
        const string Source = "package p\n\np if {\n  input.a   ==   1 or input.b\n}\n";
        const string Operand = "input.a   ==   1";
        var tree = Parser.ParseText(Source);
        var span = new TextSpan(Source.IndexOf(Operand, StringComparison.Ordinal), Operand.Length);

        var changes = Formatter.FormatRange(tree, span);

        changes.Should().ContainSingle().Which.Span.Should().Be(span);
        var result = tree.Source.WithChanges(changes).Text;
        result[..span.Start].Should().Be(Source[..span.Start]);
        result[^(Source.Length - span.End)..].Should().Be(Source[span.End..]);
        result.Should().Be(Source.Replace(Operand, "input.a == 1", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow(RegoVersion.V1)]
    [DataRow(RegoVersion.V2)]
    public void FormatRange_RuleTwoWhoseNeighbourLayoutShifts_StillFormatsOnlyThatRule(RegoVersion baseline)
    {
        const string Source = "package p\n\na := 0\np if { input.a\n}\nq := 2\n";
        const string Rule = "p if { input.a\n}";
        var tree = Parser.ParseText(Source, new ParserOptions(baseline));
        var span = new TextSpan(Source.IndexOf(Rule, StringComparison.Ordinal), Rule.Length);

        var changes = Formatter.FormatRange(tree, span);

        changes.Should().ContainSingle().Which.Span.Should().Be(span);
        var result = tree.Source.WithChanges(changes).Text;
        result.Should().Be("package p\n\na := 0\np if input.a\nq := 2\n");
        Parser.ParseText(result, new ParserOptions(baseline)).ContainsErrors.Should().BeFalse();
    }

    [TestMethod]
    public void FormatRange_GroupedOperand_NeverChangesTheMeaning()
    {
        const string Source = "package p\n\np if {\n  (input.a   or input.b) and input.c\n}\n";
        const string Group = "(input.a   or input.b)";
        var tree = Parser.ParseText(Source);
        var span = new TextSpan(Source.IndexOf(Group, StringComparison.Ordinal), Group.Length);

        var result = tree.Source.WithChanges(Formatter.FormatRange(tree, span)).Text;

        result.Should().Be(Source.Replace(Group, "(input.a or input.b)", StringComparison.Ordinal));
        Formatter.Format(Parser.ParseText(result)).Should().Be(Formatter.Format(tree));
    }

    [TestMethod]
    public void FormatRange_SpanCoveringNoWholeRule_ChangesNothing()
    {
        var tree = Parse(Module);
        var start = Module.IndexOf(Rule2, StringComparison.Ordinal) + 2;

        Formatter.FormatRange(tree, new TextSpan(start, 5)).Should().BeEmpty();
    }

    [TestMethod]
    public void FormatRange_OverAlreadyFormattedModule_ChangesNothing()
    {
        var formatted = Formatter.Format(Parse(Module));
        var tree = Parse(formatted);

        Formatter.FormatRange(tree, new TextSpan(0, formatted.Length)).Should().BeEmpty();
    }

    [TestMethod]
    public void FormatRange_OverOneExpressionInsideARule_FormatsOnlyThatExpression()
    {
        var tree = Parse(Module);
        const string Expression = "input.x   ==   1";
        var span = new TextSpan(Module.IndexOf(Expression, StringComparison.Ordinal), Expression.Length);

        var changes = Formatter.FormatRange(tree, span);

        changes.Should().ContainSingle();
        span.Contains(changes[0].Span).Should().BeTrue();
        var result = tree.Source.WithChanges(changes).Text;
        result[..span.Start].Should().Be(Module[..span.Start]);
        result[^(Module.Length - span.End)..].Should().Be(Module[span.End..]);
        result.Should().Be(Module.Replace(Expression, "input.x == 1", StringComparison.Ordinal));
    }

    [TestMethod]
    public void FormatRange_MultiLineExpression_KeepsTheOriginalIndentationAndRawStringBytes()
    {
        const string Source = "package p\n\nb if {\n    x := [1,\n2]\n    y := `a\n\tb`\n}\n";
        var tree = Parse(Source);
        var start = Source.IndexOf("x :=", StringComparison.Ordinal);
        var end = Source.IndexOf('`', StringComparison.Ordinal) + "`a\n\tb`".Length;

        var result = tree.Source.WithChanges(Formatter.FormatRange(tree, TextSpan.FromBounds(start, end))).Text;

        result.Should().Be("package p\n\nb if {\n    x := [\n    \t1,\n    \t2,\n    ]\n    y := `a\n\tb`\n}\n");
        Parse(result).ContainsErrors.Should().BeFalse();
    }

    [TestMethod]
    public void FormatRange_V2BaselineRule_FormatsTheRule()
    {
        const string Source = "package p\n\np if {   not   input.a }\n";
        var tree = Parser.ParseText(Source);
        var start = Source.IndexOf("p if", StringComparison.Ordinal);

        var result = tree.Source.WithChanges(Formatter.FormatRange(tree, new TextSpan(start, Source.Length - 1 - start))).Text;

        result.Should().Be("package p\n\np if not input.a\n");
    }

    [TestMethod]
    [DataRow("package p\n\np if { not input.a }\n", "p if not input.a\n")]
    [DataRow("package p\n\np if { input.a   or   input.b }\n", "p if input.a or input.b\n")]
    [DataRow("package p\n\np if { input.a; not { input.b; input.c } }\n", "\tnot { input.b; input.c }\n")]
    public void Format_DefaultV2Baseline_AddsNoFutureImportsAndReparses(string source, string expected)
    {
        var formatted = Formatter.Format(Parser.ParseText(source));

        formatted.Should().Contain(expected).And.NotContain("import");
        var reparsed = Parser.ParseText(formatted);
        reparsed.ContainsErrors.Should().BeFalse(formatted);
        Formatter.Format(reparsed).Should().Be(formatted);
    }

    [TestMethod]
    [DataRow("p := {1e-29, 2e-29}", "p := {1e-29, 2e-29}")]
    [DataRow("p := {1e-29: 1, 2e-29: 2}", "p := {1e-29: 1, 2e-29: 2}")]
    [DataRow("p := {1, 1.00000000000000000000000000001}", "p := {1, 1.00000000000000000000000000001}")]
    [DataRow("p := {123456789012345678901234567890, 123456789012345678901234567891}", "p := {123456789012345678901234567890, 123456789012345678901234567891}")]
    [DataRow("p := {1e400, 10e399, 1000e397}", "p := {1e400}")]
    [DataRow("p := {3.5, 35e-1, 3.50}", "p := {3.5}")]
    public void Format_SetAndObjectLiterals_DeduplicateNumbersByExactValue(string rule, string expected)
    {
        Formatter.Format(Parse("package p\n\n" + rule + "\n")).Should().Be("package p\n\n" + expected + "\n");
    }

    [TestMethod]
    public void Format_TreeWithErrors_ReturnsTheSourceUnchanged()
    {
        const string Broken = "package p\n\na   :=   \n";

        Formatter.Format(Parse(Broken)).Should().Be(Broken);
    }

    [TestMethod]
    public void Format_V2LogicalChainsAndNotBodies_UsesTheV2Layout()
    {
        const string Source = "package p\nimport rego.v2\nq if {\n  input.a   or   input.b\n  not   {input.c; input.d}\n  not {\n  input.e\n    input.f }\n}\n";

        var formatted = Formatter.Format(Parse(Source));

        formatted.Should().Contain("\tinput.a or input.b\n");
        formatted.Should().Contain("\tnot { input.c; input.d }\n");
        formatted.Should().Contain("\tnot {\n\t\tinput.e\n\t\tinput.f\n\t}\n");
        Formatter.Format(Parse(formatted)).Should().Be(formatted);
    }

    private static SyntaxTree Parse(string text) => Parser.ParseText(text, new ParserOptions(RegoVersion.V1));
}
