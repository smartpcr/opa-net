// -----------------------------------------------------------------------
// <copyright file="SyntaxTreeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Tree;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

[TestClass]
public sealed class SyntaxTreeTests
{
    [TestMethod]
    public void GreenToken_WidthsCoverTextAndTrivia()
    {
        var token = Token(SyntaxKind.IdentifierToken, "abc", leading: "  ", trailing: " # c\n");

        token.FullWidth.Should().Be(10);
        token.Width.Should().Be(3);
        token.LeadingTriviaWidth.Should().Be(2);
        token.TrailingTriviaWidth.Should().Be(5);
        token.ToFullString().Should().Be("  abc # c\n");
        token.ContainsErrors.Should().BeFalse();
    }

    [TestMethod]
    public void GreenNode_WidthExcludesOuterTriviaOnly()
    {
        var node = new GreenNode(SyntaxKind.Query, [
            Token(SyntaxKind.IdentifierToken, "a", leading: "\t", trailing: " "),
            GreenToken.Missing(SyntaxKind.OrKeyword),
            Token(SyntaxKind.IdentifierToken, "b", trailing: "\n"),
        ]);

        node.FullWidth.Should().Be(5);
        node.Width.Should().Be(3);
        node.FirstToken()!.Text.Should().Be("a");
        node.LastToken()!.Text.Should().Be("b");
        node.DescendantTokens().Should().HaveCount(3);
    }

    [TestMethod]
    public void MissingToken_IsEmptyAndMarksAncestorsAsErroneous()
    {
        var missing = GreenToken.Missing(SyntaxKind.CloseBraceToken);
        var node = new GreenNode(SyntaxKind.BracedBody, [Token(SyntaxKind.OpenBraceToken, "{"), missing]);

        missing.FullWidth.Should().Be(0);
        missing.IsMissing.Should().BeTrue();
        node.ContainsErrors.Should().BeTrue();
        new GreenNode(SyntaxKind.Query, [node]).ContainsErrors.Should().BeTrue();
    }

    [TestMethod]
    public void TreeStorage_CannotBeMutatedThroughExposedLists()
    {
        var a = Token(SyntaxKind.IdentifierToken, "a", leading: " ");
        var node = new GreenNode(SyntaxKind.Query, [a], [GreenDiagnostic.ParseError("e", 0)]);
        var tree = new SyntaxTree(SourceText.From(" a"), node, RegoVersion.V2);
        var replacement = Token(SyntaxKind.IdentifierToken, "zzz");

        node.Children.Should().NotBeAssignableTo<GreenNode[]>();
        node.Diagnostics.Should().NotBeAssignableTo<GreenDiagnostic[]>();
        a.LeadingTrivia.Should().NotBeAssignableTo<GreenTrivia[]>();
        tree.Root.ChildNodesAndTokens.Should().NotBeAssignableTo<SyntaxElement[]>();
        ((Action)(() => ((IList<GreenNode>)node.Children)[0] = replacement)).Should().Throw<NotSupportedException>();
        ((Action)(() => ((IList<GreenTrivia>)a.LeadingTrivia)[0] = new GreenTrivia(SyntaxKind.WhitespaceTrivia, "    ")))
            .Should().Throw<NotSupportedException>();
        ((Action)(() => ((IList<SyntaxElement>)tree.Root.ChildNodesAndTokens)[0] = null!)).Should().Throw<NotSupportedException>();
        var redToken = tree.Root.DescendantTokens().First();
        redToken.LeadingTrivia.Should().NotBeAssignableTo<SyntaxTrivia[]>();
        redToken.TrailingTrivia.Should().NotBeAssignableTo<SyntaxTrivia[]>();
        ((Action)(() => ((IList<SyntaxTrivia>)redToken.LeadingTrivia).Clear())).Should().Throw<NotSupportedException>();
        tree.Diagnostics.Should().NotBeAssignableTo<List<Diagnostic>>().And.NotBeAssignableTo<Diagnostic[]>();
        ((Action)(() => ((IList<Diagnostic>)tree.Diagnostics).Clear())).Should().Throw<NotSupportedException>();
        tree.Diagnostics.Should().ContainSingle();
        redToken.LeadingTrivia.Should().ContainSingle();
        node.ToFullString().Should().Be(" a");
        node.FullWidth.Should().Be(2);
    }

    [TestMethod]
    public void Constructors_RejectKindsOfTheOtherLayer()
    {
        FluentActions.Invoking(() => new GreenNode(SyntaxKind.IdentifierToken, []))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new GreenToken(SyntaxKind.Rule, "x"))
            .Should().Throw<ArgumentException>();
    }

    [TestMethod]
    public void SyntaxTree_RejectsRootThatDoesNotCoverTheSource()
    {
        var root = new GreenNode(SyntaxKind.Module, [Token(SyntaxKind.IdentifierToken, "a")]);

        FluentActions.Invoking(() => new SyntaxTree(SourceText.From("ab"), root, RegoVersion.V2))
            .Should().Throw<ArgumentException>();
    }

    [TestMethod]
    public void Diagnostics_AreRebasedFromRelativeOffsetsToAbsoluteLocationsInOrder()
    {
        // "x\n" + "  y z" : diagnostic on node "y z" at relative offset 2 (y) and on token z at offset 1 (z).
        var z = Token(SyntaxKind.IdentifierToken, "z", leading: " ", diagnostics: [GreenDiagnostic.ParseError("bad z", 1, 1)]);
        var inner = new GreenNode(
            SyntaxKind.Query,
            [Token(SyntaxKind.IdentifierToken, "y", leading: "  "), z],
            [GreenDiagnostic.ParseError("bad y", 2, 1)]);
        var root = new GreenNode(SyntaxKind.Module, [Token(SyntaxKind.IdentifierToken, "x", trailing: "\n"), inner]);

        var tree = new SyntaxTree(SourceText.From("x\n  y z"), root, RegoVersion.V2);

        tree.Diagnostics.Select(d => (d.Message, d.Span, d.Location!.Row, d.Location.Col)).Should().Equal(
            ("bad y", new TextSpan(4, 1), 2, 3),
            ("bad z", new TextSpan(6, 1), 2, 5));
    }

    [TestMethod]
    public void FromLexer_RebasesLexicalDiagnosticsAndKeepsTrivia()
    {
        var lexed = Lexer.Lex("x \"abc").Tokens;
        var tokens = lexed.Select(GreenToken.FromLexer).ToList();
        var root = new GreenNode(SyntaxKind.Module, tokens);

        var tree = new SyntaxTree(SourceText.From("x \"abc"), root, RegoVersion.V2);

        tree.ToFullString().Should().Be("x \"abc");
        tree.Diagnostics.Select(d => d.Span).Should().Equal(lexed.SelectMany(t => t.Diagnostics).Select(d => d.Span));
    }

    [TestMethod]
    public void RedRoot_IsCachedAndChildrenAreStable()
    {
        var root = new GreenNode(SyntaxKind.Module, [new GreenNode(SyntaxKind.Variable, [Token(SyntaxKind.IdentifierToken, "a")])]);
        var tree = new SyntaxTree(SourceText.From("a"), root, RegoVersion.V1);

        tree.Root.Should().BeSameAs(tree.Root);
        tree.Root.ChildNodesAndTokens[0].Should().BeSameAs(tree.Root.ChildNodesAndTokens[0]);
        tree.Root.ChildNodes().Single().Parent.Should().BeSameAs(tree.Root);
        tree.EffectiveVersion.Should().Be(RegoVersion.V1);
        tree.Options.Should().Be(ParserOptions.Default);
    }

    [TestMethod]
    public void DeepTree_TraversalsDoNotRecurse()
    {
        const int depth = 100_000;
        GreenNode node = new GreenNode(SyntaxKind.Variable, [Token(SyntaxKind.IdentifierToken, "x")]);
        for (var i = 0; i < depth; i++)
        {
            node = new GreenNode(
                SyntaxKind.ParenthesizedExpression,
                [Token(SyntaxKind.OpenParenToken, "("), node, Token(SyntaxKind.CloseParenToken, ")")]);
        }

        var text = new string('(', depth) + "x" + new string(')', depth);
        var tree = new SyntaxTree(SourceText.From(text), new GreenNode(SyntaxKind.Module, [node]), RegoVersion.V2);

        tree.ToFullString().Should().Be(text);
        tree.Diagnostics.Should().BeEmpty();
        tree.Root.DescendantTokens().Count().Should().Be((2 * depth) + 1);
        tree.Root.FindToken(depth)!.Text.Should().Be("x");
    }

    [TestMethod]
    public void ParserOptions_DefaultsMatchTechSpec()
    {
        var options = new ParserOptions();

        options.Baseline.Should().Be(RegoVersion.V2);
        options.ProcessAnnotations.Should().BeTrue();
        options.Features.Should().BeNull();
        options.MaxNestingDepth.Should().Be(1000);
    }

    private static GreenToken Token(
        SyntaxKind kind,
        string text,
        string leading = "",
        string trailing = "",
        GreenDiagnostic[]? diagnostics = null) =>
        new(kind, text, Trivia(leading), Trivia(trailing), diagnostics);

    private static GreenTrivia[] Trivia(string text) =>
        text.Length == 0 ? [] : [new GreenTrivia(text.EndsWith('\n') ? SyntaxKind.NewlineTrivia : SyntaxKind.WhitespaceTrivia, text)];
}
