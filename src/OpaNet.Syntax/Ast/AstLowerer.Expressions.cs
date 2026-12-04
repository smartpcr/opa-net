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
                exprs.Add(this.LowerLiteral(literal, exprs.Count));
            }

            return new Body(exprs);
        }

        private Expr LowerLiteral(SyntaxNode literal, int index)
        {
            if (literal.Kind != SyntaxKind.Literal)
            {
                return this.ToExpr(this.LowerExprNode(literal), index, literal.Location);
            }

            var children = literal.ChildNodes().ToList();
            var parts = this.LowerExprNode(children[0]);
            var withs = children.Skip(1).Select(this.LowerWith).ToList();

            // parser.go attachWith: a trailing `with` replaces the modifiers of a parenthesized group's expression.
            return this.ToExpr(withs.Count > 0 ? parts with { With = withs } : parts, index, literal.Location);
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
                        new Every { Key = bound.Count == 2 ? bound[0] : null, Value = bound[^1], Domain = domain, Body = body, Location = location },
                        false,
                        []);
                default:
                    var term = this.LowerTerm(node);
                    return term.Value is Call call
                        ? new ExprParts(new CallTerms(call.Terms) { Location = term.Location }, false, [])
                        : new ExprParts(term, false, []);
            }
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

            // parser.go parseLiteralExpr moves the operand's `with` modifiers to the outer not expression.
            var inner = this.LowerExprNode(operand);
            var expr = new Expr { Index = 0, Negated = inner.Negated, Terms = inner.Terms, Location = node.Location };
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

            return (new Body([this.LowerLiteral(operand, 0)]), false);
        }

        // parser.go parseLogicalGroup: the body of a parenthesized group.
        private Body LowerGroup(SyntaxNode paren)
        {
            var inner = (SyntaxNode)paren.ChildNodesAndTokens[1];
            return inner.Kind == SyntaxKind.ParenthesizedExpression
                ? this.LowerGroup(inner)
                : new Body([this.LowerLiteral(inner, 0)]);
        }

        private SomeDecl LowerSome(SyntaxNode node)
        {
            var children = node.ChildNodesAndTokens;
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

                return new SomeDecl { Symbols = symbols, Location = node.Location };
            }

            var terms = Terms(list).Select(this.LowerTerm).ToList();
            var domain = this.LowerTerm((SyntaxNode)children[3]);
            var op = terms.Count == 2 ? MemberWithKeyOp : MemberOp;
            var member = new Term(new Call([op, .. terms, domain])) { Location = node.Location };
            return new SomeDecl { Symbols = [member], Location = node.Location };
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
                        parts.Add(new Term(new StringValue(text)) { Location = token.Location });
                    }

                    previous = token;
                    continue;
                }

                var literal = ((SyntaxNode)child).ChildNodes().Single();
                var expr = this.LowerLiteral(literal, 0);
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
