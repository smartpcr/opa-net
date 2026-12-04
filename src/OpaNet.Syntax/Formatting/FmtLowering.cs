// -----------------------------------------------------------------------
// <copyright file="FmtLowering.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

/// <summary>
/// Lowers the lossless green tree into the formatter model, reproducing the locations upstream's parser assigns
/// (the formatter's layout decisions are driven by those rows and texts).
/// </summary>
internal sealed class FmtLowering
{
    private readonly SourceText source;
    private readonly bool notBodies;
    private int wildcards;

    private FmtLowering(SyntaxTree tree)
    {
        this.source = tree.Source;
        this.notBodies = tree.Keywords?.NotBodies ?? tree.EffectiveVersion == RegoVersion.V2;
    }

    public static FModule Lower(SyntaxTree tree)
    {
        var lowering = new FmtLowering(tree);
        var module = lowering.LowerModule(new Nd(tree.GreenRoot, 0));
        module.RegoV2Imported = tree.Keywords?.HasRegoV2Import ?? false;
        module.Baseline = tree.Options.Baseline;
        return module;
    }

    private FModule LowerModule(Nd root)
    {
        FModule? module = null;
        var comments = new List<FComment>();
        foreach (var item in root.Children)
        {
            if (item.Kind == SyntaxKind.EndOfFileToken)
            {
                continue;
            }

            switch (item.Kind)
            {
                case SyntaxKind.PackageDeclaration:
                    if (module is not null)
                    {
                        throw Unsupported("multiple package declarations");
                    }

                    module = new FModule
                    {
                        PackageLoc = this.Loc(item),
                        PackagePath = this.RefItems(this.LowerTerm(item.Child(1))),
                    };
                    break;
                case SyntaxKind.ImportDeclaration:
                    var import = new FImport { Loc = this.Loc(item), Path = this.LowerTerm(item.Child(1)) };
                    if (item.Count > 2)
                    {
                        import.Alias = item.Child(3).Child(0).Text;
                    }

                    (module ?? throw Unsupported("import before package")).Imports.Add(import);
                    break;
                case SyntaxKind.Rule:
                    (module ?? throw Unsupported("rule before package")).Rules.Add(this.LowerRule(item));
                    break;
                default:
                    throw Unsupported(item.Kind.ToString());
            }
        }

        if (module is null)
        {
            throw Unsupported("missing package");
        }

        this.CollectComments(root, module.Comments);
        return module;
    }

    private void CollectComments(Nd root, List<FComment> comments)
    {
        var pos = 0;
        foreach (var token in root.Green.DescendantTokens())
        {
            pos = this.CollectTrivia(token.LeadingTrivia, pos, comments);
            pos += token.Text.Length;
            pos = this.CollectTrivia(token.TrailingTrivia, pos, comments);
        }
    }

    private int CollectTrivia(IReadOnlyList<GreenTrivia> trivia, int pos, List<FComment> comments)
    {
        foreach (var t in trivia)
        {
            if (t.Kind == SyntaxKind.CommentTrivia)
            {
                comments.Add(new FComment(t.Text[1..], this.Loc(pos, pos + t.Text.Length)));
            }

            pos += t.Text.Length;
        }

        return pos;
    }

    // ---------------------------------------------------------------- rules

    private FRule LowerRule(Nd rule)
    {
        var i = 0;
        var isDefault = rule.Child(0).Kind == SyntaxKind.DefaultKeyword;
        if (isDefault)
        {
            i++;
        }

        var headNode = rule.Child(i++);
        Nd? bodyNode = null;
        if (i < rule.Count && rule.Child(i).Kind == SyntaxKind.RuleBody)
        {
            bodyNode = rule.Child(i++);
        }

        var elses = new List<Nd>();
        for (; i < rule.Count; i++)
        {
            if (rule.Child(i).Kind != SyntaxKind.ElseClause)
            {
                throw Unsupported("chained rule bodies");
            }

            elses.Add(rule.Child(i));
        }

        var head = this.LowerHead(headNode, out var hasOp);
        var ruleEnd = elses.Count > 0 ? elses[^1].End : bodyNode?.End ?? headNode.End;

        if (bodyNode is null && elses.Count == 0)
        {
            return this.LowerBodilessRule(rule, headNode, head, hasOp, isDefault);
        }

        var result = new FRule
        {
            Loc = this.Loc(rule.Start, ruleEnd),
            Head = head,
            Default = isDefault,
        };
        this.CompleteHead(head);
        result.Body = bodyNode is null ? [this.TrueExpr(result.Loc)] : this.LowerRuleBody(bodyNode.Value);

        var current = result;
        for (var e = 0; e < elses.Count; e++)
        {
            current.Else = this.LowerElse(elses[e], elses[^1].End, head);
            current = current.Else;
        }

        return result;
    }

    private FRule LowerBodilessRule(Nd rule, Nd headNode, FHead head, bool hasOp, bool isDefault)
    {
        if (isDefault)
        {
            var loc = this.Loc(rule.Start, rule.End);
            this.CompleteHead(head);
            return new FRule { Loc = loc, Head = head, Default = true, Body = [this.TrueExpr(loc)] };
        }

        if (head.Key is not null && head.Value is null)
        {
            // `p contains x`: the rule location is the head's.
            return new FRule { Loc = head.Loc, Head = head, Body = [this.TrueExpr(head.Loc)] };
        }

        // Upstream parses a bodiless rule as an expression statement and converts it, so the rule and head share
        // the expression's location.
        var exprLoc = this.Loc(headNode);
        var r = new FRule { Loc = exprLoc, Head = head, Body = [this.TrueExpr(exprLoc)] };
        if (hasOp)
        {
            head.Loc = exprLoc;
            if (head.Args.Count == 0 && head.Reference.Count == 2)
            {
                head.Key = head.Reference[1];
            }

            return r;
        }

        if (head.Args.Count > 0)
        {
            // `f(1)`: the head location is the operator's and the generated value shares it.
            head.Loc = this.Loc(headNode.Child(0));
            head.Value = new FTerm(FTermKind.Bool, head.Loc) { Value = "true" };
            return r;
        }

        if (head.Reference.Count == 2)
        {
            head.Loc = exprLoc;
            head.Key = head.Reference[1];
            head.Reference = [head.Reference[0]];
            return r;
        }

        head.Loc = exprLoc;
        head.Value = new FTerm(FTermKind.Bool, head.Loc) { Value = "true" };
        return r;
    }

    private FHead LowerHead(Nd headNode, out bool hasOp)
    {
        hasOp = false;
        var refTerm = this.LowerTerm(headNode.Child(0));
        var head = new FHead
        {
            Loc = this.Loc(headNode),
            Reference = this.RefItems(refTerm),
        };
        head.Name = head.Reference[0].Value;
        var i = 1;
        if (i < headNode.Count && headNode.Child(i).Kind == SyntaxKind.RuleArguments)
        {
            head.Args = this.LowerTermList(headNode.Child(i).Child(1));
            i++;
        }

        if (i < headNode.Count)
        {
            var op = headNode.Child(i);
            var term = this.LowerTerm(headNode.Child(i + 1));
            if (op.Kind == SyntaxKind.ContainsKeyword)
            {
                head.Key = term;
            }
            else
            {
                hasOp = true;
                head.Assign = op.Kind == SyntaxKind.ColonEqualsToken;
                head.Value = term;
            }
        }

        return head;
    }

    // Applies upstream's head completion for rules with bodies.
    private void CompleteHead(FHead head)
    {
        if (head.Key is not null)
        {
            return;
        }

        if (head.Reference.Count == 2)
        {
            var v = head.Reference[1];
            if ((!IsGround(v) || v.Kind == FTermKind.Ref) && head.Args.Count == 0)
            {
                head.Key = v;
            }

            head.Value ??= this.GeneratedTrue(head.Loc);
            return;
        }

        head.Value ??= this.GeneratedTrue(head.Loc);
    }

    // Upstream's BooleanTerm(true).SetLocation(head.Location): the generated value shares the head's location.
    private FTerm GeneratedTrue(FLoc headLoc) => new(FTermKind.Bool, headLoc) { Value = "true" };

    private FRule LowerElse(Nd clause, int chainEnd, FHead parentHead)
    {
        var elseTok = clause.Child(0);
        var head = parentHead.Copy();
        head.Key = null;
        var i = 1;
        if (i < clause.Count && clause.Child(i).Kind is SyntaxKind.ColonEqualsToken or SyntaxKind.EqualsToken)
        {
            var valueNode = clause.Child(i + 1);
            head.Value = this.LowerTerm(valueNode);
            head.Loc = this.Loc(elseTok.Start, valueNode.End);
            i += 2;
        }
        else
        {
            head.Loc = this.Loc(elseTok);
            head.Value = new FTerm(FTermKind.Bool, head.Loc.Copy()) { Value = "true" };
        }

        var rule = new FRule { Loc = this.Loc(elseTok.Start, chainEnd), Head = head };
        if (i < clause.Count)
        {
            var bodyNode = clause.Child(i);
            rule.Body = this.LowerRuleBody(bodyNode);
            if (bodyNode.Child(bodyNode.Count - 1).Kind != SyntaxKind.BracedBody)
            {
                SetLocRecursive(rule.Body[0], rule.Loc);
            }
        }
        else
        {
            rule.Body = [this.TrueExpr(rule.Loc)];
        }

        return rule;
    }

    private FExpr TrueExpr(FLoc loc) => new(FExprKind.Term, loc) { Term = new FTerm(FTermKind.Bool, loc) { Value = "true" } };

    private List<FExpr> LowerRuleBody(Nd body)
    {
        // RuleBody = [if, Literal | BracedBody] or [BracedBody].
        var last = body.Child(body.Count - 1);
        if (last.Kind == SyntaxKind.BracedBody)
        {
            return this.LowerQuery(last.Child(1));
        }

        return [this.LowerLiteral(last)];
    }

    private static void SetLocRecursive(FExpr expr, FLoc loc)
    {
        expr.Loc = loc;
        if (expr.NodeLoc is not null)
        {
            expr.NodeLoc = loc;
        }

        if (expr.Term is not null)
        {
            SetLocRecursive(expr.Term, loc);
        }

        foreach (var t in expr.Terms)
        {
            SetLocRecursive(t, loc);
        }

        foreach (var w in expr.Withs)
        {
            SetLocRecursive(w.Target, loc);
            SetLocRecursive(w.Value, loc);
        }

        foreach (var t in new[] { expr.EveryKey, expr.EveryValue, expr.EveryDomain })
        {
            if (t is not null)
            {
                SetLocRecursive(t, loc);
            }
        }

        foreach (var e in expr.Body.Concat(expr.Rhs))
        {
            SetLocRecursive(e, loc);
        }
    }

    private static void SetLocRecursive(FTerm term, FLoc loc)
    {
        term.Loc = loc;
        foreach (var t in term.Items)
        {
            SetLocRecursive(t, loc);
        }

        foreach (var (k, v) in term.Pairs)
        {
            SetLocRecursive(k, loc);
            SetLocRecursive(v, loc);
        }

        if (term.Head is not null)
        {
            SetLocRecursive(term.Head, loc);
        }

        if (term.Tail is not null)
        {
            SetLocRecursive(term.Tail, loc);
        }

        foreach (var e in term.Body)
        {
            SetLocRecursive(e, loc);
        }
    }

    // ---------------------------------------------------------------- expressions

    private List<FExpr> LowerQuery(Nd query)
    {
        var body = new List<FExpr>();
        foreach (var child in query.Children)
        {
            if (child.Kind == SyntaxKind.Literal)
            {
                body.Add(this.LowerLiteral(child));
            }
            else if (child.Kind is not SyntaxKind.SemicolonToken)
            {
                throw Unsupported(child.Kind.ToString());
            }
        }

        return body;
    }

    private FExpr LowerLiteral(Nd literal)
    {
        var loc = this.Loc(literal);
        var expr = this.LowerX(literal.Child(0));
        for (var i = 1; i < literal.Count; i++)
        {
            expr.Withs.Add(this.LowerWith(literal.Child(i)));
        }

        expr.Loc = loc;
        if (expr.Kind == FExprKind.Not && !expr.Explicit && expr.NodeLoc is not null && this.notBodies)
        {
            foreach (var inner in expr.Body)
            {
                inner.Loc = loc;
            }
        }

        return expr;
    }

    private FWith LowerWith(Nd with) =>
        new(this.LowerTerm(with.Child(1)), this.LowerTerm(with.Child(3)), this.Loc(with));

    private FExpr LowerX(Nd x)
    {
        switch (x.Kind)
        {
            case SyntaxKind.SomeDeclaration:
                return this.LowerSome(x);
            case SyntaxKind.EveryExpression:
                return this.LowerEvery(x);
            case SyntaxKind.NotExpression:
                return this.LowerNot(x);
            case SyntaxKind.LogicalAndExpression:
            case SyntaxKind.LogicalOrExpression:
                return this.LowerLogical(x);
            case SyntaxKind.ParenthesizedExpression when IsLogicalGroup(x):
                var (body, _, _) = this.LowerOperand(x);
                return body[0];
            default:
                return this.TermExpr(this.LowerTerm(x), this.Loc(x));
        }
    }

    private FExpr TermExpr(FTerm term, FLoc loc) =>
        term.Kind == FTermKind.Call
            ? new FExpr(FExprKind.Call, loc) { Terms = term.Items }
            : new FExpr(FExprKind.Term, loc) { Term = term };

    private FExpr LowerSome(Nd some)
    {
        var expr = new FExpr(FExprKind.Some, this.Loc(some)) { NodeLoc = this.Loc(some.Child(0)) };
        var operand = some.Child(1);
        if (some.Count > 2)
        {
            // `some x in xs` / `some k, v in xs`: one member call symbol.
            var vars = this.LowerTermList(operand);
            var domain = this.LowerTerm(some.Child(3));
            var op = this.Loc(some.Child(2));
            var name = vars.Count == 1 ? "member_2" : "member_3";
            var call = new FTerm(FTermKind.Call, this.Loc(operand.Start, some.End))
            {
                Items = [FTerm.RefOf(op, FTerm.Var("internal", op), FTerm.Str(name, op)), .. vars, domain],
            };
            call.Loc.Row = vars[0].Loc.Row;
            call.Loc.Col = vars[0].Loc.Col;
            expr.Terms = [call];
        }
        else
        {
            expr.Terms = this.LowerTermList(operand);
        }

        return expr;
    }

    private FExpr LowerEvery(Nd every)
    {
        var vars = this.LowerTermList(every.Child(1));
        var expr = new FExpr(FExprKind.Every, this.Loc(every))
        {
            NodeLoc = this.Loc(every.Child(0)),
            EveryKey = vars.Count == 2 ? vars[0] : null,
            EveryValue = vars[^1],
            EveryDomain = this.LowerTerm(every.Child(3)),
            Body = this.LowerQuery(every.Child(4).Child(1)),
        };
        return expr;
    }

    private FExpr LowerNot(Nd not)
    {
        var operand = not.Child(1);
        var span = this.Loc(not);
        if (operand.Kind == SyntaxKind.BracedBody)
        {
            return new FExpr(FExprKind.Not, span) { NodeLoc = span, Explicit = true, Body = this.LowerQuery(operand.Child(1)) };
        }

        if (operand.Kind == SyntaxKind.ParenthesizedExpression && IsLogicalGroup(operand))
        {
            var (body, _, _) = this.LowerOperand(operand);
            return new FExpr(FExprKind.Not, span) { NodeLoc = span, Body = body };
        }

        var inner = this.LowerX(operand);
        if (this.notBodies)
        {
            return new FExpr(FExprKind.Not, span) { NodeLoc = span, Body = [inner] };
        }

        inner.Negated = true;
        return inner;
    }

    private static bool IsLogicalGroup(Nd paren) =>
        paren.Count == 3 && (paren.Child(1).Kind is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.Literal
            || (paren.Child(1).Kind == SyntaxKind.ParenthesizedExpression && IsLogicalGroup(paren.Child(1))));

    private FExpr LowerLogical(Nd node)
    {
        var (lhs, lhsExplicit, lhsLoc) = this.LowerOperand(node.Child(0));
        var (rhs, rhsExplicit, _) = this.LowerOperand(node.Child(2));
        var nodeLoc = this.Loc(lhsLoc.Offset, node.End);
        nodeLoc.Row = lhsLoc.Row;
        nodeLoc.Col = lhsLoc.Col;
        var kind = node.Kind == SyntaxKind.LogicalAndExpression ? FExprKind.And : FExprKind.Or;
        return new FExpr(kind, nodeLoc)
        {
            NodeLoc = nodeLoc,
            Body = lhs,
            Rhs = rhs,
            Explicit = lhsExplicit,
            ExplicitRhs = rhsExplicit,
        };
    }

    private (List<FExpr> Body, bool Explicit, FLoc Loc) LowerOperand(Nd operand)
    {
        switch (operand.Kind)
        {
            case SyntaxKind.BracedBody:
                return (this.LowerQuery(operand.Child(1)), true, this.Loc(operand.Child(0)));
            case SyntaxKind.ParenthesizedExpression when IsLogicalGroup(operand):
                var inner = operand.Child(1);
                if (inner.Kind == SyntaxKind.ParenthesizedExpression)
                {
                    var (nested, _, _) = this.LowerOperand(inner);
                    return (nested, false, this.Loc(operand));
                }

                var expr = inner.Kind == SyntaxKind.Literal ? this.LowerLiteral(inner) : this.LowerLogical(inner);
                return ([expr], false, this.Loc(operand));
            case SyntaxKind.LogicalAndExpression:
            case SyntaxKind.LogicalOrExpression:
                var logical = this.LowerLogical(operand);
                return ([logical], false, logical.Loc);
            default:
                var loc = this.Loc(operand);
                var x = this.LowerX(operand);
                x.Loc = loc;
                return ([x], false, loc);
        }
    }

    // ---------------------------------------------------------------- terms

    private List<FTerm> LowerTermList(Nd list) =>
        [.. list.Children.Where(c => c.Kind != SyntaxKind.CommaToken).Select(this.LowerTerm)];

    private List<FTerm> RefItems(FTerm term) => term.Kind == FTermKind.Ref ? term.Items : [term];

    private FTerm LowerVar(Nd node)
    {
        var token = node.Kind == SyntaxKind.Variable ? node.Child(0) : node;
        var name = token.Text;
        if (name == "_")
        {
            name = "$" + this.wildcards++;
        }

        return FTerm.Var(name, this.Loc(token));
    }

    private FTerm LowerTerm(Nd n)
    {
        var loc = this.Loc(n);
        switch (n.Kind)
        {
            case SyntaxKind.Variable:
                var v = this.LowerVar(n);
                return v.Value is "input" or "data" ? FTerm.RefOf(v.Loc, v) : v;
            case SyntaxKind.ScalarLiteral:
                return this.LowerScalar(n, loc);
            case SyntaxKind.UnaryExpression:
                var operand = n.Child(1);
                if (operand.Kind == SyntaxKind.ScalarLiteral && operand.Child(0).Kind is SyntaxKind.NumberToken or SyntaxKind.DotToken)
                {
                    return new FTerm(FTermKind.Number, loc) { Value = "-" + operand.FullTextTrimmed(this.source) };
                }

                var minusLoc = this.Loc(n.Child(0));
                var zero = new FTerm(FTermKind.Number, minusLoc) { Value = "0" };
                return new FTerm(FTermKind.Call, loc) { Items = [OpRef("minus", minusLoc), zero, this.LowerTerm(operand)] };
            case SyntaxKind.ParenthesizedExpression:
                var inner = this.LowerTerm(n.Child(1));
                inner.Loc.Text = loc.Text;
                return inner;
            case SyntaxKind.Ref:
                return this.LowerRef(n, loc);
            case SyntaxKind.Call:
                return this.LowerCall(n, loc);
            case SyntaxKind.BinaryExpression:
                return this.LowerBinary(n, loc);
            case SyntaxKind.ArrayLiteral:
                return new FTerm(FTermKind.Array, loc) { Items = n.Count == 3 ? this.LowerTermList(n.Child(1)) : [] };
            case SyntaxKind.SetLiteral:
                var set = new FTerm(FTermKind.Set, loc);
                foreach (var item in this.LowerTermList(n.Child(1)).Where(item => !set.Items.Any(seen => TermEquals(seen, item))))
                {
                    set.Items.Add(item);
                }

                return set;
            case SyntaxKind.ObjectLiteral:
                var obj = new FTerm(FTermKind.Object, loc);
                if (n.Count == 3)
                {
                    foreach (var entry in n.Child(1).Children.Where(c => c.Kind == SyntaxKind.ObjectEntry))
                    {
                        // Upstream's Object.Insert keeps the first key's position and the last value.
                        var key = this.LowerTerm(entry.Child(0));
                        var value = this.LowerTerm(entry.Child(2));
                        var at = obj.Pairs.FindIndex(p => TermEquals(p.Key, key));
                        if (at < 0)
                        {
                            obj.Pairs.Add((key, value));
                        }
                        else
                        {
                            obj.Pairs[at] = (obj.Pairs[at].Key, value);
                        }
                    }
                }

                return obj;
            case SyntaxKind.ArrayComprehension:
            case SyntaxKind.SetComprehension:
                return new FTerm(n.Kind == SyntaxKind.ArrayComprehension ? FTermKind.ArrayCompr : FTermKind.SetCompr, loc)
                {
                    Head = this.LowerTerm(n.Child(1)),
                    Body = this.LowerQuery(n.Child(3)),
                };
            case SyntaxKind.ObjectComprehension:
                return new FTerm(FTermKind.ObjectCompr, loc)
                {
                    Head = this.LowerTerm(n.Child(1)),
                    Tail = this.LowerTerm(n.Child(3)),
                    Body = this.LowerQuery(n.Child(5)),
                };
            case SyntaxKind.TemplateString:
                return this.LowerTemplate(n, loc);
            default:
                throw Unsupported(n.Kind.ToString());
        }
    }

    // parser.go parseTemplateStringParts: non-empty string parts, scalar interpolations folded to terms, other
    // interpolations kept as expressions.
    private FTerm LowerTemplate(Nd n, FLoc loc)
    {
        var first = n.Child(0);
        var raw = first.Kind is SyntaxKind.RawTemplateStringToken or SyntaxKind.RawTemplateStringStartToken;
        var template = new FTerm(FTermKind.Template, loc) { MultiLine = raw };
        foreach (var child in n.Children)
        {
            if (child.Kind != SyntaxKind.TemplateInterpolation)
            {
                var text = child.Text.StartsWith('$') ? child.Text[1..] : child.Text;
                var value = TemplatePartValue(text, raw) ?? throw Unsupported("illegal template-string part");
                if (value.Length > 0)
                {
                    template.Parts.Add(FTerm.Str(value, this.Loc(child)));
                }

                continue;
            }

            var expr = this.LowerLiteral(child.Child(0));
            var commentAfterBrace = HasComment(PreviousToken(n, child).TrailingTrivia)
                || HasComment(child.Green.DescendantTokens().First().LeadingTrivia);
            if (expr is { Kind: FExprKind.Term, Term.Kind: FTermKind.String or FTermKind.Number or FTermKind.Bool or FTermKind.Null }
                && !commentAfterBrace)
            {
                template.Parts.Add(expr.Term);
            }
            else
            {
                template.Parts.Add(expr);
            }
        }

        return template;
    }

    private static GreenToken PreviousToken(Nd parent, Nd child)
    {
        GreenToken? previous = null;
        foreach (var c in parent.Children)
        {
            if (c.Pos == child.Pos)
            {
                break;
            }

            previous = c.Green.DescendantTokens().LastOrDefault() ?? previous;
        }

        return previous ?? throw Unsupported("template interpolation without a preceding part");
    }

    private static bool HasComment(IReadOnlyList<GreenTrivia> trivia) => trivia.Any(t => t.Kind == SyntaxKind.CommentTrivia);

    // The scanner drops the backslash of `\{`; quoted parts are then JSON-unescaped (parser.go templateStringPartToStringLiteral).
    private static string? TemplatePartValue(string lit, bool raw)
    {
        var inner = lit[1..^1];
        var unescaped = new System.Text.StringBuilder(inner.Length);
        for (var i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '\\' && i + 1 < inner.Length)
            {
                if (inner[i + 1] == '{')
                {
                    unescaped.Append('{');
                    i++;
                    continue;
                }

                if (!raw)
                {
                    unescaped.Append(inner, i, 2);
                    i++;
                    continue;
                }
            }

            unescaped.Append(inner[i]);
        }

        var s = unescaped.ToString();
        return raw || !s.Contains('\\', StringComparison.Ordinal) ? s : Lexer.DecodeStringLiteral("\"" + s + "\"");
    }

    private FTerm LowerScalar(Nd n, FLoc loc)
    {
        var token = n.Child(0);
        switch (token.Kind)
        {
            case SyntaxKind.NullKeyword:
                return new FTerm(FTermKind.Null, loc) { Value = "null" };
            case SyntaxKind.TrueKeyword:
            case SyntaxKind.FalseKeyword:
                return FTerm.Bool(token.Kind == SyntaxKind.TrueKeyword, loc);
            case SyntaxKind.StringToken:
            case SyntaxKind.RawStringToken:
                return FTerm.Str(Lexer.DecodeStringLiteral(token.Text) ?? throw Unsupported("bad string"), loc);
            case SyntaxKind.NumberToken:
            case SyntaxKind.DotToken:
                return new FTerm(FTermKind.Number, loc) { Value = loc.Text };
            default:
                throw Unsupported(token.Kind.ToString());
        }
    }

    private FTerm LowerRef(Nd n, FLoc loc)
    {
        var baseNode = n.Child(0);
        var items = new List<FTerm> { baseNode.Kind == SyntaxKind.Variable ? this.LowerVar(baseNode) : this.LowerTerm(baseNode) };
        for (var i = 1; i < n.Count; i++)
        {
            var seg = n.Child(i);
            items.Add(seg.Kind == SyntaxKind.DotRefSegment
                ? FTerm.Str(seg.Child(1).Text, this.Loc(seg.Child(1)))
                : this.LowerTerm(seg.Child(1)));
        }

        return new FTerm(FTermKind.Ref, loc) { Items = items };
    }

    private FTerm LowerCall(Nd n, FLoc loc)
    {
        var callee = n.Child(0);
        var args = n.Child(1);
        var argTerms = args.Count == 3 ? this.LowerTermList(args.Child(1)) : [];
        var calleeLoc = this.Loc(callee);
        if (callee.Kind == SyntaxKind.Variable && callee.Child(0).Text == "set" && argTerms.Count == 0)
        {
            return new FTerm(FTermKind.Set, loc);
        }

        var op = callee.Kind == SyntaxKind.Variable
            ? FTerm.RefOf(calleeLoc, this.LowerVar(callee))
            : this.LowerTerm(callee);
        if (op.Kind != FTermKind.Ref)
        {
            throw Unsupported("call operator");
        }

        return new FTerm(FTermKind.Call, loc) { Items = [op, .. argTerms] };
    }

    private FTerm LowerBinary(Nd n, FLoc loc)
    {
        if (n.Count == 5)
        {
            var inLoc = this.Loc(n.Child(3));
            return new FTerm(FTermKind.Call, loc)
            {
                Items = [MemberRef(FmtNames.Member3, inLoc), this.LowerTerm(n.Child(0)), this.LowerTerm(n.Child(2)), this.LowerTerm(n.Child(4))],
            };
        }

        var opNode = n.Child(1);
        var opLoc = this.Loc(opNode);
        var lhs = this.LowerTerm(n.Child(0));
        var rhs = this.LowerTerm(n.Child(2));
        var op = opNode.Kind switch
        {
            SyntaxKind.InKeyword => MemberRef(FmtNames.Member2, opLoc),
            SyntaxKind.EqualsToken => OpRef("eq", opLoc),
            SyntaxKind.ColonEqualsToken => OpRef("assign", opLoc),
            SyntaxKind.EqualsEqualsToken => OpRef("equal", opLoc),
            SyntaxKind.ExclamationEqualsToken => OpRef("neq", opLoc),
            SyntaxKind.LessThanToken => OpRef("lt", opLoc),
            SyntaxKind.LessThanEqualsToken => OpRef("lte", opLoc),
            SyntaxKind.GreaterThanToken => OpRef("gt", opLoc),
            SyntaxKind.GreaterThanEqualsToken => OpRef("gte", opLoc),
            SyntaxKind.PlusToken => OpRef("plus", opLoc),
            SyntaxKind.MinusToken => OpRef("minus", opLoc),
            SyntaxKind.AsteriskToken => OpRef("mul", opLoc),
            SyntaxKind.SlashToken => OpRef("div", opLoc),
            SyntaxKind.PercentToken => OpRef("rem", opLoc),
            SyntaxKind.AmpersandToken => OpRef("and", opLoc),
            SyntaxKind.BarToken => OpRef("or", opLoc),
            _ => throw Unsupported(opNode.Kind.ToString()),
        };
        loc.Row = lhs.Loc.Row;
        loc.Col = lhs.Loc.Col;
        return new FTerm(FTermKind.Call, loc) { Items = [op, lhs, rhs] };
    }

    private static FTerm OpRef(string name, FLoc loc) => FTerm.RefOf(loc, FTerm.Var(name, loc));

    private static FTerm MemberRef(string name, FLoc loc) =>
        FTerm.RefOf(loc, FTerm.Var("internal", loc), FTerm.Str(name["internal.".Length..], loc));

    private static bool IsGround(FTerm t) => t.Kind switch
    {
        FTermKind.Null or FTermKind.Bool or FTermKind.Number or FTermKind.String => true,
        FTermKind.Array or FTermKind.Set => t.Items.All(IsGround),
        FTermKind.Object => t.Pairs.All(p => IsGround(p.Key) && IsGround(p.Value)),
        FTermKind.Ref => t.Items.Skip(1).All(IsGround),
        _ => false,
    };

    // Exact canonical form of a JSON number literal (sign, significant digits, exponent), so value equality never
    // rounds: 1e-29 != 2e-29, 1.00000000000000000000000001 != 1, while 1e400 == 10e399 and 3.5 == 35e-1.
    internal static string CanonicalNumber(string s)
    {
        var negative = s.StartsWith('-');
        var mantissa = negative ? s[1..] : s;
        var exponent = BigInteger.Zero;
        var e = mantissa.IndexOfAny(['e', 'E']);
        if (e >= 0)
        {
            exponent = BigInteger.Parse(mantissa[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mantissa = mantissa[..e];
        }

        var dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            exponent -= mantissa.Length - dot - 1;
            mantissa = mantissa.Remove(dot, 1);
        }

        mantissa = mantissa.TrimStart('0');
        if (mantissa.Length == 0)
        {
            return "0";
        }

        var significant = mantissa.TrimEnd('0');
        exponent += mantissa.Length - significant.Length;
        return (negative ? "-" : string.Empty) + significant + "e" + exponent.ToString(CultureInfo.InvariantCulture);
    }

    // Upstream's Term.Equal: structural, with numbers compared by value (3.5 == 3.50 == 35e-1).
    private static bool TermEquals(FTerm a, FTerm b)
    {
        if (a.Kind != b.Kind)
        {
            return false;
        }

        switch (a.Kind)
        {
            case FTermKind.Number:
                return a.Value == b.Value || CanonicalNumber(a.Value) == CanonicalNumber(b.Value);
            case FTermKind.Object:
                return a.Pairs.Count == b.Pairs.Count
                    && a.Pairs.All(p => b.Pairs.Any(q => TermEquals(p.Key, q.Key) && TermEquals(p.Value, q.Value)));
            case FTermKind.Set:
                return a.Items.Count == b.Items.Count && a.Items.All(i => b.Items.Any(j => TermEquals(i, j)));
            case FTermKind.Array or FTermKind.Ref or FTermKind.Call:
                return a.Items.Count == b.Items.Count && a.Items.Zip(b.Items).All(p => TermEquals(p.First, p.Second));
            case FTermKind.ArrayCompr or FTermKind.SetCompr or FTermKind.ObjectCompr or FTermKind.Template:
                return ReferenceEquals(a, b);
            default:
                return a.Value == b.Value;
        }
    }

    private static NotSupportedException Unsupported(string what) => new($"formatter: unsupported shape {what}");

    // ---------------------------------------------------------------- locations

    private FLoc Loc(Nd n) => this.Loc(n.Start, n.End);

    private FLoc Loc(int start, int end)
    {
        var pos = this.source.GetLinePosition(start);
        return new FLoc(pos.Line + 1, pos.Character + 1, start, this.source.Text[start..end]);
    }

    /// <summary>A green node with its absolute full start.</summary>
    private readonly record struct Nd(GreenNode Green, int Pos)
    {
        public SyntaxKind Kind => this.Green.Kind;

        public int Count => this.Green.Children.Count;

        public int Start => this.Pos + this.Green.LeadingTriviaWidth;

        public int End => this.Start + this.Green.Width;

        public string Text => this.Green is GreenToken token ? token.Text : throw Unsupported("token expected");

        public IEnumerable<Nd> Children
        {
            get
            {
                var pos = this.Pos;
                foreach (var child in this.Green.Children)
                {
                    yield return new Nd(child, pos);
                    pos += child.FullWidth;
                }
            }
        }

        public Nd Child(int index)
        {
            var pos = this.Pos;
            for (var i = 0; i < index; i++)
            {
                pos += this.Green.Children[i].FullWidth;
            }

            return new Nd(this.Green.Children[index], pos);
        }

        public string FullTextTrimmed(SourceText source) => source.Text[this.Start..this.End];
    }
}