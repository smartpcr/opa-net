// -----------------------------------------------------------------------
// <copyright file="ParserSession.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Runtime.CompilerServices;

/// <summary>
/// One parse: a cursor over the lexer tokens plus the recovery state. Nodes are built bottom-up and diagnostics live
/// on the nodes, so speculation is a save/restore of the cursor (<see cref="Save"/>, <see cref="Restore"/>).
/// </summary>
internal sealed partial class ParserSession
{
    private const string DepthExceeded = "max parsing recursion depth exceeded";

    private readonly IReadOnlyList<LexerToken> tokens;
    private readonly KeywordSet keywords;
    private readonly int maxDepth;
    private readonly IncrementalReuse? reuse;
    private State state;
    private int depth;

    public ParserSession(IReadOnlyList<LexerToken> tokens, KeywordSet keywords, int maxDepth, IncrementalReuse? reuse = null)
    {
        this.tokens = tokens;
        this.keywords = keywords;
        this.maxDepth = maxDepth;
        this.reuse = reuse;
        this.state = new State(0, -1, 0, false);
    }

    private SyntaxKind Kind => this.tokens[this.state.Index].Kind;

    private LexerToken Current => this.tokens[this.state.Index];

    private bool LogicalActive => this.keywords.LogicalAnd || this.keywords.LogicalOr;

    /// <summary>Module := (Package | Import | Rule)* EOF.</summary>
    public GreenNode ParseModule()
    {
        var items = new List<GreenNode>();
        while (this.Kind != SyntaxKind.EndOfFileToken)
        {
            if (this.reuse?.TryReuse(this.state.Index) is { } reused)
            {
                items.Add(reused.Node);
                this.state = this.state with { Index = this.state.Index + reused.TokenCount };
                continue;
            }

            var start = this.state.Index;
            switch (this.Kind)
            {
                // parser.go parseRules scanAheadRef: a keyword directly followed by `.`/`[` starts a ref head.
                case var _ when this.IsRefKeyword():
                    items.Add(this.ParseRule());
                    break;
                case SyntaxKind.PackageKeyword when !this.IsReservedRuleName(isDefault: false):
                    items.Add(this.ParsePackage());
                    break;
                case SyntaxKind.ImportKeyword when !this.IsReservedRuleName(isDefault: false):
                    items.Add(this.ParseImport());
                    break;
                case SyntaxKind.DefaultKeyword or SyntaxKind.IdentifierToken:
                    items.Add(this.ParseRule());
                    break;
                case var _ when this.IsReservedRuleName(isDefault: false):
                    items.Add(this.ParseRule());
                    break;
            }

            if (this.state.Index == start)
            {
                items.Add(this.SkipOne(this.Illegal(null)));
            }
        }

        items.Add(GreenToken.FromLexer(this.Current));
        return new GreenNode(SyntaxKind.Module, items);
    }

    private static string Display(SyntaxKind kind) => kind switch
    {
        SyntaxKind.EndOfFileToken => "eof",
        SyntaxKind.IdentifierToken => "identifier",
        SyntaxKind.NumberToken => "number",
        SyntaxKind.StringToken or SyntaxKind.RawStringToken => "string",
        SyntaxKind.TemplateStringStartToken or SyntaxKind.TemplateStringMiddleToken => "template-string-part",
        SyntaxKind.TemplateStringToken or SyntaxKind.TemplateStringEndToken => "template-string-end",
        SyntaxKind.RawTemplateStringStartToken or SyntaxKind.RawTemplateStringMiddleToken => "raw-template-string-part",
        SyntaxKind.RawTemplateStringToken or SyntaxKind.RawTemplateStringEndToken => "raw-template-string-end",
        SyntaxKind.PlusToken => "plus",
        SyntaxKind.MinusToken => "minus",
        SyntaxKind.AsteriskToken => "mul",
        SyntaxKind.SlashToken => "div",
        SyntaxKind.PercentToken => "rem",
        SyntaxKind.AmpersandToken => "and",
        SyntaxKind.BarToken => "or",
        SyntaxKind.EqualsToken => "eq",
        SyntaxKind.EqualsEqualsToken => "equal",
        SyntaxKind.ColonEqualsToken => "assign",
        SyntaxKind.ExclamationEqualsToken => "neq",
        SyntaxKind.LessThanToken => "lt",
        SyntaxKind.LessThanEqualsToken => "lte",
        SyntaxKind.GreaterThanToken => "gt",
        SyntaxKind.GreaterThanEqualsToken => "gte",
        _ => SyntaxFacts.GetText(kind) ?? "illegal",
    };

    private GreenNode ParsePackage() =>
        new(SyntaxKind.PackageDeclaration, [this.Take(), this.ParsePath()]);

    private GreenNode ParseImport()
    {
        var items = new List<GreenNode> { this.Take(), this.ParsePath() };
        if (this.Kind == SyntaxKind.AsKeyword)
        {
            items.Add(this.Take());
            items.Add(this.Kind == SyntaxKind.IdentifierToken
                ? new GreenNode(SyntaxKind.Variable, [this.Take()])
                : this.MissingTerm(this.Illegal("expected var")));
        }

        return new GreenNode(SyntaxKind.ImportDeclaration, items);
    }

    // A package or import path: a word (keywords allowed, as in `package contains`) then `.word` / `[term]` segments.
    private GreenNode ParsePath() =>
        this.IsWord(this.Kind)
            ? this.ParsePostfix(new GreenNode(SyntaxKind.Variable, [this.Take()]), allowCall: false)
            : this.MissingTerm("expected path");

    /// <summary>Rule := [default] Head [Body] (else ...)* ({ Body })*.</summary>
    private GreenNode ParseRule()
    {
        var items = new List<GreenNode>();
        var isDefault = this.Kind == SyntaxKind.DefaultKeyword && !this.IsRefKeyword();
        if (isDefault)
        {
            items.Add(this.Take());
        }

        items.Add(this.ParseRuleHead(isDefault));
        if (isDefault)
        {
            return new GreenNode(SyntaxKind.Rule, items);
        }

        if (this.Kind == SyntaxKind.IfKeyword && !this.IsRefKeyword())
        {
            items.Add(new GreenNode(SyntaxKind.RuleBody, [this.Take(), this.ParseIfBody()]));
        }
        else if (this.Kind == SyntaxKind.OpenBraceToken)
        {
            items.Add(new GreenNode(SyntaxKind.RuleBody, [this.ParseBracedBody()]));
        }

        // An `else` directly followed by `.`/`[` starts the next (ref head) rule (parser.go parseRules).
        while ((this.Kind == SyntaxKind.ElseKeyword && !this.IsRefKeyword()) || this.Kind == SyntaxKind.OpenBraceToken)
        {
            items.Add(this.Kind == SyntaxKind.ElseKeyword
                ? this.ParseElse()
                : new GreenNode(SyntaxKind.RuleBody, [this.ParseBracedBody()]));
        }

        return new GreenNode(SyntaxKind.Rule, items);
    }

    private GreenNode ParseRuleHead(bool isDefault)
    {
        GreenNode name;
        if (this.IsRefKeyword() || this.Kind == SyntaxKind.IdentifierToken)
        {
            name = new GreenNode(SyntaxKind.Variable, [this.Take()]);
        }
        else if (this.IsReservedRuleName(isDefault))
        {
            name = this.SkipOne($"{Display(this.Kind)} keyword cannot be used for rule name");
        }
        else
        {
            name = this.MissingTerm(this.Illegal("expected rule head name"));
        }

        var items = new List<GreenNode> { this.ParsePostfix(name, allowCall: false) };
        var nameText = items[0].ToFullString().Trim();
        var hasArgs = this.Kind == SyntaxKind.OpenParenToken && this.IsAdjacent();
        if (hasArgs)
        {
            items.Add(this.ParseDelimitedList(SyntaxKind.RuleArguments, SyntaxKind.CloseParenToken));
        }

        if (this.Kind == SyntaxKind.ContainsKeyword && !this.IsRefKeyword())
        {
            items.Add(this.Take());
            items.Add(this.ParseTerm($"expected rule key term (e.g., {nameText} contains <VALUE> {{ ... }})"));
        }
        else if (this.Kind is SyntaxKind.ColonEqualsToken or SyntaxKind.EqualsToken)
        {
            items.Add(this.Take());
            items.Add(this.ParseTerm(
                isDefault ? $"expected default rule value term (e.g., default {nameText} := <VALUE>)"
                : hasArgs ? $"expected function value term (e.g., {nameText}(...) := <VALUE> {{ ... }})"
                : $"expected rule value term (e.g., {nameText} := <VALUE> {{ ... }})"));
        }

        return new GreenNode(SyntaxKind.RuleHead, items);
    }

    private GreenNode ParseElse()
    {
        var items = new List<GreenNode> { this.Take() };
        var hasValue = this.Kind is SyntaxKind.ColonEqualsToken or SyntaxKind.EqualsToken;
        if (hasValue)
        {
            items.Add(this.Take());
            items.Add(this.ParseTerm(null));
        }

        if (this.Kind == SyntaxKind.IfKeyword && !this.IsRefKeyword())
        {
            items.Add(new GreenNode(SyntaxKind.RuleBody, [this.Take(), this.ParseIfBody()]));
        }
        else if (this.Kind == SyntaxKind.OpenBraceToken)
        {
            items.Add(new GreenNode(SyntaxKind.RuleBody, [this.ParseBracedBody()]));
        }
        else if (!hasValue)
        {
            items.Add(this.MissingTerm(this.Illegal("expected else value term or rule body")));
        }

        return new GreenNode(SyntaxKind.ElseClause, items);
    }

    // parser.go parseRules: after `if`, a literal first; with a leading `{`, a failed literal or a bare set literal
    // (`p if { true }`, never false) falls back to a `{ BODY }`.
    private GreenNode ParseIfBody()
    {
        var before = this.Save();
        var leadingBrace = this.Kind == SyntaxKind.OpenBraceToken;
        var literal = this.ParseLiteral();
        var isSetLiteral = leadingBrace && literal.Children.Count == 1 && literal.Children[0].Kind == SyntaxKind.SetLiteral;
        if (!leadingBrace || (!literal.ContainsErrors && !isSetLiteral))
        {
            return literal;
        }

        this.Restore(before);
        return this.ParseBracedBody();
    }

    // The tech-spec's reserved names (parser.go keywordRuleNameFollowers): a keyword starts a rule declaration only
    // when the next token makes that unambiguous.
    private bool IsReservedRuleName(bool isDefault)
    {
        SyntaxKind[]? followers = this.Kind switch
        {
            SyntaxKind.EveryKeyword or SyntaxKind.IfKeyword or SyntaxKind.InKeyword or SyntaxKind.SomeKeyword or SyntaxKind.AsKeyword =>
                [SyntaxKind.ColonEqualsToken, SyntaxKind.EqualsToken, SyntaxKind.IfKeyword, SyntaxKind.ContainsKeyword, SyntaxKind.OpenParenToken],
            SyntaxKind.PackageKeyword or SyntaxKind.ImportKeyword =>
                [SyntaxKind.ColonEqualsToken, SyntaxKind.EqualsToken, SyntaxKind.OpenParenToken],
            SyntaxKind.NotKeyword or SyntaxKind.AndKeyword or SyntaxKind.OrKeyword =>
                [SyntaxKind.ColonEqualsToken, SyntaxKind.EqualsToken, SyntaxKind.IfKeyword, SyntaxKind.ContainsKeyword],
            SyntaxKind.ContainsKeyword => [SyntaxKind.IfKeyword, SyntaxKind.ContainsKeyword],
            _ => null,
        };
        return followers is not null && (isDefault || followers.Contains(this.Peek(1)));
    }

    // A keyword directly followed by `.` or `[` is a ref head (parser.go isAllowedRefKeyword / scanAheadRef).
    private bool IsRefKeyword() =>
        SyntaxFacts.IsKeyword(this.Kind)
        && this.Peek(1) is SyntaxKind.DotToken or SyntaxKind.OpenBracketToken
        && this.tokens[this.state.Index + 1].LeadingTrivia.Count == 0 && this.Current.TrailingTrivia.Count == 0;

    private bool IsWord(SyntaxKind kind) => kind == SyntaxKind.IdentifierToken || SyntaxFacts.IsKeyword(kind);

    private SyntaxKind Peek(int offset) => this.tokens[Math.Min(this.state.Index + offset, this.tokens.Count - 1)].Kind;

    // No trivia between the previous token and the current one: refs and calls are whitespace-sensitive.
    private bool IsAdjacent() =>
        this.state.Index > 0 && this.Current.LeadingTrivia.Count == 0 && this.tokens[this.state.Index - 1].TrailingTrivia.Count == 0;

    private GreenToken Take()
    {
        // The end-of-file token is only taken by ParseModule; recovery inserts missing tokens before it instead.
        var token = this.Current;
        if (token.Kind != SyntaxKind.EndOfFileToken)
        {
            this.state = this.state with { Index = this.state.Index + 1 };
        }

        return GreenToken.FromLexer(token);
    }

    private GreenNode Expect(SyntaxKind kind, string? note = null) =>
        this.Kind == kind ? this.Take() : GreenToken.Missing(kind, this.Report(this.Illegal(note)));

    // parser.go illegal(): "unexpected <token> <token|keyword>[: note]".
    private string Illegal(string? note)
    {
        if (this.Kind == SyntaxKind.BadToken)
        {
            return "illegal token";
        }

        var type = SyntaxFacts.IsKeyword(this.Kind) ? "keyword" : "token";
        return note is null ? $"unexpected {Display(this.Kind)} {type}" : $"unexpected {Display(this.Kind)} {type}: {note}";
    }

    // One diagnostic per position, like upstream's stop-at-first-error: cascades at the same token are dropped.
    private GreenDiagnostic[]? Report(string message)
    {
        if (this.state.Index <= this.state.LastErrorIndex)
        {
            return null;
        }

        this.state = this.state with { LastErrorIndex = this.state.Index, ErrorCount = this.state.ErrorCount + 1 };
        var token = this.Current;
        return [GreenDiagnostic.ParseError(message, token.Span.Start - token.FullSpan.Start, token.Span.Length)];
    }

    // A term the source lacks: an empty error node before the current token.
    private GreenNode MissingTerm(string message) => new(SyntaxKind.ErrorNode, [], this.Report(message));

    private GreenNode SkipOne(string message)
    {
        var diagnostics = this.Report(message);
        return new GreenNode(SyntaxKind.ErrorNode, [this.Take()], diagnostics);
    }

    private GreenNode SkipWhile(Func<bool> skip, string? message)
    {
        var diagnostics = message is null ? null : this.Report(message);
        var skipped = new List<GreenNode>();
        while (this.Kind != SyntaxKind.EndOfFileToken && (skipped.Count == 0 || skip()))
        {
            skipped.Add(this.Take());
        }

        return new GreenNode(SyntaxKind.ErrorNode, skipped, diagnostics);
    }

    // Recursion guard (architecture.md 1.1.1): a depth counter plus a stack probe, so neither deep input nor a small
    // thread stack can overflow. Past the limit the rest of the module is skipped, as upstream aborts the parse.
    private bool Enter()
    {
        if (this.state.Aborted)
        {
            return false;
        }

        if (this.depth >= this.maxDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return false;
        }

        this.depth++;
        return true;
    }

    private void Leave() => this.depth--;

    private GreenNode Abort()
    {
        var diagnostics = this.state.Aborted ? null : this.Report(DepthExceeded);
        var skipped = new List<GreenNode>();
        while (this.Kind != SyntaxKind.EndOfFileToken)
        {
            skipped.Add(this.Take());
        }

        this.state = this.state with { Aborted = true, LastErrorIndex = this.tokens.Count - 1 };
        return new GreenNode(SyntaxKind.ErrorNode, skipped, diagnostics);
    }

    private State Save() => this.state;

    private void Restore(State saved) => this.state = saved;

    private readonly record struct State(int Index, int LastErrorIndex, int ErrorCount, bool Aborted);
}
