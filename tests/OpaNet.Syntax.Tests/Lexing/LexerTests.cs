// -----------------------------------------------------------------------
// <copyright file="LexerTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Lexing;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

[TestClass]
public sealed class LexerTests
{
    [TestMethod]
    public void AndAssignment_IsKeywordAtV2_AndIdentifierAtV1()
    {
        Kinds(Lexer.Lex("and := 1", RegoVersion.V2))
            .Should().Equal(SyntaxKind.AndKeyword, SyntaxKind.ColonEqualsToken, SyntaxKind.NumberToken, SyntaxKind.EndOfFileToken);
        Kinds(Lexer.Lex("and := 1", RegoVersion.V1))
            .Should().Equal(SyntaxKind.IdentifierToken, SyntaxKind.ColonEqualsToken, SyntaxKind.NumberToken, SyntaxKind.EndOfFileToken);
    }

    [TestMethod]
    public void V1Keywords_IfContainsInEvery_AreKeywordsAtBothBaselines()
    {
        foreach (var baseline in new[] { RegoVersion.V1, RegoVersion.V2 })
        {
            Kinds(Lexer.Lex("if contains in every or", baseline)).Should().StartWith(
                [SyntaxKind.IfKeyword, SyntaxKind.ContainsKeyword, SyntaxKind.InKeyword, SyntaxKind.EveryKeyword]);
        }
    }

    [TestMethod]
    public void RegoV2Import_UpgradesV1ModuleFromTheTokenAfterThePath()
    {
        var result = Lexer.Lex("and\nimport rego.v2\nand or", RegoVersion.V1);

        Kinds(result).Should().Equal(
            SyntaxKind.IdentifierToken,
            SyntaxKind.ImportKeyword, SyntaxKind.IdentifierToken, SyntaxKind.DotToken, SyntaxKind.IdentifierToken,
            SyntaxKind.AndKeyword, SyntaxKind.OrKeyword, SyntaxKind.EndOfFileToken);
        result.Keywords.HasRegoV2Import.Should().BeTrue();
        result.Keywords.NotBodies.Should().BeTrue();
    }

    [TestMethod]
    public void FutureKeywordsImports_UpgradeOnlyTheNamedKeyword()
    {
        Kinds(Lexer.Lex("import future.keywords.and\nand or", RegoVersion.V1))[^3..]
            .Should().Equal(SyntaxKind.AndKeyword, SyntaxKind.IdentifierToken, SyntaxKind.EndOfFileToken);
        Kinds(Lexer.Lex("import future.keywords[\"or\"]\nand or", RegoVersion.V1))[^3..]
            .Should().Equal(SyntaxKind.IdentifierToken, SyntaxKind.OrKeyword, SyntaxKind.EndOfFileToken);

        var not = Lexer.Lex("import future.keywords.not\nand or", RegoVersion.V1);
        Kinds(not)[^3..].Should().Equal(SyntaxKind.IdentifierToken, SyntaxKind.IdentifierToken, SyntaxKind.EndOfFileToken);
        not.Keywords.NotBodies.Should().BeTrue();

        var all = Lexer.Lex("import future.keywords\nand or", RegoVersion.V1);
        Kinds(all)[^3..].Should().Equal(SyntaxKind.AndKeyword, SyntaxKind.OrKeyword, SyntaxKind.EndOfFileToken);
    }

    [TestMethod]
    public void AliasedOrUnrelatedImports_DoNotChangeKeywords()
    {
        Kinds(Lexer.Lex("import rego.v2 as x\nand", RegoVersion.V1))[^2]
            .Should().Be(SyntaxKind.IdentifierToken);
        Kinds(Lexer.Lex("import data.rego.v2\nand", RegoVersion.V1))[^2]
            .Should().Be(SyntaxKind.IdentifierToken);
    }

    [TestMethod]
    public void QuotedImportSegments_AreDecodedBeforeKeywordClassification()
    {
        Kinds(Lexer.Lex("import rego[\"v\\u0032\"]\nand", RegoVersion.V1))[^2]
            .Should().Be(SyntaxKind.AndKeyword);
        Kinds(Lexer.Lex("import future[\"key\\u0077ords\"].and\nand or", RegoVersion.V1))[^3..]
            .Should().Equal(SyntaxKind.AndKeyword, SyntaxKind.IdentifierToken, SyntaxKind.EndOfFileToken);
        Kinds(Lexer.Lex("import future.keywords[`or`]\nor", RegoVersion.V1))[^2]
            .Should().Be(SyntaxKind.OrKeyword);

        var escaped = Lexer.Lex("import rego[\"v\\u0032\"]\nand", RegoVersion.V1);
        escaped.Tokens[3].Text.Should().Be("\"v\\u0032\"", "token text stays the original source");
    }

    [TestMethod]
    public void QuotedImportSegments_ThatDecodeToOtherNamesOrAreMalformed_DoNotUpgrade()
    {
        Kinds(Lexer.Lex("import rego[\"v\\u0033\"]\nand", RegoVersion.V1))[^2]
            .Should().Be(SyntaxKind.IdentifierToken);
        Kinds(Lexer.Lex("import rego[\"v\\q2\"]\nand", RegoVersion.V1))[^2]
            .Should().Be(SyntaxKind.IdentifierToken);
    }

    [TestMethod]
    public void KeywordSet_RejectsV0Baseline()
    {
        var act = () => KeywordSet.ForBaseline((RegoVersion)0);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void Trivia_TrailingStopsAfterFirstNewline_RestIsLeadingOfNextToken()
    {
        var result = Lexer.Lex("a  # c\n\n  b");
        var a = result.Tokens[0];
        var b = result.Tokens[1];

        a.TrailingTrivia.Select(t => t.Kind).Should().Equal(
            SyntaxKind.WhitespaceTrivia, SyntaxKind.CommentTrivia, SyntaxKind.NewlineTrivia);
        a.TrailingTrivia[1].Text.Should().Be("# c");
        b.LeadingTrivia.Select(t => t.Kind).Should().Equal(SyntaxKind.NewlineTrivia, SyntaxKind.WhitespaceTrivia);
        b.HasLeadingNewline.Should().BeTrue();
        b.Span.Should().Be(new TextSpan(10, 1));
        result.ToFullString().Should().Be("a  # c\n\n  b");
    }

    [TestMethod]
    public void Operators_AndPunctuation_AreScannedGreedily()
    {
        Kinds(Lexer.Lex("[]{}(),:;. + - * / % & | = == := != < <= > >="))
            .Should().Equal(
                SyntaxKind.OpenBracketToken, SyntaxKind.CloseBracketToken, SyntaxKind.OpenBraceToken, SyntaxKind.CloseBraceToken,
                SyntaxKind.OpenParenToken, SyntaxKind.CloseParenToken, SyntaxKind.CommaToken, SyntaxKind.ColonToken,
                SyntaxKind.SemicolonToken, SyntaxKind.DotToken, SyntaxKind.PlusToken, SyntaxKind.MinusToken,
                SyntaxKind.AsteriskToken, SyntaxKind.SlashToken, SyntaxKind.PercentToken, SyntaxKind.AmpersandToken,
                SyntaxKind.BarToken, SyntaxKind.EqualsToken, SyntaxKind.EqualsEqualsToken, SyntaxKind.ColonEqualsToken,
                SyntaxKind.ExclamationEqualsToken, SyntaxKind.LessThanToken, SyntaxKind.LessThanEqualsToken,
                SyntaxKind.GreaterThanToken, SyntaxKind.GreaterThanEqualsToken, SyntaxKind.EndOfFileToken);
    }

    [TestMethod]
    public void NumbersAndStrings_ProduceSingleTokensWithExactText()
    {
        var result = Lexer.Lex("1.5e-3 0 \"a\\\"b\\u00e9\" `raw\nline`");

        result.Tokens.Take(4).Select(t => (t.Kind, t.Text)).Should().Equal(
            (SyntaxKind.NumberToken, "1.5e-3"),
            (SyntaxKind.NumberToken, "0"),
            (SyntaxKind.StringToken, "\"a\\\"b\\u00e9\""),
            (SyntaxKind.RawStringToken, "`raw\nline`"));
        result.Diagnostics.Should().BeEmpty();
    }

    [TestMethod]
    public void TemplateString_SplitsAtInterpolationsAndTracksNestedBraces()
    {
        var result = Lexer.Lex("$\"a{ {1} }b{x}c\" $`r{y}` $\"plain\"");

        result.Tokens.Select(t => (t.Kind, t.Text)).Should().Equal(
            (SyntaxKind.TemplateStringStartToken, "$\"a{"),
            (SyntaxKind.OpenBraceToken, "{"),
            (SyntaxKind.NumberToken, "1"),
            (SyntaxKind.CloseBraceToken, "}"),
            (SyntaxKind.TemplateStringMiddleToken, "}b{"),
            (SyntaxKind.IdentifierToken, "x"),
            (SyntaxKind.TemplateStringEndToken, "}c\""),
            (SyntaxKind.RawTemplateStringStartToken, "$`r{"),
            (SyntaxKind.IdentifierToken, "y"),
            (SyntaxKind.RawTemplateStringEndToken, "}`"),
            (SyntaxKind.TemplateStringToken, "$\"plain\""),
            (SyntaxKind.EndOfFileToken, string.Empty));
        result.Diagnostics.Should().BeEmpty();
    }

    [TestMethod]
    public void TemplateString_EscapedBraceDoesNotStartInterpolation()
    {
        var result = Lexer.Lex("$\"a\\{b\"");

        result.Tokens[0].Kind.Should().Be(SyntaxKind.TemplateStringToken);
        result.Diagnostics.Should().BeEmpty();
    }

    [DataTestMethod]
    [DataRow("\"abc", "non-terminated string")]
    [DataRow("\"a\\qb\"", "illegal escape sequence")]
    [DataRow("1.", "expected fraction")]
    [DataRow("1e", "expected exponent")]
    [DataRow("0a2b", "illegal number format")]
    [DataRow("!x", "illegal ! character")]
    [DataRow("$x", "illegal $ character")]
    [DataRow("a\u00a0b", "illegal non-breaking space character, use a regular space instead")]
    public void LexicalErrors_ReportOpaParseErrorMessages(string text, string message)
    {
        var result = Lexer.Lex(text);

        result.Diagnostics.Should().ContainSingle();
        result.Diagnostics[0].Code.Should().Be(DiagnosticCodes.ParseError);
        result.Diagnostics[0].Message.Should().Be(message);
        result.Diagnostics[0].Location!.Row.Should().Be(1);
        result.ToFullString().Should().Be(text, "lexing stays lossless on errors");
    }

    [TestMethod]
    public void ByteOrderMark_IsTriviaOnlyAtStart()
    {
        var result = Lexer.Lex("\uFEFFp \uFEFF");

        result.Tokens[0].LeadingTrivia.Should().ContainSingle().Which.Kind.Should().Be(SyntaxKind.ByteOrderMarkTrivia);
        result.Diagnostics.Should().ContainSingle().Which.Message.Should().Be("illegal byte-order mark");
        result.ToFullString().Should().Be("\uFEFFp \uFEFF");
    }

    [TestMethod]
    public void DiagnosticLocation_UsesCodePointColumns()
    {
        // opa 1.23.0 reports `illegal ! character` at col 12: the scanner counts runes, so `é` is one column.
        var result = Lexer.Lex("x := \"\u00e9\" + !");

        result.Diagnostics.Should().ContainSingle().Which.Location!.Col.Should().Be(12);
    }

    private static SyntaxKind[] Kinds(LexerResult result) => result.Tokens.Select(t => t.Kind).ToArray();
}
