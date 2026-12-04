// -----------------------------------------------------------------------
// <copyright file="ParserSession.Expressions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>Bodies, literals with C-4 precedence (other, not, and, or, with), and terms.</summary>
internal sealed partial class ParserSession
{
    private const int BodySpeculation = 0;
    private const int GroupSpeculation = 1;
    private const int OperandGroupSpeculation = 2;
    private const int InPrecedence = 1;

    // Error-free speculative parses by (token index, kind), so nested `{`/`(` operands are not re-parsed exponentially.
    // A result also depends on the remaining depth budget (architecture.md 1.1.1), so each entry records the depth it
    // was parsed at, how much deeper it went, and whether it hit the limit; see CanReplay.
    private readonly Dictionary<(int Index, int Kind), Speculation> speculations = [];

    // Deepest depth reached, and whether the depth guard refused entry, since the innermost active speculation began.
    private int peakDepth;
    private bool depthLimited;

    private static int Precedence(SyntaxKind kind) => kind switch
    {
        SyntaxKind.AsteriskToken or SyntaxKind.SlashToken or SyntaxKind.PercentToken => 6,
        SyntaxKind.PlusToken or SyntaxKind.MinusToken => 5,
        SyntaxKind.AmpersandToken => 4,
        SyntaxKind.BarToken => 3,
        SyntaxKind.EqualsEqualsToken or SyntaxKind.ExclamationEqualsToken or SyntaxKind.LessThanToken
            or SyntaxKind.LessThanEqualsToken or SyntaxKind.GreaterThanToken or SyntaxKind.GreaterThanEqualsToken => 2,
        SyntaxKind.InKeyword => InPrecedence,
        _ => 0,
    };

    private static bool IsLogical(GreenNode node) => node.Kind switch
    {
        SyntaxKind.LogicalOrExpression or SyntaxKind.LogicalAndExpression or SyntaxKind.NotExpression => true,
        SyntaxKind.ParenthesizedExpression => IsLogical(node.Children[1]),
        _ => false,
    };

    private GreenNode ParseBracedBody() =>
        new(SyntaxKind.BracedBody, [this.Take(), this.ParseQuery(SyntaxKind.CloseBraceToken), this.Expect(SyntaxKind.CloseBraceToken)]);

    /// <summary>Query := Literal ((';' | newline) Literal)*, ended by <paramref name="end"/>.</summary>
    private GreenNode ParseQuery(SyntaxKind end)
    {
        var items = new List<GreenNode>();
        if (this.Kind == end)
        {
            items.Add(this.MissingTerm("found empty body"));
            return new GreenNode(SyntaxKind.Query, items);
        }

        while (true)
        {
            var start = this.state.Index;
            items.Add(this.ParseLiteral());
            if (this.state.Index == start)
            {
                if (this.Kind == end || this.Kind == SyntaxKind.EndOfFileToken)
                {
                    break;
                }

                items.Add(this.SkipOne(this.Illegal(null)));
                continue;
            }

            if (this.Kind == SyntaxKind.SemicolonToken)
            {
                items.Add(this.Take());
                continue;
            }

            if (this.Kind == end || this.Kind == SyntaxKind.EndOfFileToken)
            {
                break;
            }

            if (!this.Current.HasLeadingNewline)
            {
                // Upstream reports this only when nothing failed before.
                var message = this.state.ErrorCount == 0 ? this.Illegal($"expected \\n or ; or {Display(end)}") : null;
                items.Add(this.SkipWhile(
                    () => !this.Current.HasLeadingNewline && this.Kind != SyntaxKind.SemicolonToken && this.Kind != end,
                    message));
            }
        }

        return new GreenNode(SyntaxKind.Query, items);
    }

    /// <summary>Literal := Or ('with' Target 'as' Value)*.</summary>
    private GreenNode ParseLiteral()
    {
        if (!this.EnterTracked())
        {
            return this.Abort();
        }

        try
        {
            var items = new List<GreenNode> { this.ParseLogicalOr() };
            this.ParseWithModifiers(items);
            return new GreenNode(SyntaxKind.Literal, items);
        }
        finally
        {
            this.Leave();
        }
    }

    private void ParseWithModifiers(List<GreenNode> items)
    {
        while (this.Kind == SyntaxKind.WithKeyword && !this.IsRefKeyword())
        {
            items.Add(new GreenNode(SyntaxKind.WithModifier, [
                this.Take(),
                this.StartsTerm() ? this.ParsePostfixTerm() : this.MissingTerm(this.Illegal("expected with target path")),
                this.Expect(SyntaxKind.AsKeyword, "expected as keyword"),
                this.ParseTerm(null),
            ]));
        }
    }

    private GreenNode ParseLogicalOr()
    {
        var left = this.ParseLogicalAnd(inChain: false);
        while (this.Kind == SyntaxKind.OrKeyword)
        {
            left = new GreenNode(SyntaxKind.LogicalOrExpression, [left, this.Take(), this.ParseLogicalAnd(inChain: true)]);
        }

        return left;
    }

    private GreenNode ParseLogicalAnd(bool inChain)
    {
        var left = this.ParseLogicalNot(inChain);
        while (this.Kind == SyntaxKind.AndKeyword)
        {
            left = new GreenNode(SyntaxKind.LogicalAndExpression, [left, this.Take(), this.ParseLogicalNot(inChain: true)]);
        }

        return left;
    }

    private GreenNode ParseLogicalNot(bool inChain)
    {
        // `not.x` is a ref (parser.go parseLiteral: scan ahead for a keyword ref before reading `not`).
        if (this.Kind != SyntaxKind.NotKeyword || this.IsRefKeyword())
        {
            return this.ParseLogicalOperand(inChain, negated: false);
        }

        var not = this.Take();
        if (this.Kind is SyntaxKind.SomeKeyword or SyntaxKind.EveryKeyword)
        {
            var diagnostics = this.Report(this.Illegal($"illegal negation of '{Display(this.Kind)}'"));
            return new GreenNode(SyntaxKind.NotExpression, [not, new GreenNode(SyntaxKind.ErrorNode, [this.ParseExpr()], diagnostics)]);
        }

        return new GreenNode(SyntaxKind.NotExpression, [not, this.ParseLogicalOperand(this.keywords.NotBodies, negated: true)]);
    }

    // Operand := '{' Query '}' | '(' Or ')' | Expr. Braces are a body when they are an operand of and/or/not (C-4),
    // and parens are a group only when they hold a logical expression; otherwise both are read as terms.
    private GreenNode ParseLogicalOperand(bool bodyOperand, bool negated)
    {
        if (!this.EnterTracked())
        {
            return this.Abort();
        }

        try
        {
            if (this.Kind == SyntaxKind.OpenBraceToken && (bodyOperand || this.LogicalActive)
                && this.Speculate(BodySpeculation, this.ParseBracedBody) is { } body
                && (bodyOperand || this.tokens[body.End].Kind is SyntaxKind.AndKeyword or SyntaxKind.OrKeyword))
            {
                this.state = this.state with { Index = body.End };
                return body.Node;
            }

            if (this.Kind == SyntaxKind.OpenParenToken && this.LogicalActive && (!negated || this.keywords.NotBodies))
            {
                var operandContext = bodyOperand || negated;
                if (this.Speculate(
                        operandContext ? OperandGroupSpeculation : GroupSpeculation,
                        () => this.ParseLogicalGroup(operandContext)) is { } group)
                {
                    this.state = this.state with { Index = group.End };
                    return group.Node;
                }
            }

            return this.ParseExpr();
        }
        finally
        {
            this.Leave();
        }
    }

    // parser.go parseLogicalGroup: `(` operand [and/or chain] [with ...] `)`. A single operand carrying `with` is a
    // group only as an operand of and/or/not; anything else is left to the term parser.
    private GreenNode? ParseLogicalGroup(bool operandContext)
    {
        var open = this.Take();
        var inner = this.ParseLogicalOr();
        var logical = IsLogical(inner);
        if (this.Kind == SyntaxKind.WithKeyword)
        {
            var items = new List<GreenNode> { inner };
            this.ParseWithModifiers(items);
            inner = new GreenNode(SyntaxKind.Literal, items);
        }

        if (this.Kind != SyntaxKind.CloseParenToken)
        {
            return null;
        }

        var close = this.Take();
        var withOperand = inner.Kind == SyntaxKind.Literal
            && (operandContext || this.Kind is SyntaxKind.AndKeyword or SyntaxKind.OrKeyword);
        return logical || withOperand ? new GreenNode(SyntaxKind.ParenthesizedExpression, [open, inner, close]) : null;
    }

    private (GreenNode Node, int End)? Speculate(int kind, Func<GreenNode?> parse)
    {
        var saved = this.Save();
        var key = (saved.Index, kind);
        if (this.speculations.TryGetValue(key, out var hit) && this.CanReplay(hit))
        {
            this.peakDepth = Math.Max(this.peakDepth, this.depth + hit.Needed);
            this.depthLimited |= hit.Limited;
        }
        else
        {
            var (outerPeak, outerLimited) = (this.peakDepth, this.depthLimited);
            (this.peakDepth, this.depthLimited) = (this.depth, false);
            var node = parse();
            var ok = node is not null && !node.ContainsErrors;
            hit = new Speculation(ok ? node : null, ok ? this.state.Index : saved.Index, this.depth, this.peakDepth - this.depth, this.depthLimited);
            this.speculations[key] = hit;
            this.Restore(saved);
            this.peakDepth = Math.Max(outerPeak, this.peakDepth);
            this.depthLimited = outerLimited || hit.Limited;
        }

        return hit.Node is null ? null : (hit.Node, hit.End);
    }

    // A cached result is exact at the depth it was parsed at. Elsewhere it is valid only if the depth guard never
    // fired and the subtree still fits the remaining budget; otherwise a real parse would differ, so re-speculate.
    private bool CanReplay(Speculation hit) =>
        hit.Depth == this.depth || (!hit.Limited && this.depth + hit.Needed <= this.maxDepth);

    // Enter() plus bookkeeping of the depth a speculation needs; every depth-guarded parse in the session goes here.
    private bool EnterTracked()
    {
        if (!this.Enter())
        {
            this.depthLimited = true;
            return false;
        }

        this.peakDepth = Math.Max(this.peakDepth, this.depth);
        return true;
    }

    /// <summary>Expr := some | every | Term [(':=' | '=') Term].</summary>
    private GreenNode ParseExpr()
    {
        switch (this.Kind)
        {
            case SyntaxKind.SomeKeyword when !this.IsRefKeyword():
                return this.ParseSome();
            case SyntaxKind.EveryKeyword when !this.IsRefKeyword():
                return this.ParseEvery();
        }

        var left = this.StartsTerm() ? this.ParseBinary(0, keyValue: true) : this.MissingTerm(this.Illegal(null));
        return this.Kind is SyntaxKind.ColonEqualsToken or SyntaxKind.EqualsToken
            ? new GreenNode(SyntaxKind.BinaryExpression, [left, this.Take(), this.ParseTerm(null)])
            : left;
    }

    private GreenNode ParseSome()
    {
        var items = new List<GreenNode> { this.Take(), this.ParseVariables() };
        if (this.Kind == SyntaxKind.InKeyword)
        {
            items.Add(this.Take());
            items.Add(this.ParseTerm(null, InPrecedence + 1));
        }

        return new GreenNode(SyntaxKind.SomeDeclaration, items);
    }

    private GreenNode ParseEvery()
    {
        var note = "expected `x[, y] in xs { ... }` expression";
        return new GreenNode(SyntaxKind.EveryExpression, [
            this.Take(),
            this.ParseVariables(),
            this.Expect(SyntaxKind.InKeyword, note),
            this.ParseTerm(note, InPrecedence + 1),
            this.Kind == SyntaxKind.OpenBraceToken ? this.ParseBracedBody() : this.MissingTerm(this.Illegal("missing body")),
        ]);
    }

    private GreenNode ParseVariables()
    {
        var items = new List<GreenNode> { this.ParseTerm("expected var", InPrecedence + 1) };
        while (this.Kind == SyntaxKind.CommaToken)
        {
            items.Add(this.Take());
            items.Add(this.ParseTerm("expected var", InPrecedence + 1));
        }

        return new GreenNode(SyntaxKind.TermList, items);
    }

    private GreenNode ParseTerm(string? note, int minPrecedence = 0) =>
        this.StartsTerm() ? this.ParseBinary(minPrecedence, keyValue: false) : this.MissingTerm(this.Illegal(note));

    // Infix terms, tightest first: * / %, + -, &, |, relations, in (parser.go parseTermIn..parseTermFactor).
    private GreenNode ParseBinary(int minPrecedence, bool keyValue)
    {
        var left = this.Kind == SyntaxKind.MinusToken
            ? new GreenNode(SyntaxKind.UnaryExpression, [this.Take(), this.StartsTerm() ? this.ParsePostfixTerm() : this.MissingTerm(this.Illegal(null))])
            : this.ParsePostfixTerm();
        return this.ContinueBinary(left, minPrecedence, keyValue);
    }

    // The infix loop of ParseBinary, resumed after an operand the caller has already read.
    private GreenNode ContinueBinary(GreenNode left, int minPrecedence, bool keyValue)
    {
        while (true)
        {
            // `k, v in xs`: a second left-hand side, only where a whole expression is expected.
            if (keyValue && minPrecedence <= InPrecedence && this.Kind == SyntaxKind.CommaToken)
            {
                var saved = this.Save();
                var comma = this.Take();
                var middle = this.ParseTerm(null, InPrecedence + 1);
                if (this.Kind == SyntaxKind.InKeyword && !middle.ContainsErrors)
                {
                    left = new GreenNode(SyntaxKind.BinaryExpression, [left, comma, middle, this.Take(), this.ParseTerm(null, InPrecedence + 1)]);
                    continue;
                }

                this.Restore(saved);
            }

            var precedence = this.IsRefKeyword() ? 0 : Precedence(this.Kind);
            if (precedence == 0 || precedence < minPrecedence)
            {
                return left;
            }

            left = new GreenNode(SyntaxKind.BinaryExpression, [left, this.Take(), this.ParseTerm(null, precedence + 1)]);
        }
    }

    private GreenNode ParsePostfixTerm() => this.ParsePostfix(this.ParsePrimary(), allowCall: true);

    // Ref := Base ('.' word | '[' Term ']')*; Call := Ref '(' Terms ')'. Whitespace ends a ref, as upstream.
    private GreenNode ParsePostfix(GreenNode node, bool allowCall)
    {
        List<GreenNode>? segments = null;
        while (this.IsAdjacent())
        {
            if (this.Kind == SyntaxKind.DotToken)
            {
                var dot = this.Take();
                var name = this.IsWord(this.Kind) && this.IsAdjacent()
                    ? this.Take()
                    : GreenToken.Missing(SyntaxKind.IdentifierToken, this.Report(this.Illegal("expected identifier")));
                (segments ??= [node]).Add(new GreenNode(SyntaxKind.DotRefSegment, [dot, name]));
            }
            else if (this.Kind == SyntaxKind.OpenBracketToken)
            {
                (segments ??= [node]).Add(new GreenNode(SyntaxKind.BracketRefSegment, [
                    this.Take(), this.ParseTerm(null), this.Expect(SyntaxKind.CloseBracketToken)]));
            }
            else if (this.Kind == SyntaxKind.OpenParenToken && allowCall)
            {
                var callee = segments is null ? node : new GreenNode(SyntaxKind.Ref, segments);
                node = new GreenNode(SyntaxKind.Call, [callee, this.ParseDelimitedList(SyntaxKind.ArgumentList, SyntaxKind.CloseParenToken)]);
                segments = null;
            }
            else
            {
                break;
            }
        }

        return segments is null ? node : new GreenNode(SyntaxKind.Ref, segments);
    }

    private bool StartsTerm() => this.Kind switch
    {
        SyntaxKind.IdentifierToken or SyntaxKind.NumberToken or SyntaxKind.StringToken or SyntaxKind.RawStringToken
            or SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword
            or SyntaxKind.TemplateStringToken or SyntaxKind.TemplateStringStartToken
            or SyntaxKind.RawTemplateStringToken or SyntaxKind.RawTemplateStringStartToken
            or SyntaxKind.OpenBracketToken or SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenToken or SyntaxKind.MinusToken => true,

        // `contains` outside rule heads is a plain var (parser.go parseTerm); `.5` is a number.
        SyntaxKind.ContainsKeyword => true,
        SyntaxKind.DotToken => this.Peek(1) == SyntaxKind.NumberToken,
        // `and(a, b)` / `or(a, b)` call the set built-ins (parser.go scanAheadLogicalCall).
        SyntaxKind.AndKeyword or SyntaxKind.OrKeyword => this.Peek(1) == SyntaxKind.OpenParenToken,
        _ => this.IsRefKeyword(),
    };

    private GreenNode ParsePrimary()
    {
        if (!this.EnterTracked())
        {
            return this.Abort();
        }

        try
        {
            switch (this.Kind)
            {
                case var _ when this.IsRefKeyword():
                    return new GreenNode(SyntaxKind.Variable, [this.Take()]);
                case SyntaxKind.DotToken when this.Peek(1) == SyntaxKind.NumberToken:
                    return new GreenNode(SyntaxKind.ScalarLiteral, [this.Take(), this.Take()]);
                case SyntaxKind.StringToken when !this.Current.Diagnostics.Any(d => d.Span is { } s && this.Current.Span.Contains(s.Start))
                    && Lexer.DecodeStringLiteral(this.Current.Text) is null:
                    // parser.go parseString: the scanner skips `\u` digits unchecked; json.Unmarshal rejects them here.
                    var illegal = this.Report($"illegal string literal: {this.Current.Text}");
                    return new GreenNode(SyntaxKind.ScalarLiteral, [this.Take()], illegal);
                case SyntaxKind.NumberToken or SyntaxKind.StringToken or SyntaxKind.RawStringToken
                    or SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword:
                    return new GreenNode(SyntaxKind.ScalarLiteral, [this.Take()]);
                case SyntaxKind.TemplateStringToken or SyntaxKind.RawTemplateStringToken:
                    return new GreenNode(SyntaxKind.TemplateString, [this.Take()]);
                case SyntaxKind.TemplateStringStartToken or SyntaxKind.RawTemplateStringStartToken:
                    return this.ParseTemplate();
                case SyntaxKind.OpenBracketToken:
                    return this.ParseArray();
                case SyntaxKind.OpenBraceToken:
                    return this.ParseBraceTerm();
                case SyntaxKind.OpenParenToken:
                    // parser.go parseTerm: `(` reads parseTermInfixCall, which admits `k, v in xs`.
                    return new GreenNode(SyntaxKind.ParenthesizedExpression, [
                        this.Take(),
                        this.StartsTerm() ? this.ParseBinary(0, keyValue: true) : this.MissingTerm(this.Illegal(null)),
                        this.Kind == SyntaxKind.CloseParenToken
                            ? this.Take()
                            : GreenToken.Missing(SyntaxKind.CloseParenToken, this.Report("non-terminated expression")),
                    ]);
                case var _ when this.StartsTerm():
                    return new GreenNode(SyntaxKind.Variable, [this.Take()]);
                default:
                    return this.MissingTerm(this.Illegal(null));
            }
        }
        finally
        {
            this.Leave();
        }
    }

    private GreenNode ParseTemplate()
    {
        var raw = this.Kind == SyntaxKind.RawTemplateStringStartToken;
        var middle = raw ? SyntaxKind.RawTemplateStringMiddleToken : SyntaxKind.TemplateStringMiddleToken;
        var end = raw ? SyntaxKind.RawTemplateStringEndToken : SyntaxKind.TemplateStringEndToken;
        var items = new List<GreenNode> { this.Take() };
        while (true)
        {
            // parser.go parseTemplateStringParts: each expression is a literal (`{a with input as x}`).
            var expression = this.Kind == middle || this.Kind == end
                ? this.MissingTerm("empty template-string expression")
                : this.ParseLiteral();
            items.Add(new GreenNode(SyntaxKind.TemplateInterpolation, [expression]));
            if (this.Kind == middle)
            {
                items.Add(this.Take());
                continue;
            }

            items.Add(this.Kind == end ? this.Take() : GreenToken.Missing(end, this.Report("expected } to end template string expression")));
            return new GreenNode(SyntaxKind.TemplateString, items);
        }
    }

    // '[' ']' | '[' Term '|' Query ']' | '[' Terms ']'. The head is read once and never re-parsed: a plain array
    // resumes the infix loop after it, so nested heads such as `[[[1]+1]+1]` cost linear, not exponential, time.
    private GreenNode ParseArray()
    {
        const SyntaxKind Close = SyntaxKind.CloseBracketToken;
        var open = this.Take();
        if (this.Kind == Close)
        {
            return new GreenNode(SyntaxKind.ArrayLiteral, [open, this.Take()]);
        }

        if (!this.StartsTerm())
        {
            return new GreenNode(SyntaxKind.ArrayLiteral, [open, this.ParseTermList(Close, null), this.Expect(Close)]);
        }

        var head = this.ParseBinary(int.MaxValue, keyValue: false);
        if (this.TryParseComprehension(head, Close) is { } comprehension)
        {
            return new GreenNode(SyntaxKind.ArrayComprehension, [open, head, .. comprehension, this.Expect(Close)]);
        }

        return new GreenNode(SyntaxKind.ArrayLiteral, [
            open, this.ParseTermList(Close, this.ContinueBinary(head, 0, keyValue: false)), this.Expect(Close)]);
    }

    // After a clean head at '|', reads '|' Query. Otherwise (or when upstream would re-read the input as a plain
    // collection) leaves the position just after the head so the caller can resume the infix loop from it.
    private GreenNode[]? TryParseComprehension(GreenNode head, SyntaxKind close)
    {
        if (this.Kind != SyntaxKind.BarToken || head.ContainsErrors)
        {
            return null;
        }

        var afterHead = this.Save();
        var bar = this.Take();
        if (this.TryParseComprehensionBody(close) is { } body)
        {
            return [bar, body];
        }

        this.Restore(afterHead);
        return null;
    }

    // '{' '}' (empty object) | set / object literals | set / object comprehensions. Like ParseArray, the key and value
    // are read once; the fallback resumes the infix loop after them instead of re-parsing.
    private GreenNode ParseBraceTerm()
    {
        const SyntaxKind Close = SyntaxKind.CloseBraceToken;
        var open = this.Take();
        if (this.Kind == Close)
        {
            return new GreenNode(SyntaxKind.ObjectLiteral, [open, this.Take()]);
        }

        if (!this.StartsTerm())
        {
            var missing = this.MissingTerm(this.Illegal(null));
            return this.Kind == SyntaxKind.ColonToken
                ? this.ParseObject(open, new GreenNode(SyntaxKind.ObjectEntry, [missing, this.Take(), this.ParseTerm(null)]))
                : new GreenNode(SyntaxKind.SetLiteral, [open, this.ParseTermList(Close, missing), this.Expect(Close)]);
        }

        var head = this.ParseBinary(int.MaxValue, keyValue: false);
        if (this.TryParseComprehension(head, Close) is { } setComprehension)
        {
            return new GreenNode(SyntaxKind.SetComprehension, [open, head, .. setComprehension, this.Expect(Close)]);
        }

        var first = this.ContinueBinary(head, 0, keyValue: false);
        if (this.Kind != SyntaxKind.ColonToken)
        {
            return new GreenNode(SyntaxKind.SetLiteral, [open, this.ParseTermList(Close, first), this.Expect(Close)]);
        }

        var colon = this.Take();
        if (!this.StartsTerm())
        {
            return this.ParseObject(open, new GreenNode(SyntaxKind.ObjectEntry, [first, colon, this.MissingTerm(this.Illegal(null))]));
        }

        var value = this.ParseBinary(int.MaxValue, keyValue: false);
        if (first == head && !value.ContainsErrors && this.TryParseComprehension(head, Close) is { } objectComprehension)
        {
            return new GreenNode(SyntaxKind.ObjectComprehension, [open, head, colon, value, .. objectComprehension, this.Expect(Close)]);
        }

        return this.ParseObject(open, new GreenNode(SyntaxKind.ObjectEntry, [first, colon, this.ContinueBinary(value, 0, keyValue: false)]));
    }

    private GreenNode ParseObject(GreenNode open, GreenNode first)
    {
        const SyntaxKind Close = SyntaxKind.CloseBraceToken;
        var items = new List<GreenNode> { first };
        while (true)
        {
            if (this.Kind != SyntaxKind.CommaToken)
            {
                if (this.Kind != Close)
                {
                    items.Add(this.MissingTerm(this.Illegal($"expected \",\" or \"{Display(Close)}\"")));
                }

                break;
            }

            items.Add(this.Take());
            if (this.Kind is Close or SyntaxKind.EndOfFileToken)
            {
                break;
            }

            var key = this.ParseTerm(null);
            items.Add(new GreenNode(SyntaxKind.ObjectEntry, [key, this.Expect(SyntaxKind.ColonToken, "expected \":\""), this.ParseTerm(null)]));
        }

        return new GreenNode(SyntaxKind.ObjectLiteral, [open, new GreenNode(SyntaxKind.TermList, items), this.Expect(Close)]);
    }

    private GreenNode ParseDelimitedList(SyntaxKind kind, SyntaxKind close) =>
        new(kind, [this.Take(), this.ParseTermList(close, null), this.Expect(close)]);

    // Terms separated by commas; a trailing comma is allowed. `first` is a term already read by the caller.
    private GreenNode ParseTermList(SyntaxKind close, GreenNode? first)
    {
        var items = new List<GreenNode>();
        if (first is not null)
        {
            items.Add(first);
        }

        var expectTerm = first is null;
        while (true)
        {
            if (expectTerm)
            {
                if (this.Kind == close || this.Kind == SyntaxKind.EndOfFileToken)
                {
                    break;
                }

                items.Add(this.ParseTerm(null));
                expectTerm = false;
            }
            else if (this.Kind == SyntaxKind.CommaToken)
            {
                items.Add(this.Take());
                expectTerm = true;
            }
            else
            {
                if (this.Kind != close)
                {
                    items.Add(this.MissingTerm(this.Illegal($"expected \",\" or \"{Display(close)}\"")));
                }

                break;
            }
        }

        return new GreenNode(SyntaxKind.TermList, items);
    }

    /// <summary>A cached speculation: its error-free node (or null) and end index, the depth it ran at, the extra depth
    /// it entered, and whether the depth guard refused entry during it.</summary>
    private readonly record struct Speculation(GreenNode? Node, int End, int Depth, int Needed, bool Limited);
}
