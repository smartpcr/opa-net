// -----------------------------------------------------------------------
// <copyright file="LogicOperatorsSpikeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Tree;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

/// <summary>
/// Stage 2.2 spike (merged as tests only): a throwaway recursive-descent grammar for the <c>logic_operators</c>
/// shapes (<c>or</c>, <c>and</c>, <c>not</c>, parentheses and explicit <c>{ ... }</c> operand bodies) built on the
/// real green/red types, to validate the tree design before the full parser lands. Precedence follows C-4,
/// tightest first: operand, <c>not</c>, <c>and</c>, <c>or</c>.
/// </summary>
[TestClass]
public sealed class LogicOperatorsSpikeTests
{
    [TestMethod]
    public void NotOfParenthesizedOr_NegatesTheWholeGroup()
    {
        var tree = SpikeParser.Parse("not (a or b)");

        var not = Single(tree);
        not.Kind.Should().Be(SyntaxKind.NotExpression);
        var group = not.ChildNodes().Single();
        group.Kind.Should().Be(SyntaxKind.ParenthesizedExpression);
        group.ChildNodes().Single().Kind.Should().Be(SyntaxKind.LogicalOrExpression);
        tree.Diagnostics.Should().BeEmpty();
    }

    [TestMethod]
    public void OrNotAnd_BindsNotTightestThenAndThenOr()
    {
        var tree = SpikeParser.Parse("a or not b and c");

        var or = Single(tree);
        or.Kind.Should().Be(SyntaxKind.LogicalOrExpression);
        var operands = or.ChildNodes().ToList();
        operands[0].ToString().Should().Be("a");
        operands[1].Kind.Should().Be(SyntaxKind.LogicalAndExpression);
        operands[1].ChildNodes().First().Kind.Should().Be(SyntaxKind.NotExpression);
        operands[1].ChildNodes().First().ToString().Should().Be("not b");
    }

    [TestMethod]
    public void BracedBodies_AreOperandsOfOrAndNot()
    {
        var tree = SpikeParser.Parse("{ a; b } or not {\n  c\n  d\n}");

        var or = Single(tree);
        or.Kind.Should().Be(SyntaxKind.LogicalOrExpression);
        var operands = or.ChildNodes().ToList();
        operands[0].Kind.Should().Be(SyntaxKind.BracedBody);
        operands[1].Kind.Should().Be(SyntaxKind.NotExpression);
        var negated = operands[1].ChildNodes().Single();
        negated.Kind.Should().Be(SyntaxKind.BracedBody);
        negated.DescendantNodesAndSelf().Count(n => n.Kind == SyntaxKind.Variable).Should().Be(2);
    }

    [DataTestMethod]
    [DataRow("not (a or b)")]
    [DataRow("a or b and c # trailing comment\n")]
    [DataRow("\uFEFF  {\r\n  a\r\n  not b\r\n} or ( c and { d } )\n\n")]
    [DataRow("{ a or")]
    [DataRow(") a")]
    [DataRow("")]
    [DataRow("{ ) }")]
    [DataRow("{ ) ] a }")]
    public void EveryInput_RoundTripsByteForByte(string text)
    {
        var tree = SpikeParser.Parse(text);

        tree.ToFullString().Should().Be(text);
        string.Concat(tree.Root.DescendantTokens().Select(t => t.ToFullString())).Should().Be(text);
    }

    [TestMethod]
    public void UnterminatedBody_InsertsMissingBraceAndReportsOneErrorOnLine1()
    {
        var tree = SpikeParser.Parse("{ a or");

        var close = tree.Root.DescendantTokens().Single(t => t.Kind == SyntaxKind.CloseBraceToken);
        close.IsMissing.Should().BeTrue();
        close.Span.Should().Be(new TextSpan(6, 0));
        tree.ContainsErrors.Should().BeTrue();
        tree.Diagnostics.Should().ContainSingle()
            .Which.Location!.Row.Should().Be(1);
    }

    [TestMethod]
    public void StrayToken_IsWrappedInErrorNodeWithAbsoluteDiagnostic()
    {
        var tree = SpikeParser.Parse("a\n  ) b");

        var error = tree.Root.DescendantNodesAndSelf().Single(n => n.Kind == SyntaxKind.ErrorNode);
        error.ToString().Should().Be(")");
        var diagnostic = tree.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Code.Should().Be(DiagnosticCodes.ParseError);
        diagnostic.Span.Should().Be(new TextSpan(4, 1));
        diagnostic.Location!.Row.Should().Be(2);
        diagnostic.Location.Col.Should().Be(3);
    }

    [TestMethod]
    public void RedTokens_HaveAbsolutePositionsAndParents()
    {
        var tree = SpikeParser.Parse("a or\n  (b)");

        var b = tree.Root.DescendantTokens().Single(t => t.Text == "b");
        b.Span.Should().Be(new TextSpan(8, 1));
        b.Location.Row.Should().Be(2);
        b.Location.Col.Should().Be(4);
        b.Parent!.Ancestors().Select(n => n.Kind).Should().Equal(
            SyntaxKind.ParenthesizedExpression, SyntaxKind.LogicalOrExpression, SyntaxKind.Query);
        tree.Root.FindToken(8).Should().BeSameAs(b);
    }

    [TestMethod]
    public void GreenOperands_AreSharedWhenSpliced()
    {
        var first = SpikeParser.Parse("{ a } or b");
        var left = first.GreenRoot.Children[0].Children[0];

        var spliced = new GreenNode(SyntaxKind.Query, [left, first.GreenRoot.Children[1]]);
        var second = new SyntaxTree(SourceText.From("{ a } "), spliced, RegoVersion.V2);

        second.Root.ChildNodes().Single().Green.Should().BeSameAs(left);
        second.ToFullString().Should().Be("{ a } ");
    }

    private static SyntaxNode Single(SyntaxTree tree) => tree.Root.ChildNodes().Single();

    /// <summary>The throwaway spike grammar; the real parser replaces it.</summary>
    private sealed class SpikeParser
    {
        private readonly IReadOnlyList<LexerToken> tokens;
        private int index;
        private int lastErrorIndex = -1;

        private SpikeParser(IReadOnlyList<LexerToken> tokens) => this.tokens = tokens;

        private SyntaxKind Current => this.tokens[this.index].Kind;

        public static SyntaxTree Parse(string text)
        {
            var source = SourceText.From(text);
            var parser = new SpikeParser(Lexer.Lex(source, RegoVersion.V2).Tokens);
            var children = new List<GreenNode>();
            while (parser.Current != SyntaxKind.EndOfFileToken)
            {
                if (StartsOperand(parser.Current))
                {
                    children.Add(parser.ParseOr());
                }
                else
                {
                    children.Add(parser.Skip());
                }
            }

            children.Add(parser.Take());
            return new SyntaxTree(source, new GreenNode(SyntaxKind.Query, children), RegoVersion.V2);
        }

        private static bool StartsOperand(SyntaxKind kind) =>
            kind is SyntaxKind.IdentifierToken or SyntaxKind.NotKeyword or SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenToken;

        private GreenNode ParseOr() => this.ParseInfix(SyntaxKind.OrKeyword, SyntaxKind.LogicalOrExpression, this.ParseAnd);

        private GreenNode ParseAnd() => this.ParseInfix(SyntaxKind.AndKeyword, SyntaxKind.LogicalAndExpression, this.ParseNot);

        private GreenNode ParseInfix(SyntaxKind op, SyntaxKind kind, Func<GreenNode> operand)
        {
            var left = operand();
            while (this.Current == op)
            {
                left = new GreenNode(kind, [left, this.Take(), operand()]);
            }

            return left;
        }

        private GreenNode ParseNot() =>
            this.Current == SyntaxKind.NotKeyword
                ? new GreenNode(SyntaxKind.NotExpression, [this.Take(), this.ParseOperand()])
                : this.ParseOperand();

        private GreenNode ParseOperand()
        {
            switch (this.Current)
            {
                case SyntaxKind.OpenBraceToken:
                    var body = new List<GreenNode> { this.Take() };
                    while (this.Current is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                    {
                        // Every iteration consumes a token: a token that cannot start an operand is skipped.
                        body.Add(this.Current switch
                        {
                            SyntaxKind.SemicolonToken => this.Take(),
                            _ when StartsOperand(this.Current) => this.ParseOr(),
                            _ => this.Skip(),
                        });
                    }

                    body.Add(this.Expect(SyntaxKind.CloseBraceToken));
                    return new GreenNode(SyntaxKind.BracedBody, body);
                case SyntaxKind.OpenParenToken:
                    return new GreenNode(
                        SyntaxKind.ParenthesizedExpression,
                        [this.Take(), this.ParseOr(), this.Expect(SyntaxKind.CloseParenToken)]);
                default:
                    return new GreenNode(SyntaxKind.Variable, [this.Expect(SyntaxKind.IdentifierToken)]);
            }
        }

        // One diagnostic per position: a cascade of missing tokens at the same place reports only the first.
        private GreenToken Expect(SyntaxKind kind)
        {
            if (this.Current == kind)
            {
                return this.Take();
            }

            if (this.lastErrorIndex == this.index)
            {
                return GreenToken.Missing(kind);
            }

            this.lastErrorIndex = this.index;
            return GreenToken.Missing(kind, [GreenDiagnostic.ParseError($"expected {kind}", 0)]);
        }

        private GreenNode Skip()
        {
            var token = this.tokens[this.index];
            var leading = token.Span.Start - token.FullSpan.Start;
            this.lastErrorIndex = this.index;
            return new GreenNode(
                SyntaxKind.ErrorNode,
                [this.Take()],
                [GreenDiagnostic.ParseError("unexpected token", leading, token.Span.Length)]);
        }

        private GreenToken Take() => GreenToken.FromLexer(this.tokens[this.index++]);
    }
}
