// -----------------------------------------------------------------------
// <copyright file="SyntaxFacts.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>Classification helpers and fixed texts for <see cref="SyntaxKind"/>.</summary>
public static class SyntaxFacts
{
    /// <summary>Returns whether <paramref name="kind"/> is a trivia kind.</summary>
    public static bool IsTrivia(SyntaxKind kind) => kind is >= SyntaxKind.WhitespaceTrivia and < SyntaxKind.BadToken;

    /// <summary>Returns whether <paramref name="kind"/> is a token kind, keywords included.</summary>
    public static bool IsToken(SyntaxKind kind) => kind is >= SyntaxKind.BadToken and < SyntaxKind.Module;

    /// <summary>Returns whether <paramref name="kind"/> is a keyword kind.</summary>
    public static bool IsKeyword(SyntaxKind kind) => kind is >= SyntaxKind.PackageKeyword and < SyntaxKind.Module;

    /// <summary>Returns whether <paramref name="kind"/> is a node kind, <see cref="SyntaxKind.ErrorNode"/> included.</summary>
    public static bool IsNode(SyntaxKind kind) => kind >= SyntaxKind.Module;

    /// <summary>Returns whether <paramref name="kind"/> is one of the eight template-string token kinds.</summary>
    public static bool IsTemplateStringToken(SyntaxKind kind) =>
        kind is >= SyntaxKind.TemplateStringToken and <= SyntaxKind.RawTemplateStringEndToken;

    /// <summary>
    /// Returns the keyword kind spelled <paramref name="text"/> in <b>some</b> Rego version, or
    /// <see cref="SyntaxKind.None"/>. Whether it is a keyword in a given module is decided by <see cref="KeywordSet"/>.
    /// </summary>
    public static SyntaxKind GetKeywordKind(ReadOnlySpan<char> text) => text switch
    {
        "package" => SyntaxKind.PackageKeyword,
        "import" => SyntaxKind.ImportKeyword,
        "as" => SyntaxKind.AsKeyword,
        "default" => SyntaxKind.DefaultKeyword,
        "else" => SyntaxKind.ElseKeyword,
        "not" => SyntaxKind.NotKeyword,
        "some" => SyntaxKind.SomeKeyword,
        "with" => SyntaxKind.WithKeyword,
        "null" => SyntaxKind.NullKeyword,
        "true" => SyntaxKind.TrueKeyword,
        "false" => SyntaxKind.FalseKeyword,
        "if" => SyntaxKind.IfKeyword,
        "contains" => SyntaxKind.ContainsKeyword,
        "in" => SyntaxKind.InKeyword,
        "every" => SyntaxKind.EveryKeyword,
        "and" => SyntaxKind.AndKeyword,
        "or" => SyntaxKind.OrKeyword,
        _ => SyntaxKind.None,
    };

    /// <summary>Returns the fixed text of a punctuation, operator or keyword kind; <see langword="null"/> otherwise.</summary>
    public static string? GetText(SyntaxKind kind) => kind switch
    {
        SyntaxKind.OpenBracketToken => "[",
        SyntaxKind.CloseBracketToken => "]",
        SyntaxKind.OpenBraceToken => "{",
        SyntaxKind.CloseBraceToken => "}",
        SyntaxKind.OpenParenToken => "(",
        SyntaxKind.CloseParenToken => ")",
        SyntaxKind.CommaToken => ",",
        SyntaxKind.ColonToken => ":",
        SyntaxKind.SemicolonToken => ";",
        SyntaxKind.DotToken => ".",
        SyntaxKind.PlusToken => "+",
        SyntaxKind.MinusToken => "-",
        SyntaxKind.AsteriskToken => "*",
        SyntaxKind.SlashToken => "/",
        SyntaxKind.PercentToken => "%",
        SyntaxKind.AmpersandToken => "&",
        SyntaxKind.BarToken => "|",
        SyntaxKind.EqualsToken => "=",
        SyntaxKind.EqualsEqualsToken => "==",
        SyntaxKind.ColonEqualsToken => ":=",
        SyntaxKind.ExclamationEqualsToken => "!=",
        SyntaxKind.LessThanToken => "<",
        SyntaxKind.LessThanEqualsToken => "<=",
        SyntaxKind.GreaterThanToken => ">",
        SyntaxKind.GreaterThanEqualsToken => ">=",
        SyntaxKind.PackageKeyword => "package",
        SyntaxKind.ImportKeyword => "import",
        SyntaxKind.AsKeyword => "as",
        SyntaxKind.DefaultKeyword => "default",
        SyntaxKind.ElseKeyword => "else",
        SyntaxKind.NotKeyword => "not",
        SyntaxKind.SomeKeyword => "some",
        SyntaxKind.WithKeyword => "with",
        SyntaxKind.NullKeyword => "null",
        SyntaxKind.TrueKeyword => "true",
        SyntaxKind.FalseKeyword => "false",
        SyntaxKind.IfKeyword => "if",
        SyntaxKind.ContainsKeyword => "contains",
        SyntaxKind.InKeyword => "in",
        SyntaxKind.EveryKeyword => "every",
        SyntaxKind.AndKeyword => "and",
        SyntaxKind.OrKeyword => "or",
        _ => null,
    };
}
