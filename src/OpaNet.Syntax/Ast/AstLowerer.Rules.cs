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
            // parser.go parsePackage: the generated `data` root takes the location of the path's first term.
            var terms = new List<Term>();
            if (path.Kind == SyntaxKind.Variable)
            {
                terms.Add(new Term(new Var("data")) { Location = path.Location });
                terms.Add(new Term(new StringValue(path.ToString())) { Location = path.Location });
            }
            else
            {
                var reference = this.LowerRef(path);
                var head = reference.Terms[0];
                terms.Add(new Term(new Var("data")) { Location = head.Location });
                terms.Add(new Term(new StringValue(((Var)head.Value).Name)) { Location = head.Location });
                terms.AddRange(reference.Terms.Skip(1));
            }

            return new Package { Path = new Ref(terms), Location = node.ChildTokens().First().Location };
        }

        private Import LowerImport(SyntaxNode node)
        {
            var children = node.ChildNodes().ToList();
            var path = children[0].Kind == SyntaxKind.Variable
                ? new Term(new Ref([this.LowerVar(children[0])])) { Location = children[0].Location }
                : new Term(this.LowerRef(children[0])) { Location = children[0].Location };
            var alias = children.Count > 1 ? children[1].ToString() : null;
            // parser.go parseImport: the import's location is the `import` keyword token.
            return new Import
            {
                Path = path,
                Alias = alias,
                AliasLocation = children.Count > 1 ? children[1].Location : null,
                Location = node.ChildTokens().First().Location,
            };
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
                // parser.go parseRules (contains, no body): the body keeps the rule's start-token location.
                var start = node.DescendantTokens().First().Location;
                return [new Rule { Head = head.ToHead(), Body = TrueBody(start), Location = head.Location }];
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
            var children = clause.ChildNodesAndTokens;

            // parser.go parseElse: regenerated wildcards keep their term's location; the head sits at the `else`
            // token and its text only grows when a value follows.
            head.Args = this.RegenerateWildcards(head.Args, null);
            var op = children.Count > 1 && children[1] is SyntaxToken { Kind: SyntaxKind.ColonEqualsToken or SyntaxKind.EqualsToken } token ? token : null;
            head.Location = op is null
                ? children[0].Location
                : tree.Source.GetLocation(TextSpan.FromBounds(children[0].Span.Start, children[2].Span.End));
            if (op is null)
            {
                head.Value = new Term(new BooleanValue(true));
            }
            else
            {
                head.Assign = op.Kind == SyntaxKind.ColonEqualsToken;
                head.Value = this.LowerTerm((SyntaxNode)children[2]);
            }

            // The rule's text is only completed after the rest of the else chain is parsed, so it spans that too.
            var last = index;
            while (last + 1 < clauses.Count && clauses[last + 1].Kind == SyntaxKind.ElseClause)
            {
                last++;
            }

            var location = tree.Source.GetLocation(TextSpan.FromBounds(clause.Span.Start, clauses[last].Span.End));
            var bodyNode = clause.ChildNodes().LastOrDefault(n => n.Kind == SyntaxKind.RuleBody);
            var body = bodyNode is null ? TrueBody(location) : this.LowerRuleBody(bodyNode);
            var next = last > index ? this.LowerElse(clauses, index + 1, original) : null;
            return new Rule { Head = head.ToHead(), Body = body, Else = next, Location = location };
        }

        private Body LowerRuleBody(SyntaxNode bodyNode)
        {
            var content = bodyNode.ChildNodes().Single();
            return content.Kind == SyntaxKind.BracedBody
                ? this.LowerQuery((SyntaxNode)content.ChildNodesAndTokens[1])
                : new Body([this.LowerStatement(content, 0)]);
        }

        private List<Term> RegenerateWildcards(IReadOnlyList<Term> args, Location? location) =>
            [.. args.Select(a => a.Value is Var v && v.Name.StartsWith('$') ? this.Wildcard(location ?? a.Location) : a)];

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
                // parser.go parseHead: head.Location is only set by its deferred SetLoc, so this value has none.
                head.Value = new Term(new BooleanValue(true));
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

                    // ParseRuleFromCallExpr: everything but the rule sits at the operator term.
                    var head = new HeadParts { Reference = callRef!, Args = args, Value = new Term(new BooleanValue(true)) { Location = lhs.Location } };
                    return this.Bodyless(head, location, lhs.Location, lhs.Location);
                }

                switch (reference?.Terms.Count)
                {
                    case > 2:
                        var dotted = new HeadParts { Reference = reference!, Value = new Term(new BooleanValue(true)) { Location = lhs.Location } };
                        return this.Bodyless(dotted, lhs.Location, lhs.Location, lhs.Location);
                    case 2:
                        var name = ((Var)reference!.Terms[0].Value).Name;
                        var set = new HeadParts { Name = name, Reference = new Ref([reference.Terms[0]]), Key = reference.Terms[1] };
                        return this.Bodyless(set, lhs.Location, lhs.Location, lhs.Location);
                    default:
                        var kind = lhs.Value is Ref ? "ref" : "var";
                        throw new LoweringException(nameNode, $"{kind} cannot be used for rule name");
                }
            }

            var op = (SyntaxToken)children[next];
            var rhs = this.LowerTerm((SyntaxNode)children[next + 1]);
            var assign = op.Kind == SyntaxKind.ColonEqualsToken;
            HeadParts parts;
            if (args is not null)
            {
                parts = new HeadParts { Reference = callRef!, Args = args, Value = rhs };
            }
            else if (reference is not null)
            {
                parts = new HeadParts { Reference = reference, Value = rhs };
                if (reference.Terms.Count == 2)
                {
                    parts.Name = ((Var)reference.Terms[0].Value).Name;
                    parts.Key = reference.Terms[1];
                }
                else if (reference.Terms.Count < 2)
                {
                    parts.Name = ((Var)reference.Terms[0].Value).Name;
                }
            }
            else if (lhs.Value is Var v)
            {
                parts = new HeadParts { Name = v.Name, Reference = new Ref([lhs]), Value = rhs };
            }
            else
            {
                throw new LoweringException(nameNode, $"{nameNode} cannot be used for rule name");
            }

            // parseCompleteRuleFromEq: rule and head take the expression's location, the body the value's.
            parts.Assign = assign;
            return this.Bodyless(parts, location, location, rhs.Location);
        }

        private Rule Bodyless(HeadParts head, Location? ruleLocation, Location? headLocation, Location? bodyLocation)
        {
            head.Location = headLocation;
            if (head.Reference.Terms.Count < 2)
            {
                head.Name ??= ((Var)head.Reference.Terms[0].Value).Name;
            }

            return new Rule { Head = head.ToHead(), Body = TrueBody(bodyLocation), Location = ruleLocation };
        }

        // rego_v1.go checkRegoV1Rule (RequireIfKeyword, RequireContainsKeyword) over the rules one statement lowered
        // to, in parseModule's order: each rule, then its else chain. `lowered` is LowerRule's result for `node`.
        private static IEnumerable<(SyntaxElement At, string Message)> RegoV1RuleErrors(SyntaxNode node, List<Rule> lowered)
        {
            if (node.ChildTokens().Any(t => t.Kind == SyntaxKind.DefaultKeyword))
            {
                yield break;
            }

            var children = node.ChildNodes().ToList();
            var usesContains = children[0].ChildTokens().Any(t => t.Kind == SyntaxKind.ContainsKeyword);
            var bodyNode = children.Count > 1 && children[1].Kind == SyntaxKind.RuleBody ? children[1] : null;
            var hasIf = HasIf(bodyNode);

            // The statement's rule and its chained `{ ... }` bodies share the head's keywords (parser.go parseRules);
            // an else clause starts without them (Head.Copy).
            var chained = children.Skip(2).Where(c => c.Kind == SyntaxKind.RuleBody).ToList();
            for (var i = 0; i < lowered.Count; i++)
            {
                var rule = lowered[i];
                SyntaxElement at = i == 0 ? node : chained[i - 1];
                var kind = rule.Head.Args.Count > 0 ? "function" : "rule";
                if (bodyNode is not null && !hasIf)
                {
                    yield return (at, $"`if` keyword is required before {kind} body");
                }

                if (rule.Head.Value is null && rule.Head.Key is not null && !usesContains)
                {
                    yield return (at, "`contains` keyword is required for partial set rules");
                }

                if (i > 0)
                {
                    continue;
                }

                foreach (var clause in children.Skip(2).Where(c => c.Kind == SyntaxKind.ElseClause))
                {
                    var elseBody = clause.ChildNodes().LastOrDefault(n => n.Kind == SyntaxKind.RuleBody);
                    if (elseBody is not null && !HasIf(elseBody))
                    {
                        yield return (clause, $"`if` keyword is required before {kind} body");
                    }
                }
            }

            static bool HasIf(SyntaxNode? body) => body?.ChildTokens().Any(t => t.Kind == SyntaxKind.IfKeyword) == true;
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
