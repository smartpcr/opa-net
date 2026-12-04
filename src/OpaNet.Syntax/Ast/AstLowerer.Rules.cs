// -----------------------------------------------------------------------
// <copyright file="AstLowerer.Rules.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using OpaNet.Rego.Syntax;

/// <content>Package, import and rule lowering (parser.go parseRules/parseElse/parseHead, parser_ext.go ParseRuleFromExpr).</content>
public static partial class AstLowerer
{
    private sealed partial class Session
    {
        private Package LowerPackage(SyntaxNode node)
        {
            var path = node.ChildNodes().Single();
            var data = new Term(new Var("data")) { Location = node.ChildTokens().First().Location };
            var terms = new List<Term> { data };
            if (path.Kind == SyntaxKind.Variable)
            {
                terms.Add(new Term(new StringValue(path.ToString())) { Location = path.Location });
            }
            else
            {
                var reference = this.LowerRef(path);
                var head = reference.Terms[0];
                terms.Add(new Term(new StringValue(((Var)head.Value).Name)) { Location = head.Location });
                terms.AddRange(reference.Terms.Skip(1));
            }

            return new Package { Path = new Ref(terms), Location = node.Location };
        }

        private Import LowerImport(SyntaxNode node)
        {
            var children = node.ChildNodes().ToList();
            var path = children[0].Kind == SyntaxKind.Variable
                ? new Term(new Ref([this.LowerVar(children[0])])) { Location = children[0].Location }
                : new Term(this.LowerRef(children[0])) { Location = children[0].Location };
            var alias = children.Count > 1 ? children[1].ToString() : null;
            return new Import { Path = path, Alias = alias, Location = node.Location };
        }

        private List<Rule> LowerRule(SyntaxNode node)
        {
            var isDefault = node.ChildTokens().Any(t => t.Kind == SyntaxKind.DefaultKeyword);
            var children = node.ChildNodes().ToList();
            var headNode = children[0];
            var usesContains = headNode.ChildTokens().Any(t => t.Kind == SyntaxKind.ContainsKeyword);
            if (!isDefault && !usesContains && children.Count == 1)
            {
                return [this.LowerBodylessRule(node, headNode)];
            }

            var head = this.LowerHead(headNode);
            var location = node.Location;
            if (isDefault)
            {
                return [new Rule { Default = true, Head = head.ToHead(), Body = TrueBody(location), Location = location }];
            }

            var bodyNode = children.Count > 1 && children[1].Kind == SyntaxKind.RuleBody ? children[1] : null;
            var hasIf = bodyNode?.ChildTokens().Any(t => t.Kind == SyntaxKind.IfKeyword) == true;
            var reference = head.Reference.Terms;
            if (hasIf && !usesContains && reference.Count == 2)
            {
                if ((!IsGround(reference[1].Value) || reference[1].Value is Ref) && head.Args.Count == 0)
                {
                    head.Key = reference[1];
                }

                if (head.Value is null)
                {
                    head.Value = new Term(new BooleanValue(true)) { Location = head.Location };
                }
                else
                {
                    head.Name = ((Var)reference[0].Value).Name;
                }
            }

            if (!hasIf && !usesContains && head.Args.Count == 0 && reference.Count == 2)
            {
                head.Name = ((Var)reference[0].Value).Name;
                head.Key = reference[1];
                if (head.Value is null)
                {
                    head.Reference = new Ref([reference[0]]);
                }
            }

            if (bodyNode is null)
            {
                return [new Rule { Head = head.ToHead(), Body = TrueBody(location), Location = head.Location }];
            }

            var body = this.LowerRuleBody(bodyNode);
            var rest = children.Skip(2).ToList();
            var elseRule = rest.Count > 0 && rest[0].Kind == SyntaxKind.ElseClause ? this.LowerElse(rest, 0, head) : null;
            var rules = new List<Rule> { new() { Head = head.ToHead(), Body = body, Else = elseRule, Location = location } };
            foreach (var chained in rest.Where(c => c.Kind == SyntaxKind.RuleBody))
            {
                var chainedBody = this.LowerRuleBody(chained);
                var copy = head.Copy();
                copy.Args = this.RegenerateWildcards(copy.Args, chained.Location);
                copy.Location = chained.Location;
                rules.Add(new Rule { Head = copy.ToHead(), Body = chainedBody, Location = chained.Location });
            }

            return rules;
        }

        private Rule LowerElse(List<SyntaxNode> clauses, int index, HeadParts original)
        {
            var clause = clauses[index];
            var head = original.Copy();
            head.Args = this.RegenerateWildcards(head.Args, clause.Location);
            head.Location = clause.Location;
            var children = clause.ChildNodesAndTokens;
            var op = children.Count > 1 && children[1] is SyntaxToken { Kind: SyntaxKind.ColonEqualsToken or SyntaxKind.EqualsToken } token ? token : null;
            if (op is null)
            {
                head.Value = new Term(new BooleanValue(true));
            }
            else
            {
                head.Assign = op.Kind == SyntaxKind.ColonEqualsToken;
                head.Value = this.LowerTerm((SyntaxNode)children[2]);
            }

            var bodyNode = clause.ChildNodes().LastOrDefault(n => n.Kind == SyntaxKind.RuleBody);
            var body = bodyNode is null ? TrueBody(clause.Location) : this.LowerRuleBody(bodyNode);
            var next = index + 1 < clauses.Count && clauses[index + 1].Kind == SyntaxKind.ElseClause
                ? this.LowerElse(clauses, index + 1, original)
                : null;
            return new Rule { Head = head.ToHead(), Body = body, Else = next, Location = clause.Location };
        }

        private Body LowerRuleBody(SyntaxNode bodyNode)
        {
            var content = bodyNode.ChildNodes().Single();
            return content.Kind == SyntaxKind.BracedBody
                ? this.LowerQuery((SyntaxNode)content.ChildNodesAndTokens[1])
                : new Body([this.LowerLiteral(content, 0)]);
        }

        private List<Term> RegenerateWildcards(IReadOnlyList<Term> args, Location? location) =>
            [.. args.Select(a => a.Value is Var v && v.Name.StartsWith('$') ? this.Wildcard(location) : a)];

        private HeadParts LowerHead(SyntaxNode headNode)
        {
            var children = headNode.ChildNodesAndTokens;
            var nameNode = (SyntaxNode)children[0];
            HeadParts head;
            if (nameNode.Kind == SyntaxKind.Variable)
            {
                var name = this.LowerVar(nameNode);
                head = new HeadParts { Name = ((Var)name.Value).Name, Reference = new Ref([name]) };
            }
            else
            {
                var reference = this.LowerRef(nameNode);
                if (reference.Terms[0].Value is not Var)
                {
                    throw new LoweringException(nameNode, $"rule head ref {nameNode} invalid");
                }

                head = new HeadParts { Reference = reference, Name = reference.Terms.Count < 2 ? ((Var)reference.Terms[0].Value).Name : null };
            }

            head.Location = headNode.Location;
            var next = 1;
            if (children.Count > next && children[next] is SyntaxNode { Kind: SyntaxKind.RuleArguments } arguments)
            {
                head.Args = this.LowerTermList(arguments);
                head.Name = null;
                if (head.Reference.Terms.Count < 2)
                {
                    head.Name = ((Var)head.Reference.Terms[0].Value).Name;
                }

                next++;
            }

            if (children.Count > next + 1 && children[next] is SyntaxToken op)
            {
                var term = this.LowerTerm((SyntaxNode)children[next + 1]);
                switch (op.Kind)
                {
                    case SyntaxKind.ContainsKeyword:
                        head.Key = term;
                        return head;
                    case SyntaxKind.ColonEqualsToken:
                        head.Assign = true;
                        head.Value = term;
                        break;
                    default:
                        head.Value = term;
                        break;
                }
            }

            if (head.Value is null && head.Key is null && (head.Reference.Terms.Count != 2 || head.Args.Count > 0))
            {
                head.Value = new Term(new BooleanValue(true)) { Location = head.Location };
            }

            return head;
        }

        // parser_ext.go ParseRuleFromExpr: a statement with neither body nor keyword is an expression read as a rule.
        private Rule LowerBodylessRule(SyntaxNode node, SyntaxNode headNode)
        {
            var children = headNode.ChildNodesAndTokens;
            var location = node.Location;
            var nameNode = (SyntaxNode)children[0];
            var lhs = this.LowerTerm(nameNode);
            var next = 1;
            List<Term>? args = null;
            if (children.Count > next && children[next] is SyntaxNode { Kind: SyntaxKind.RuleArguments } arguments)
            {
                args = this.LowerTermList(arguments);
                next++;
            }

            var reference = lhs.Value as Ref;
            if (reference is not null && reference.Terms[0].Value is not Var)
            {
                throw new LoweringException(nameNode, $"invalid rule head: {nameNode}");
            }

            var callRef = args is null ? null : reference ?? new Ref([lhs]);
            if (children.Count <= next)
            {
                if (args is not null)
                {
                    if (args.Count == 0)
                    {
                        throw new LoweringException(headNode, "rule argument list must take at least one argument");
                    }

                    return this.Bodyless(new HeadParts { Reference = callRef!, Args = args, Value = new Term(new BooleanValue(true)) }, location);
                }

                switch (reference?.Terms.Count)
                {
                    case > 2:
                        return this.Bodyless(new HeadParts { Reference = reference!, Value = new Term(new BooleanValue(true)) }, location);
                    case 2:
                        var name = ((Var)reference!.Terms[0].Value).Name;
                        return this.Bodyless(new HeadParts { Name = name, Reference = new Ref([reference.Terms[0]]), Key = reference.Terms[1] }, location);
                    default:
                        var kind = lhs.Value is Ref ? "ref" : "var";
                        throw new LoweringException(nameNode, $"{kind} cannot be used for rule name");
                }
            }

            var op = (SyntaxToken)children[next];
            var rhs = this.LowerTerm((SyntaxNode)children[next + 1]);
            var assign = op.Kind == SyntaxKind.ColonEqualsToken;
            HeadParts head;
            if (args is not null)
            {
                head = new HeadParts { Reference = callRef!, Args = args, Value = rhs };
            }
            else if (reference is not null)
            {
                head = new HeadParts { Reference = reference, Value = rhs };
                if (reference.Terms.Count == 2)
                {
                    head.Name = ((Var)reference.Terms[0].Value).Name;
                    head.Key = reference.Terms[1];
                }
                else if (reference.Terms.Count < 2)
                {
                    head.Name = ((Var)reference.Terms[0].Value).Name;
                }
            }
            else if (lhs.Value is Var v)
            {
                head = new HeadParts { Name = v.Name, Reference = new Ref([lhs]), Value = rhs };
            }
            else
            {
                throw new LoweringException(nameNode, $"{nameNode} cannot be used for rule name");
            }

            head.Assign = assign;
            return this.Bodyless(head, location);
        }

        private Rule Bodyless(HeadParts head, Location? location)
        {
            head.Location = location;
            if (head.Reference.Terms.Count < 2)
            {
                head.Name ??= ((Var)head.Reference.Terms[0].Value).Name;
            }

            return new Rule { Head = head.ToHead(), Body = TrueBody(location), Location = location };
        }

        private static bool IsGround(AstValue value) => value switch
        {
            Var => false,
            Ref r => r.Terms.Skip(1).All(t => IsGround(t.Value)),
            ArrayValue a => a.Elements.All(t => IsGround(t.Value)),
            SetValue s => s.Elements.All(t => IsGround(t.Value)),
            ObjectValue o => o.Items.All(i => IsGround(i.Key.Value) && IsGround(i.Value.Value)),
            Call or ArrayComprehension or SetComprehension or ObjectComprehension or TemplateString => false,
            _ => true,
        };
    }
}
