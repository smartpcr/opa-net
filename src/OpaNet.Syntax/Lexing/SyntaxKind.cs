// -----------------------------------------------------------------------
// <copyright file="SyntaxKind.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// Kind of every trivia, token and node of the lossless Rego syntax tree (architecture.md 3.1). Values are grouped
/// in ranges so <see cref="SyntaxFacts"/> can classify a kind without a table: trivia 1-19, tokens 20-99,
/// keywords 100-149, nodes 200 and up. Token names follow upstream <c>v1/ast/internal/tokens</c>.
/// </summary>
public enum SyntaxKind : ushort
{
    /// <summary>No kind.</summary>
    None = 0,

    // ---- Trivia --------------------------------------------------------------------------------------------

    /// <summary>A run of spaces, tabs and lone carriage returns.</summary>
    WhitespaceTrivia = 1,

    /// <summary>A line terminator: <c>\n</c> or <c>\r\n</c>.</summary>
    NewlineTrivia = 2,

    /// <summary>A <c>#</c> comment up to, not including, the line terminator.</summary>
    CommentTrivia = 3,

    /// <summary>A byte-order mark (U+FEFF) at the very start of the text, which OPA skips.</summary>
    ByteOrderMarkTrivia = 4,

    /// <summary>Tokens the parser skipped during error recovery (stage 2.2).</summary>
    SkippedTokensTrivia = 5,

    // ---- Tokens --------------------------------------------------------------------------------------------

    /// <summary>A character that starts no token (OPA's <c>illegal</c> token).</summary>
    BadToken = 20,

    /// <summary>End of text; carries the trailing trivia of the file as leading trivia.</summary>
    EndOfFileToken = 21,

    /// <summary>An identifier, e.g. <c>allow</c>.</summary>
    IdentifierToken = 22,

    /// <summary>A number, e.g. <c>1</c>, <c>1.5e3</c>. A leading minus is a separate <see cref="MinusToken"/>.</summary>
    NumberToken = 23,

    /// <summary>A double-quoted string, e.g. <c>"a\n"</c>.</summary>
    StringToken = 24,

    /// <summary>A back-quoted raw string, e.g. <c>`a\n`</c>; may span lines.</summary>
    RawStringToken = 25,

    /// <summary>A template string without interpolation: <c>$"text"</c>.</summary>
    TemplateStringToken = 26,

    /// <summary>The head of an interpolated template string: <c>$"text{</c>.</summary>
    TemplateStringStartToken = 27,

    /// <summary>Text between two interpolations: <c>}text{</c>.</summary>
    TemplateStringMiddleToken = 28,

    /// <summary>The tail of an interpolated template string: <c>}text"</c>.</summary>
    TemplateStringEndToken = 29,

    /// <summary>A raw template string without interpolation: <c>$`text`</c>.</summary>
    RawTemplateStringToken = 30,

    /// <summary>The head of an interpolated raw template string: <c>$`text{</c>.</summary>
    RawTemplateStringStartToken = 31,

    /// <summary>Raw text between two interpolations: <c>}text{</c>.</summary>
    RawTemplateStringMiddleToken = 32,

    /// <summary>The tail of an interpolated raw template string: <c>}text`</c>.</summary>
    RawTemplateStringEndToken = 33,

    /// <summary><c>[</c>.</summary>
    OpenBracketToken = 40,

    /// <summary><c>]</c>.</summary>
    CloseBracketToken = 41,

    /// <summary><c>{</c>.</summary>
    OpenBraceToken = 42,

    /// <summary><c>}</c>.</summary>
    CloseBraceToken = 43,

    /// <summary><c>(</c>.</summary>
    OpenParenToken = 44,

    /// <summary><c>)</c>.</summary>
    CloseParenToken = 45,

    /// <summary><c>,</c>.</summary>
    CommaToken = 46,

    /// <summary><c>:</c>.</summary>
    ColonToken = 47,

    /// <summary><c>;</c>.</summary>
    SemicolonToken = 48,

    /// <summary><c>.</c>.</summary>
    DotToken = 49,

    /// <summary><c>+</c>.</summary>
    PlusToken = 60,

    /// <summary><c>-</c>.</summary>
    MinusToken = 61,

    /// <summary><c>*</c>.</summary>
    AsteriskToken = 62,

    /// <summary><c>/</c>.</summary>
    SlashToken = 63,

    /// <summary><c>%</c>.</summary>
    PercentToken = 64,

    /// <summary><c>&amp;</c> (set intersection).</summary>
    AmpersandToken = 65,

    /// <summary><c>|</c> (set union, comprehension separator).</summary>
    BarToken = 66,

    /// <summary><c>=</c> (unification).</summary>
    EqualsToken = 67,

    /// <summary><c>==</c>.</summary>
    EqualsEqualsToken = 68,

    /// <summary><c>:=</c>.</summary>
    ColonEqualsToken = 69,

    /// <summary><c>!=</c>.</summary>
    ExclamationEqualsToken = 70,

    /// <summary><c>&lt;</c>.</summary>
    LessThanToken = 71,

    /// <summary><c>&lt;=</c>.</summary>
    LessThanEqualsToken = 72,

    /// <summary><c>&gt;</c>.</summary>
    GreaterThanToken = 73,

    /// <summary><c>&gt;=</c>.</summary>
    GreaterThanEqualsToken = 74,

    // ---- Keywords ------------------------------------------------------------------------------------------

    /// <summary><c>package</c>.</summary>
    PackageKeyword = 100,

    /// <summary><c>import</c>.</summary>
    ImportKeyword = 101,

    /// <summary><c>as</c>.</summary>
    AsKeyword = 102,

    /// <summary><c>default</c>.</summary>
    DefaultKeyword = 103,

    /// <summary><c>else</c>.</summary>
    ElseKeyword = 104,

    /// <summary><c>not</c>.</summary>
    NotKeyword = 105,

    /// <summary><c>some</c>.</summary>
    SomeKeyword = 106,

    /// <summary><c>with</c>.</summary>
    WithKeyword = 107,

    /// <summary><c>null</c>.</summary>
    NullKeyword = 108,

    /// <summary><c>true</c>.</summary>
    TrueKeyword = 109,

    /// <summary><c>false</c>.</summary>
    FalseKeyword = 110,

    /// <summary><c>if</c> (keyword from v1).</summary>
    IfKeyword = 120,

    /// <summary><c>contains</c> (keyword from v1).</summary>
    ContainsKeyword = 121,

    /// <summary><c>in</c> (keyword from v1).</summary>
    InKeyword = 122,

    /// <summary><c>every</c> (keyword from v1).</summary>
    EveryKeyword = 123,

    /// <summary><c>and</c> (reserved at v2; C-5).</summary>
    AndKeyword = 130,

    /// <summary><c>or</c> (reserved at v2; C-5).</summary>
    OrKeyword = 131,

    // ---- Nodes ---------------------------------------------------------------------------------------------

    /// <summary>A whole module: statements followed by the end-of-file token.</summary>
    Module = 200,

    /// <summary><c>package a.b</c>.</summary>
    PackageDeclaration = 201,

    /// <summary><c>import data.x as y</c>.</summary>
    ImportDeclaration = 202,

    /// <summary>A rule, including a <c>default</c> rule.</summary>
    Rule = 203,

    /// <summary>A rule head: ref, arguments, <c>contains</c> key, value.</summary>
    RuleHead = 204,

    /// <summary>The argument list of a function rule.</summary>
    RuleArguments = 205,

    /// <summary>A rule body: <c>if { ... }</c>, <c>if expr</c> or <c>{ ... }</c>.</summary>
    RuleBody = 206,

    /// <summary>An <c>else</c> clause.</summary>
    ElseClause = 207,

    /// <summary>A sequence of body expressions (a query).</summary>
    Query = 208,

    /// <summary>One body expression with its <c>not</c> prefix and <c>with</c> modifiers.</summary>
    Literal = 209,

    /// <summary><c>not expr</c>.</summary>
    NotExpression = 210,

    /// <summary><c>a and b</c> (v2).</summary>
    LogicalAndExpression = 211,

    /// <summary><c>a or b</c> (v2).</summary>
    LogicalOrExpression = 212,

    /// <summary>An explicit <c>{ ... }</c> body used as an operand of <c>and</c>/<c>or</c>/<c>not</c>.</summary>
    BracedBody = 213,

    /// <summary><c>with target as value</c>.</summary>
    WithModifier = 214,

    /// <summary><c>some x, y</c> or <c>some k, v in xs</c>.</summary>
    SomeDeclaration = 215,

    /// <summary><c>every k, v in xs { ... }</c>.</summary>
    EveryExpression = 216,

    /// <summary>An infix expression: assignment, unification, comparison, arithmetic, set operators, <c>in</c>.</summary>
    BinaryExpression = 217,

    /// <summary>A prefix minus.</summary>
    UnaryExpression = 218,

    /// <summary><c>( expr )</c>.</summary>
    ParenthesizedExpression = 219,

    /// <summary>A reference: a head term followed by dot or bracket segments.</summary>
    Ref = 220,

    /// <summary>A <c>.name</c> reference segment.</summary>
    DotRefSegment = 221,

    /// <summary>A <c>[term]</c> reference segment.</summary>
    BracketRefSegment = 222,

    /// <summary>A function call <c>f(a, b)</c>.</summary>
    Call = 223,

    /// <summary>The parenthesized argument list of a call.</summary>
    ArgumentList = 224,

    /// <summary><c>[a, b]</c>.</summary>
    ArrayLiteral = 225,

    /// <summary><c>{"k": v}</c>.</summary>
    ObjectLiteral = 226,

    /// <summary>One <c>key: value</c> entry of an object.</summary>
    ObjectEntry = 227,

    /// <summary><c>{a, b}</c> or <c>set()</c>.</summary>
    SetLiteral = 228,

    /// <summary><c>[x | body]</c>.</summary>
    ArrayComprehension = 229,

    /// <summary><c>{k: v | body}</c>.</summary>
    ObjectComprehension = 230,

    /// <summary><c>{x | body}</c>.</summary>
    SetComprehension = 231,

    /// <summary>A template string with its parts and interpolations.</summary>
    TemplateString = 232,

    /// <summary>One <c>{expr}</c> interpolation of a template string.</summary>
    TemplateInterpolation = 233,

    /// <summary>A scalar literal term: number, string, <c>true</c>, <c>false</c>, <c>null</c>.</summary>
    ScalarLiteral = 234,

    /// <summary>A variable term.</summary>
    Variable = 235,

    /// <summary>A comma-separated list of terms.</summary>
    TermList = 236,

    /// <summary>Unparseable input kept in the tree so it stays lossless; the parser never throws (stage 2.2).</summary>
    ErrorNode = 299,
}
