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
