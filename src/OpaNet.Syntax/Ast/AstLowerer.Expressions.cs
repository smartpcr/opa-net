// -----------------------------------------------------------------------
// <copyright file="AstLowerer.Expressions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Text;
using OpaNet.Rego.Syntax;

/// <content>Body, literal and template lowering (parser.go parseBody .. parseTemplateString).</content>
public static partial class AstLowerer
{
    private sealed partial class Session
    {
        private Body LowerQuery(SyntaxNode query)
        {
            var exprs = new List<Expr>();
            foreach (var literal in query.ChildNodes())
            {
                exprs.Add(this.LowerStatement(literal, exprs.Count));
            }

            return new Body(exprs);
        }

        // parser.go parseLiteral: a statement-level literal; an implicit not body's expressions take its location.
        private Expr LowerStatement(SyntaxNode literal, int index)
        {
            // parser.go parseLiteralExpr: the leading operand of a statement's and/or chain is read by parseExpr,
            // which leaves a `not` operand's inner expression without a location.
            var saved = this.unlocatedNot;
            var leading = literal.Kind == SyntaxKind.Literal ? literal.ChildNodes().First() : literal;
            var chained = false;
            while (leading.Kind is SyntaxKind.LogicalOrExpression or SyntaxKind.LogicalAndExpression)
            {
                leading = (SyntaxNode)leading.ChildNodesAndTokens[0];
                chained = true;
            }

            this.unlocatedNot = chained && leading.Kind == SyntaxKind.NotExpression ? leading.Span : null;
            var expr = this.LowerLiteral(literal, index);
            this.unlocatedNot = saved;
            if (expr.Terms is not Not { ExplicitBody: false } not)
            {
                return expr;
            }

            var body = new Body([.. not.Body.Exprs.Select(e => new Expr
            {
                Index = e.Index,
                Negated = e.Negated,
                Generated = e.Generated,
                Terms = e.Terms,
                With = e.With,
                Location = expr.Location,
            })]);
            return new Expr
            {
                Index = expr.Index,
                Negated = expr.Negated,
                Terms = new Not { Body = body, Location = not.Location },
                With = expr.With,
                Location = expr.Location,
            };
        }

        private Expr LowerLiteral(SyntaxNode literal, int index, bool spanWith = true)
        {
            if (literal.Kind != SyntaxKind.Literal)
            {
                var start = literal.Kind is SyntaxKind.LogicalOrExpression or SyntaxKind.LogicalAndExpression
                    ? this.LogicalStart(literal)
                    : literal.Span.Start;
                return this.ToExpr(this.LowerExprNode(literal), index, tree.Source.GetLocation(TextSpan.FromBounds(start, literal.Span.End)));
            }

            var children = literal.ChildNodes().ToList();
            var parts = this.LowerExprNode(children[0]);
            var withs = children.Skip(1).Select(this.LowerWith).ToList();

            // parser.go attachWith: a trailing `with` replaces the modifiers of a parenthesized group's expression.
            // Only parseLiteral spans the `with` modifiers; a group's operand keeps its expression's location.
            var location = spanWith ? literal.Location : children[0].Location;
            return this.ToExpr(withs.Count > 0 ? parts with { With = withs } : parts, index, location);
        }

        private Expr ToExpr(ExprParts parts, int index, Location? location) => new()
        {
            Index = index,
            Negated = parts.Negated,
            Terms = parts.Terms,
            With = parts.With,
            Location = location,
        };

        private With LowerWith(SyntaxNode modifier)
        {
            var children = modifier.ChildNodes().ToList();
            var target = this.LowerTerm(children[0]);
            return new With { Target = target, Value = this.LowerTerm(children[1]), Location = modifier.Location };
        }

        private ExprParts LowerExprNode(SyntaxNode node)
        {
            var location = node.Location;
            switch (node.Kind)
            {
                case SyntaxKind.Literal:
                    var literal = this.LowerLiteral(node, 0);
                    return new ExprParts(literal.Terms, literal.Negated, literal.With);
                case SyntaxKind.LogicalOrExpression or SyntaxKind.LogicalAndExpression:
                    var (lhs, explicitLhs) = this.LowerOperand((SyntaxNode)node.ChildNodesAndTokens[0]);
                    var (rhs, explicitRhs) = this.LowerOperand((SyntaxNode)node.ChildNodesAndTokens[2]);
                    location = tree.Source.GetLocation(TextSpan.FromBounds(this.LogicalStart(node), node.Span.End));
                    AstNode logical = node.Kind == SyntaxKind.LogicalOrExpression
                        ? new LogicalOr { Lhs = lhs, Rhs = rhs, ExplicitLhs = explicitLhs, ExplicitRhs = explicitRhs, Location = location }
                        : new LogicalAnd { Lhs = lhs, Rhs = rhs, ExplicitLhs = explicitLhs, ExplicitRhs = explicitRhs, Location = location };
                    return new ExprParts(logical, false, []);
                case SyntaxKind.NotExpression:
                    return this.LowerNot(node);
                case SyntaxKind.ParenthesizedExpression when IsGroup(node):
                    var group = this.LowerGroup(node);
                    var single = group.Exprs[0];
                    return new ExprParts(single.Terms, single.Negated, single.With);
                case SyntaxKind.SomeDeclaration:
                    return new ExprParts(this.LowerSome(node), false, []);
                case SyntaxKind.EveryExpression:
                    var bound = Terms((SyntaxNode)node.ChildNodesAndTokens[1]).Select(this.LowerTerm).ToList();
                    var domain = this.LowerTerm((SyntaxNode)node.ChildNodesAndTokens[3]);
                    var body = this.LowerQuery((SyntaxNode)((SyntaxNode)node.ChildNodesAndTokens[4]).ChildNodesAndTokens[1]);
                    return new ExprParts(
                        new Every { Key = bound.Count == 2 ? bound[0] : null, Value = bound[^1], Domain = domain, Body = body, Location = node.ChildNodesAndTokens[0].Location },
                        false,
                        []);
                default:
                    var term = this.LowerTerm(node);
                    return term.Value is Call call
                        ? new ExprParts(new CallTerms(call.Terms) { Location = term.Location }, false, [])
                        : new ExprParts(term, false, []);
            }
        }

        // parser.go parseLogicalOrChain/extendLoc: a chain sits where its leading operand does; without notBodies a
        // negated operand is located after its `not`.
        private int LogicalStart(SyntaxNode node)
        {
            while (node.Kind is SyntaxKind.LogicalOrExpression or SyntaxKind.LogicalAndExpression)
            {
                node = (SyntaxNode)node.ChildNodesAndTokens[0];
            }

            return node.Kind == SyntaxKind.NotExpression && !this.notBodies && node.ChildNodesAndTokens[1] is SyntaxNode operand
                ? operand.Span.Start
                : node.Span.Start;
        }

        private ExprParts LowerNot(SyntaxNode node)
        {
            var operand = (SyntaxNode)node.ChildNodesAndTokens[1];
            if (!this.notBodies)
            {
                var negated = this.LowerExprNode(operand);
                return negated with { Negated = true };
            }

            if (operand.Kind == SyntaxKind.BracedBody)
            {
                var query = this.LowerQuery((SyntaxNode)operand.ChildNodesAndTokens[1]);
                return new ExprParts(new Not { Body = query, ExplicitBody = true, Location = node.Location }, false, []);
            }

            if (operand.Kind == SyntaxKind.ParenthesizedExpression && IsGroup(operand))
            {
                return new ExprParts(new Not { Body = this.LowerGroup(operand), Location = node.Location }, false, []);
            }

            // parser.go parseLiteralExpr moves the operand's `with` modifiers to the outer not expression; the inner
            // expression sits at the operand (parseLiteral relocates it for a statement, see LowerStatement). When
            // the not leads an and/or chain of a statement, nothing ever locates the inner expression.
            var inner = this.LowerExprNode(operand);
            var location = node.Span == this.unlocatedNot ? null : operand.Location;
            var expr = new Expr { Index = 0, Negated = inner.Negated, Terms = inner.Terms, Location = location };
            return new ExprParts(new Not { Body = new Body([expr]), Location = node.Location }, false, inner.With);
        }

        private (Body Body, bool Explicit) LowerOperand(SyntaxNode operand)
        {
            if (operand.Kind == SyntaxKind.BracedBody)
            {
                return (this.LowerQuery((SyntaxNode)operand.ChildNodesAndTokens[1]), true);
            }

            if (operand.Kind == SyntaxKind.ParenthesizedExpression && IsGroup(operand))
            {
                return (this.LowerGroup(operand), false);
            }

            // parser.go parseLogicalOperand reads the operand after `not` with parseExpr: without notBodies the
            // negated expression sits at the operand, not at `not`.
            if (operand.Kind == SyntaxKind.NotExpression && !this.notBodies
                && operand.ChildNodesAndTokens[1] is SyntaxNode { Kind: not SyntaxKind.ParenthesizedExpression and not SyntaxKind.Literal } negatedNode)
            {
                var negated = this.LowerExprNode(negatedNode) with { Negated = true };
                return (new Body([this.ToExpr(negated, 0, negatedNode.Location)]), false);
            }

            return (new Body([this.LowerLiteral(operand, 0)]), false);
        }

        // parser.go parseLogicalGroup: the body of a parenthesized group.
        private Body LowerGroup(SyntaxNode paren)
        {
            var inner = (SyntaxNode)paren.ChildNodesAndTokens[1];
            return inner.Kind == SyntaxKind.ParenthesizedExpression
                ? this.LowerGroup(inner)
                : new Body([this.LowerLiteral(inner, 0, spanWith: false)]);
        }

        private SomeDecl LowerSome(SyntaxNode node)
        {
            // parser.go parseSome: the declaration sits at the `some` keyword token alone.
            var children = node.ChildNodesAndTokens;
            var location = children[0].Location;
            var list = (SyntaxNode)children[1];
            if (children.Count == 2)
            {
                var symbols = new List<Term>();
                foreach (var symbol in Terms(list))
                {
                    if (symbol.Kind != SyntaxKind.Variable)
                    {
                        throw new LoweringException(symbol, "expected var");
                    }

                    symbols.Add(this.LowerVar(symbol));
                }

                return new SomeDecl { Symbols = symbols, Location = location };
            }

            // `x in xs` is read by parseTermInfixCall: the call sits at its first operand, the op at `in`.
            var terms = Terms(list).Select(this.LowerTerm).ToList();
            var domain = this.LowerTerm((SyntaxNode)children[3]);
            var op = MemberAt(terms.Count == 2, children[2].Location);
            var span = TextSpan.FromBounds(list.Span.Start, children[3].Span.End);
            var member = new Term(new Call([op, .. terms, domain])) { Location = tree.Source.GetLocation(span) };
            return new SomeDecl { Symbols = [member], Location = location };
        }

        private Term LowerTemplate(SyntaxNode node)
        {
            var parts = new List<AstNode>();
            var multiLine = false;
            SyntaxToken? previous = null;
            foreach (var child in node.ChildNodesAndTokens)
            {
                if (child is SyntaxToken token)
                {
                    multiLine = token.Kind is SyntaxKind.RawTemplateStringToken or SyntaxKind.RawTemplateStringStartToken
                        or SyntaxKind.RawTemplateStringMiddleToken or SyntaxKind.RawTemplateStringEndToken;
                    var text = TemplateText(token, multiLine);
                    if (text.Length > 0)
                    {
                        parts.Add(new Term(new StringValue(text)) { Location = TemplatePartLocation(token) });
                    }

                    previous = token;
                    continue;
                }

                var literal = ((SyntaxNode)child).ChildNodes().Single();
                var expr = this.LowerStatement(literal, 0);
                var commented = previous!.TrailingTrivia.Any(t => t.Kind == SyntaxKind.CommentTrivia)
                    || literal.DescendantTokens().First().LeadingTrivia.Any(t => t.Kind == SyntaxKind.CommentTrivia);
                if (!commented && expr.Terms is Term { Value: StringValue or NumberValue or BooleanValue or NullValue } constant)
                {
                    parts.Add(constant);
                }
                else
                {
                    parts.Add(expr);
                }
            }

            return new Term(new TemplateString(parts, multiLine)) { Location = node.Location };
        }

        // A continued template part starts after its `}`, where scanner.ContinueTemplateString resumes; the scanner
        // has already read the first character, so a part opening with a newline sits at column 0 of the next row.
        private Location TemplatePartLocation(SyntaxToken token)
        {
            if (!token.Text.StartsWith('}'))
            {
                return token.Location;
            }

            var location = tree.Source.GetLocation(TextSpan.FromBounds(token.Span.Start + 1, token.Span.End));
            return location.Text.StartsWith('\n') ? location with { Row = location.Row + 1, Col = 0 } : location;
        }

        // The string content of one template-string token: delimiters stripped, `\{` unescaped and, for the
        // double-quoted form, JSON escapes decoded (parser.go templateStringPartToStringLiteral).
        private static string TemplateText(SyntaxToken token, bool raw)
        {
            var text = token.Text;
            var start = text.StartsWith('$') ? 2 : 1;
            var inner = text[start..^1];
            var unescaped = new StringBuilder(inner.Length);
            for (var i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\\' && i + 1 < inner.Length)
                {
                    if (inner[i + 1] != '{')
                    {
                        unescaped.Append('\\');
                    }

                    unescaped.Append(inner[i + 1]);
                    i++;
                    continue;
                }

                unescaped.Append(inner[i]);
            }

            var result = unescaped.ToString();
            if (raw || !result.Contains('\\', StringComparison.Ordinal))
            {
                return result;
            }

            return ReplaceLoneSurrogates(Lexer.DecodeStringLiteral("\"" + result + "\"")
                ?? throw new LoweringException(token, $"illegal template-string part: {token.Text}"));
        }
    }
}
