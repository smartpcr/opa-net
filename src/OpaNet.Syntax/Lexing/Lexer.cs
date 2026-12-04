// -----------------------------------------------------------------------
// <copyright file="Lexer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Text;

/// <summary>
/// Lossless Rego lexer (architecture.md 2.1). Token rules and error messages are ported from upstream
/// <c>v1/ast/internal/scanner/scanner.go</c> at OPA v1.23.0 (commit <c>7c0ba9d</c>); unlike upstream, whitespace,
/// newlines and comments are kept as trivia on the tokens so the source can be reproduced exactly.
/// <para>
/// Template strings are split at their interpolations: <c>$"a{x}b{y}c"</c> lexes as
/// <see cref="SyntaxKind.TemplateStringStartToken"/> <c>$"a{</c>, the tokens of <c>x</c>,
/// <see cref="SyntaxKind.TemplateStringMiddleToken"/> <c>}b{</c>, the tokens of <c>y</c> and
/// <see cref="SyntaxKind.TemplateStringEndToken"/> <c>}c"</c>. Braces nested inside an interpolation are ordinary
/// brace tokens.
/// </para>
/// <para>
/// Keywords are classified by the current <see cref="KeywordSet"/>, which starts at the baseline and is upgraded
/// by <c>import rego.v2</c> and <c>import future.keywords...</c> from the token after the import path (C-3, C-7).
/// Lexing never throws; problems are reported as <c>rego_parse_error</c> diagnostics.
/// </para>
/// </summary>
public sealed class Lexer
{
    private const string NonTerminatedString = "non-terminated string";
    private const string IllegalEscapeSequence = "illegal escape sequence";

    private static readonly SyntaxTrivia[] NoTrivia = [];
    private static readonly Diagnostic[] NoDiagnostics = [];

    private readonly string text;
    private readonly List<Diagnostic> diagnostics = [];
    private readonly List<string> elementErrors = [];
    private readonly Stack<TemplateFrame> templates = new();
    private readonly List<string> importPath = [];
    private ImportState importState;
    private int importParens;
    private int position;
    private bool previousEndedWithNewline;

    /// <summary>Initializes a new instance of the <see cref="Lexer"/> class.</summary>
    /// <param name="source">The text to lex.</param>
    /// <param name="baseline">The module baseline; V2 by default (D1).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="baseline"/> is not V1 or V2 (C-2).</exception>
    public Lexer(SourceText source, RegoVersion baseline = RegoVersion.V2)
    {
        ArgumentNullException.ThrowIfNull(source);
        this.Source = source;
        this.text = source.Text;
        this.Keywords = KeywordSet.ForBaseline(baseline);
    }

    private enum ImportState
    {
        None,
        ExpectSegment,
        ExpectSeparatorOrEnd,
        ExpectString,
        ExpectCloseParen,
        ExpectCloseBracket,
    }

    private enum TemplateEnding
    {
        Interpolation,
        Closed,
        Unterminated,
    }

    /// <summary>Gets the text being lexed.</summary>
    public SourceText Source { get; }

    /// <summary>Gets the keywords in effect for the next token.</summary>
    public KeywordSet Keywords { get; private set; }

    /// <summary>Gets every diagnostic reported so far.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => this.diagnostics;

    /// <summary>Lexes the whole of <paramref name="source"/>; the last token is <see cref="SyntaxKind.EndOfFileToken"/>.</summary>
    public static LexerResult Lex(SourceText source, RegoVersion baseline = RegoVersion.V2)
    {
        var lexer = new Lexer(source, baseline);
        var tokens = new List<LexerToken>();
        LexerToken token;
        do
        {
            token = lexer.NextToken();
            tokens.Add(token);
        }
        while (token.Kind != SyntaxKind.EndOfFileToken);

        return new LexerResult(source, tokens, [.. lexer.diagnostics], lexer.Keywords);
    }

    /// <summary>Lexes <paramref name="text"/>.</summary>
    public static LexerResult Lex(string text, RegoVersion baseline = RegoVersion.V2) =>
        Lex(SourceText.From(text), baseline);

    /// <summary>
    /// Returns the next token with its trivia. After the end of the text every call returns an
    /// <see cref="SyntaxKind.EndOfFileToken"/>.
    /// </summary>
    public LexerToken NextToken()
    {
        List<Diagnostic>? tokenDiagnostics = null;
        var leading = this.ScanTrivia(trailing: false, ref tokenDiagnostics);
        var hasLeadingNewline = this.previousEndedWithNewline || leading.Any(t => t.Kind == SyntaxKind.NewlineTrivia);

        var start = this.position;
        var kind = this.ScanToken();
        var span = TextSpan.FromBounds(start, this.position);
        var tokenText = this.text.Substring(span.Start, span.Length);

        this.CompleteImportBefore(kind, tokenText);
        if (kind == SyntaxKind.IdentifierToken)
        {
            kind = this.Keywords.Classify(tokenText);
        }

        this.TrackImport(kind, tokenText);
        this.FlushErrors(span, ref tokenDiagnostics);

        var trailing = kind == SyntaxKind.EndOfFileToken ? NoTrivia : this.ScanTrivia(trailing: true, ref tokenDiagnostics);
        this.previousEndedWithNewline = trailing.Count > 0 && trailing[^1].Kind == SyntaxKind.NewlineTrivia;

        return new LexerToken(
            kind,
            tokenText,
            span,
            leading,
            trailing,
            tokenDiagnostics is null ? NoDiagnostics : [.. tokenDiagnostics],
            hasLeadingNewline);
    }

    private static bool IsLetter(int ch) => ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '_';

    private static bool IsDecimal(int ch) => ch is >= '0' and <= '9';

    // Decodes a string literal to its value as upstream does: raw strings verbatim, quoted strings with JSON
    // escapes (`json.Unmarshal`). Returns null when the literal is malformed (reported by the lexer, or by the
    // parser as `illegal string literal` for unchecked `\u` digits).
    internal static string? DecodeStringLiteral(string literal)
    {
        if (literal.Length < 2 || literal[^1] != literal[0])
        {
            return null;
        }

        if (literal[0] == '`')
        {
            return literal[1..^1];
        }

        var value = new System.Text.StringBuilder(literal.Length);
        for (var i = 1; i < literal.Length - 1; i++)
        {
            var ch = literal[i];
            if (ch != '\\')
            {
                value.Append(ch);
                continue;
            }

            if (++i >= literal.Length - 1)
            {
                return null;
            }

            switch (literal[i])
            {
                case '"': value.Append('"'); break;
                case '\\': value.Append('\\'); break;
                case '/': value.Append('/'); break;
                case 'b': value.Append('\b'); break;
                case 'f': value.Append('\f'); break;
                case 'n': value.Append('\n'); break;
                case 'r': value.Append('\r'); break;
                case 't': value.Append('\t'); break;
                case 'u' when i + 4 < literal.Length - 1 &&
                    ushort.TryParse(literal.AsSpan(i + 1, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var unit):
                    value.Append((char)unit);
                    i += 4;
                    break;
                default:
                    return null;
            }
        }

        return value.ToString();
    }

    private int Peek(int ahead = 0)
    {
        var index = this.position + ahead;
        return index < this.text.Length ? this.text[index] : -1;
    }

    // Consumes one code point, reporting the characters upstream's scanner rejects wherever they appear.
    private void Advance()
    {
        var ch = this.text[this.position];
        if (char.IsHighSurrogate(ch) && this.position + 1 < this.text.Length && char.IsLowSurrogate(this.text[this.position + 1]))
        {
            this.position += 2;
            return;
        }

        if (char.IsSurrogate(ch))
        {
            this.elementErrors.Add("illegal utf-8 character");
        }
        else if (ch == '\0')
        {
            this.elementErrors.Add("illegal null character");
        }
        else if (ch == '\uFEFF' && this.position > 0)
        {
            this.elementErrors.Add("illegal byte-order mark");
        }

        this.position++;
    }

    private bool IsCrLf() => this.Peek() == '\r' && this.Peek(1) == '\n';

    private IReadOnlyList<SyntaxTrivia> ScanTrivia(bool trailing, ref List<Diagnostic>? tokenDiagnostics)
    {
        List<SyntaxTrivia>? trivia = null;
        while (this.position < this.text.Length)
        {
            var start = this.position;
            var ch = this.text[this.position];
            SyntaxKind kind;
            if (ch == '\uFEFF' && start == 0)
            {
                this.position++;
                kind = SyntaxKind.ByteOrderMarkTrivia;
            }
            else if (ch == '\n' || this.IsCrLf())
            {
                this.position += ch == '\n' ? 1 : 2;
                kind = SyntaxKind.NewlineTrivia;
            }
            else if (ch is ' ' or '\t' or '\r')
            {
                while (this.Peek() is ' ' or '\t' || (this.Peek() == '\r' && !this.IsCrLf()))
                {
                    this.position++;
                }

                kind = SyntaxKind.WhitespaceTrivia;
            }
            else if (ch == '#')
            {
                this.position++;
                while (this.position < this.text.Length && this.text[this.position] != '\n' && !this.IsCrLf())
                {
                    this.Advance();
                }

                kind = SyntaxKind.CommentTrivia;
            }
            else
            {
                break;
            }

            var span = TextSpan.FromBounds(start, this.position);
            this.FlushErrors(span, ref tokenDiagnostics);
            (trivia ??= []).Add(new SyntaxTrivia(kind, this.text.Substring(start, span.Length), span));
            if (trailing && kind == SyntaxKind.NewlineTrivia)
            {
                break;
            }
        }

        return trivia ?? (IReadOnlyList<SyntaxTrivia>)NoTrivia;
    }

    private SyntaxKind ScanToken()
    {
        if (this.position >= this.text.Length)
        {
            return SyntaxKind.EndOfFileToken;
        }

        var ch = this.text[this.position];
        if (ch == '}' && this.templates.TryPeek(out var frame) && frame.Depth == 0)
        {
            this.position++;
            return this.ScanTemplateContinuation(frame);
        }

        if (IsLetter(ch))
        {
            this.ScanIdentifier();
            return SyntaxKind.IdentifierToken;
        }

        if (IsDecimal(ch))
        {
            this.ScanNumber();
            return SyntaxKind.NumberToken;
        }

        switch (ch)
        {
            case '"':
                this.position++;
                this.ScanString();
                return SyntaxKind.StringToken;
            case '`':
                this.position++;
                this.ScanRawString();
                return SyntaxKind.RawStringToken;
            case '{':
                this.position++;
                if (this.templates.TryPeek(out var open))
                {
                    open.Depth++;
                }

                return SyntaxKind.OpenBraceToken;
            case '}':
                this.position++;
                if (this.templates.TryPeek(out var close))
                {
                    close.Depth--;
                }

                return SyntaxKind.CloseBraceToken;
            case '$' when this.Peek(1) is '"' or '`':
                var raw = this.Peek(1) == '`';
                this.position += 2;
                return this.ScanTemplateStart(raw);
            case '$':
                return this.Bad(1, "illegal $ character");
            case '!' when this.Peek(1) == '=':
                return this.Fixed(2, SyntaxKind.ExclamationEqualsToken);
            case '!':
                return this.Bad(1, "illegal ! character");
            case '\u00A0':
                return this.Bad(1, "illegal non-breaking space character, use a regular space instead");
            case ':':
                return this.Peek(1) == '=' ? this.Fixed(2, SyntaxKind.ColonEqualsToken) : this.Fixed(1, SyntaxKind.ColonToken);
            case '=':
                return this.Peek(1) == '=' ? this.Fixed(2, SyntaxKind.EqualsEqualsToken) : this.Fixed(1, SyntaxKind.EqualsToken);
            case '<':
                return this.Peek(1) == '=' ? this.Fixed(2, SyntaxKind.LessThanEqualsToken) : this.Fixed(1, SyntaxKind.LessThanToken);
            case '>':
                return this.Peek(1) == '=' ? this.Fixed(2, SyntaxKind.GreaterThanEqualsToken) : this.Fixed(1, SyntaxKind.GreaterThanToken);
            case '[': return this.Fixed(1, SyntaxKind.OpenBracketToken);
            case ']': return this.Fixed(1, SyntaxKind.CloseBracketToken);
            case '(': return this.Fixed(1, SyntaxKind.OpenParenToken);
            case ')': return this.Fixed(1, SyntaxKind.CloseParenToken);
            case ',': return this.Fixed(1, SyntaxKind.CommaToken);
            case ';': return this.Fixed(1, SyntaxKind.SemicolonToken);
            case '.': return this.Fixed(1, SyntaxKind.DotToken);
            case '+': return this.Fixed(1, SyntaxKind.PlusToken);
            case '-': return this.Fixed(1, SyntaxKind.MinusToken);
            case '*': return this.Fixed(1, SyntaxKind.AsteriskToken);
            case '/': return this.Fixed(1, SyntaxKind.SlashToken);
            case '%': return this.Fixed(1, SyntaxKind.PercentToken);
            case '&': return this.Fixed(1, SyntaxKind.AmpersandToken);
            case '|': return this.Fixed(1, SyntaxKind.BarToken);
            default:
                // Upstream yields an illegal token without a scanner error; the parser reports it.
                this.Advance();
                return SyntaxKind.BadToken;
        }
    }

    private SyntaxKind Fixed(int length, SyntaxKind kind)
    {
        this.position += length;
        return kind;
    }

    private SyntaxKind Bad(int length, string message)
    {
        this.position += length;
        this.elementErrors.Add(message);
        return SyntaxKind.BadToken;
    }

    private void ScanIdentifier()
    {
        this.position++;
        while (this.position < this.text.Length)
        {
            var ch = this.text[this.position];
            if (IsLetter(ch) || IsDecimal(ch))
            {
                this.position++;
            }
            else if (ch >= 0x80 &&
                     Rune.DecodeFromUtf16(this.text.AsSpan(this.position), out var rune, out var consumed) == System.Buffers.OperationStatus.Done &&
                     Rune.IsDigit(rune))
            {
                this.position += consumed;
            }
            else
            {
                break;
            }
        }
    }

    private void ScanNumber()
    {
        while (IsDecimal(this.Peek()))
        {
            this.position++;
        }

        if (this.Peek() == '.')
        {
            this.position++;
            if (!this.ScanDigits())
            {
                this.elementErrors.Add("expected fraction");
            }
        }

        if (this.Peek() is 'e' or 'E')
        {
            this.position++;
            if (this.Peek() is '+' or '-')
            {
                this.position++;
            }

            if (!this.ScanDigits())
            {
                this.elementErrors.Add("expected exponent");
            }
        }

        // Upstream consumes the rest of an invalid number such as 0a2b as one token.
        if (IsLetter(this.Peek()))
        {
            this.elementErrors.Add("illegal number format");
            this.ScanIdentifier();
        }
    }

    private bool ScanDigits()
    {
        var start = this.position;
        while (IsDecimal(this.Peek()))
        {
            this.position++;
        }

        return this.position > start;
    }

    private void ScanString()
    {
        while (true)
        {
            if (this.position >= this.text.Length || this.text[this.position] == '\n')
            {
                this.elementErrors.Add(NonTerminatedString);
                return;
            }

            var ch = this.text[this.position];
            this.Advance();
            if (ch == '"')
            {
                return;
            }

            if (ch == '\\')
            {
                this.ScanEscape(allowBrace: false);
            }
        }
    }

    // Called after a backslash; mirrors upstream, including \u consuming the next four code points unchecked.
    private void ScanEscape(bool allowBrace)
    {
        switch (this.Peek())
        {
            case '\\' or '"' or '/' or 'b' or 'f' or 'n' or 'r' or 't':
                this.position++;
                break;
            case '{' when allowBrace:
                this.position++;
                break;
            case 'u':
                for (var i = 0; i < 4 && this.position < this.text.Length; i++)
                {
                    this.Advance();
                }

                break;
            default:
                this.elementErrors.Add(IllegalEscapeSequence);
                break;
        }
    }

    private void ScanRawString()
    {
        while (true)
        {
            if (this.position >= this.text.Length)
            {
                this.elementErrors.Add(NonTerminatedString);
                return;
            }

            var ch = this.text[this.position];
            this.Advance();
            if (ch == '`')
            {
                return;
            }
        }
    }

    private SyntaxKind ScanTemplateStart(bool raw)
    {
        var ending = this.ScanTemplatePart(raw);
        if (ending == TemplateEnding.Interpolation)
        {
            this.templates.Push(new TemplateFrame(raw));
            return raw ? SyntaxKind.RawTemplateStringStartToken : SyntaxKind.TemplateStringStartToken;
        }

        return raw ? SyntaxKind.RawTemplateStringToken : SyntaxKind.TemplateStringToken;
    }

    private SyntaxKind ScanTemplateContinuation(TemplateFrame frame)
    {
        var ending = this.ScanTemplatePart(frame.Raw);
        if (ending == TemplateEnding.Interpolation)
        {
            return frame.Raw ? SyntaxKind.RawTemplateStringMiddleToken : SyntaxKind.TemplateStringMiddleToken;
        }

        this.templates.Pop();
        return frame.Raw ? SyntaxKind.RawTemplateStringEndToken : SyntaxKind.TemplateStringEndToken;
    }

    // Ports scanTemplateString / scanRawTemplateString: text up to an unescaped '{' or the closing delimiter.
    private TemplateEnding ScanTemplatePart(bool raw)
    {
        var delimiter = raw ? '`' : '"';
        while (true)
        {
            if (this.position >= this.text.Length || (!raw && this.text[this.position] == '\n'))
            {
                this.elementErrors.Add(NonTerminatedString);
                return TemplateEnding.Unterminated;
            }

            var ch = this.text[this.position];
            this.Advance();
            if (ch == delimiter)
            {
                return TemplateEnding.Closed;
            }

            if (ch == '{')
            {
                return TemplateEnding.Interpolation;
            }

            if (ch == '\\')
            {
                if (!raw)
                {
                    this.ScanEscape(allowBrace: true);
                }
                else if (this.Peek() == '{')
                {
                    this.position++;
                }
            }
        }
    }

    // An import path ends at the first token that does not continue it; upstream then reclassifies that token.
    private void CompleteImportBefore(SyntaxKind rawKind, string tokenText)
    {
        if (this.importState != ImportState.ExpectSeparatorOrEnd ||
            rawKind is SyntaxKind.DotToken or SyntaxKind.OpenBracketToken)
        {
            return;
        }

        // An aliased import (`import future.keywords.and as x`) is invalid; upstream adds no keyword.
        if (!(rawKind == SyntaxKind.IdentifierToken && tokenText == "as"))
        {
            this.Keywords = this.Keywords.WithImport([.. this.importPath]);
        }

        this.importState = ImportState.None;
    }

    private void TrackImport(SyntaxKind kind, string tokenText)
    {
        var isWord = kind == SyntaxKind.IdentifierToken || SyntaxFacts.IsKeyword(kind);
        switch (this.importState)
        {
            case ImportState.ExpectSegment when isWord:
                this.importPath.Add(tokenText);
                this.importState = ImportState.ExpectSeparatorOrEnd;
                return;
            case ImportState.ExpectSeparatorOrEnd when kind == SyntaxKind.DotToken:
                this.importState = ImportState.ExpectSegment;
                return;
            case ImportState.ExpectSeparatorOrEnd when kind == SyntaxKind.OpenBracketToken:
                this.importState = ImportState.ExpectString;
                this.importParens = 0;
                return;
            case ImportState.ExpectString when kind == SyntaxKind.OpenParenToken:
                // Parentheses only group: upstream resolves `rego[("v2")]` to `rego.v2`.
                this.importParens++;
                return;
            case ImportState.ExpectString when kind is SyntaxKind.StringToken or SyntaxKind.RawStringToken
                && DecodeStringLiteral(tokenText) is { } segment:
                this.importPath.Add(segment);
                this.importState = this.importParens > 0 ? ImportState.ExpectCloseParen : ImportState.ExpectCloseBracket;
                return;
            case ImportState.ExpectCloseParen when kind == SyntaxKind.CloseParenToken:
                if (--this.importParens == 0)
                {
                    this.importState = ImportState.ExpectCloseBracket;
                }

                return;
            case ImportState.ExpectCloseBracket when kind == SyntaxKind.CloseBracketToken:
                this.importState = ImportState.ExpectSeparatorOrEnd;
                return;
        }

        this.importState = ImportState.None;
        if (kind == SyntaxKind.ImportKeyword)
        {
            this.importPath.Clear();
            this.importState = ImportState.ExpectSegment;
        }
    }

    // Upstream reports scanner errors at the location of the token (here: token or trivia) that contains them.
    private void FlushErrors(TextSpan span, ref List<Diagnostic>? tokenDiagnostics)
    {
        if (this.elementErrors.Count == 0)
        {
            return;
        }

        var location = this.Source.GetLocation(span);
        foreach (var message in this.elementErrors)
        {
            var diagnostic = Diagnostic.Error(DiagnosticCodes.ParseError, message, location, span);
            this.diagnostics.Add(diagnostic);
            (tokenDiagnostics ??= []).Add(diagnostic);
        }

        this.elementErrors.Clear();
    }

    private sealed class TemplateFrame(bool raw)
    {
        public bool Raw { get; } = raw;

        // Depth of ordinary braces opened inside the current interpolation.
        public int Depth { get; set; }
    }
}
