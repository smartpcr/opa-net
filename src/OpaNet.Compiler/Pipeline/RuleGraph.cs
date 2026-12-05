// -----------------------------------------------------------------------
// <copyright file="RuleGraph.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (Graph, NewGraph, GetRulesDynamicWithOpts) and
// v1/util/graph.go (DFSPath) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;

/// <summary>
/// compile.go <c>Graph</c>: the rule dependency graph. An edge u → v means rule u refers to rule v. Edges reached
/// only through a ref with a variable term are recorded as dynamic; upstream's compile-time narrowing of those
/// variables is not ported yet, so every such edge stays dynamic.
/// </summary>
public sealed class RuleGraph
{
    private readonly List<Rule> nodes = [];
    private readonly HashSet<Rule> nodeSet = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Rule, Dictionary<Rule, bool>> adjacency = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<Rule>? sorted;

    /// <summary>Gets the rules in the graph, in insertion order.</summary>
    public IReadOnlyList<Rule> Nodes => this.nodes;

    /// <summary>compile.go NewGraph.</summary>
    /// <param name="modules">The modules, by name.</param>
    /// <param name="list">Returns the rules a ref may select (<c>GetRulesDynamicWithOpts</c>).</param>
    /// <returns>The graph.</returns>
    public static RuleGraph Build(IEnumerable<Module> modules, Func<Ref, IReadOnlyList<Rule>> list)
    {
        var moduleList = modules.ToList();

        // Rule.Ref() without Rule.Module, which rewritten rules may not carry.
        var packages = new Dictionary<Rule, Ref>(ReferenceEqualityComparer.Instance);
        foreach (var module in moduleList)
        {
            foreach (var rule in module.Rules)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    packages[r] = module.Package.Path;
                }
            }
        }

        Ref RuleRef(Rule rule) =>
            RegoText.Extend(packages.TryGetValue(rule, out var pkg) ? pkg : rule.Module!.Package.Path, rule.Head.Reference);

        var graph = new RuleGraph();
        foreach (var module in moduleList)
        {
            foreach (var rule in module.Rules)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    var a = r;
                    graph.AddNode(a);

                    // bound is cached for the expression at index; refs in one expression share it.
                    HashSet<string> bound = [];
                    var index = -1;

                    WalkRuleDependencies(a, list, (sel, hasVar, at, b) =>
                    {
                        var isStatic = true;
                        if (hasVar)
                        {
                            if (index != at)
                            {
                                (bound, index) = (VarsBefore(a, at), at);
                            }

                            isStatic = RefSelectsRule(sel, RuleRef(b), bound);
                        }

                        for (var node = b; node is not null; node = node.Else)
                        {
                            graph.AddDependency(a, node, !isStatic);
                        }
                    });
                }
            }
        }

        return graph;
    }

    /// <summary>Returns the rules <paramref name="rule"/> depends on.</summary>
    public IEnumerable<Rule> Dependencies(Rule rule) =>
        this.adjacency.TryGetValue(rule, out var edges) ? edges.Keys : [];

    /// <summary>compile.go Graph.Sort: the rules ordered by dependency, or <see langword="null"/> on a cycle.</summary>
    public IReadOnlyList<Rule>? Sort()
    {
        if (this.sorted is not null)
        {
            return this.sorted;
        }

        var result = new List<Rule>(this.nodes.Count);
        var marked = new HashSet<Rule>(ReferenceEqualityComparer.Instance);
        var temp = new HashSet<Rule>(ReferenceEqualityComparer.Instance);

        bool Visit(Rule node)
        {
            if (temp.Contains(node))
            {
                return false;
            }

            if (marked.Contains(node))
            {
                return true;
            }

            temp.Add(node);
            foreach (var other in SortNodes(this.Dependencies(node)))
            {
                if (!Visit(other))
                {
                    return false;
                }
            }

            marked.Add(node);
            temp.Remove(node);
            result.Add(node);
            return true;
        }

        foreach (var node in SortNodes(this.nodes))
        {
            if (!Visit(node))
            {
                return null;
            }
        }

        return this.sorted = result;
    }

    /// <summary>util.DFSPath: a path of rules from <paramref name="a"/> back to <paramref name="z"/>, or empty.</summary>
    /// <param name="a">The start.</param>
    /// <param name="z">The target.</param>
    /// <param name="staticOnly">Whether to follow static edges only.</param>
    /// <returns>The path, starting at <paramref name="a"/> and ending at <paramref name="z"/>.</returns>
    public IReadOnlyList<Rule> FindPath(Rule a, Rule z, bool staticOnly)
    {
        var visited = new HashSet<Rule>(ReferenceEqualityComparer.Instance);
        var path = new List<Rule>();

        bool Search(Rule u)
        {
            if (!visited.Add(u))
            {
                return false;
            }

            if (this.adjacency.TryGetValue(u, out var edges))
            {
                foreach (var (v, dynamic) in edges)
                {
                    if (staticOnly && dynamic)
                    {
                        continue;
                    }

                    if (ReferenceEquals(v, z))
                    {
                        path.Add(z);
                        path.Add(u);
                        return true;
                    }

                    if (Search(v))
                    {
                        path.Add(u);
                        return true;
                    }
                }
            }

            return false;
        }

        Search(a);
        path.Reverse();
        return path;
    }

    /// <summary>Whether every edge along <paramref name="path"/> is static.</summary>
    public bool IsStatic(IReadOnlyList<Rule> path)
    {
        for (var i = 1; i < path.Count; i++)
        {
            if (this.adjacency.TryGetValue(path[i - 1], out var edges) && edges.TryGetValue(path[i], out var dynamic) && dynamic)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>compile.go GetRulesDynamicWithOpts (without hidden modules).</summary>
    /// <param name="tree">The rule tree.</param>
    /// <param name="reference">The ref.</param>
    /// <param name="ruleRef">Returns a rule's full ref.</param>
    /// <returns>The rules <paramref name="reference"/> may select, in tree order.</returns>
    public static IReadOnlyList<Rule> GetRulesDynamic(RuleTreeNode tree, Ref reference, Func<Rule, Ref> ruleRef)
    {
        var set = new List<Rule>();
        var seen = new HashSet<Rule>(ReferenceEqualityComparer.Instance);
        var terms = reference.Terms;

        void Insert(IEnumerable<Rule> rules, int i)
        {
            foreach (var rule in rules)
            {
                if (RefsMayIntersect(ruleRef(rule).Terms, terms, i) && seen.Add(rule))
                {
                    set.Add(rule);
                }
            }
        }

        void Walk(RuleTreeNode node, int i)
        {
            if (i >= terms.Count)
            {
                node.DepthFirst(descendant =>
                {
                    foreach (var rule in descendant.Values)
                    {
                        if (seen.Add(rule))
                        {
                            set.Add(rule);
                        }
                    }

                    return descendant.Hide;
                });
            }
            else if (i == 0 || RegoText.IsConstant(terms[i].Value))
            {
                if (node.Child(terms[i].Value) is { } child)
                {
                    Insert(child.Values, i + 1);
                    Walk(child, i + 1);
                }
            }
            else
            {
                foreach (var child in node.Children.Values)
                {
                    if (child.Hide)
                    {
                        continue;
                    }

                    Insert(child.Values, i + 1);
                    Walk(child, i + 1);
                }
            }
        }

        Walk(tree, 0);
        return set;
    }

    // compile.go refsMayIntersect.
    private static bool RefsMayIntersect(IReadOnlyList<Term> a, IReadOnlyList<Term> b, int i)
    {
        for (; i < a.Count && i < b.Count; i++)
        {
            var x = a[i].Value;
            var y = b[i].Value;
            if (RegoText.IsConstant(x) && RegoText.IsConstant(y) && !RegoText.Equal(x, y))
            {
                return false;
            }
        }

        return true;
    }

    // compile.go maxRefExpansion: how many concrete refs one ref is narrowed into. Larger enumerations fall back to
    // the dynamic lookup.
    private const int MaxRefExpansion = 64;

    // compile.go walkRuleDependencies: calls f with each ref narrowed if that leaves a single ref (as written
    // otherwise), whether the ref as written has a non-constant term, the index of the body expression it's in
    // (Body.Count for the head, evaluated after the body), and each rule the ref may select. Else clauses are rules
    // of their own, so they aren't walked here.
    private static void WalkRuleDependencies(Rule rule, Func<Ref, IReadOnlyList<Rule>> list, Action<Ref, bool, int, Rule> f)
    {
        // Most rules have no ref with a variable term; don't resolve until one turns up.
        List<VarBindingAt>? bindings = null;

        // known is cached for the expression at index; refs in one expression share it.
        Dictionary<string, List<AstValue>>? known = null;
        var index = -1;
        var at = 0;

        void Dependencies(Ref sel, Ref reference, bool hasVar)
        {
            foreach (var b in list(reference))
            {
                f(sel, hasVar, at, b);
            }
        }

        bool Visit(Ref reference)
        {
            if (!RefHasVarTerm(reference))
            {
                Dependencies(reference, reference, false);
                return false;
            }

            bindings ??= OrderedVarBindings(rule.Body);
            if (index != at)
            {
                (known, index) = (KnownBefore(bindings, at), at);
            }

            if (known is null)
            {
                Dependencies(reference, reference, true);
                return false;
            }

            // A variable narrowed to one value selects exactly what that value does; several values may or may not
            // each be reached.
            var expanded = ExpandRefVars(reference, known);
            var sel = expanded.Count == 1 ? expanded[0] : reference;
            foreach (var e in expanded)
            {
                Dependencies(sel, e, true);
            }

            return false;
        }

        for (var i = 0; i < rule.Body.Exprs.Count; i++)
        {
            at = i;
            AstVisitor.WalkRefs(rule.Body.Exprs[i], Visit);
        }

        at = rule.Body.Exprs.Count;
        AstVisitor.WalkRefs(rule.Head, Visit);
    }

    // compile.go orderedVarBindings: the variables the top-level body binds to a finite set of constant values, in
    // body order, first binding per variable. A binding counts only if what it reads is bound ahead of it.
    private static List<VarBindingAt> OrderedVarBindings(Body body)
    {
        var bindings = new List<VarBindingAt>();
        var known = new Dictionary<string, List<AstValue>>(StringComparer.Ordinal);

        for (var i = 0; i < body.Exprs.Count; i++)
        {
            var expr = body.Exprs[i];
            if (!AstCopy.IsEquality(expr) || expr.Negated || expr.With.Count > 0)
            {
                continue;
            }

            if (VarBinding(expr, known) is not var (v, values) || known.ContainsKey(v))
            {
                continue;
            }

            known[v] = values;
            bindings.Add(new VarBindingAt(i, v, values));
        }

        return bindings;
    }

    // compile.go knownBefore: the values of the variables bound ahead of the body expression at index, or null when
    // there are none.
    private static Dictionary<string, List<AstValue>>? KnownBefore(List<VarBindingAt> bindings, int index)
    {
        Dictionary<string, List<AstValue>>? known = null;
        foreach (var b in bindings)
        {
            if (b.Index >= index)
            {
                break;
            }

            known ??= new Dictionary<string, List<AstValue>>(StringComparer.Ordinal);
            known[b.Name] = b.Values;
        }

        return known;
    }

    // compile.go varBinding: the variable expr unifies with a finite set of constant values, if it does.
    private static (string Name, List<AstValue> Values)? VarBinding(Expr expr, Dictionary<string, List<AstValue>> known)
    {
        if (Operand(expr, 0) is not { } lhs || Operand(expr, 1) is not { } rhs)
        {
            return null;
        }

        if (lhs.Value is Var lv && TermValues(rhs.Value, known) is { } rightValues)
        {
            return (lv.Name, rightValues);
        }

        if (rhs.Value is Var rv && TermValues(lhs.Value, known) is { } leftValues)
        {
            return (rv.Name, leftValues);
        }

        return null;
    }

    // policy.go Expr.Operand.
    private static Term? Operand(Expr expr, int pos) =>
        expr.Terms is CallTerms ct && pos + 1 < ct.Terms.Count ? ct.Terms[pos + 1] : null;

    // compile.go termValues: the constant values a term can take; null means "cannot resolve", empty means
    // "provably no value".
    private static List<AstValue>? TermValues(AstValue value, IReadOnlyDictionary<string, List<AstValue>> known) => value switch
    {
        Var v => known.TryGetValue(v.Name, out var values) ? values : null,
        Ref r => RefValues(r, known),
        _ when RegoText.IsConstant(value) => [value],
        _ => null,
    };

    // compile.go refValues: resolves a ref by indexing into its base one term at a time. A constant term selects one
    // member, anything else selects them all.
    private static List<AstValue>? RefValues(Ref reference, IReadOnlyDictionary<string, List<AstValue>> known)
    {
        if (TermValues(reference.Terms[0].Value, known) is not { } values)
        {
            return null;
        }

        foreach (var term in reference.Terms.Skip(1))
        {
            var next = new List<AstValue>();
            if (RegoText.IsConstant(term.Value))
            {
                foreach (var value in values)
                {
                    if (Get(value, term.Value) is { } member)
                    {
                        next.Add(member);
                    }
                }
            }
            else
            {
                foreach (var value in values)
                {
                    if (ValueMembers(value) is not { } members)
                    {
                        return null;
                    }

                    next.AddRange(members);
                }
            }

            if (next.Count > MaxRefExpansion)
            {
                return null;
            }

            values = next;
        }

        return values;
    }

    // term.go Term.Get on a constant collection.
    private static AstValue? Get(AstValue collection, AstValue key)
    {
        switch (collection)
        {
            case ObjectValue o:
                return o.Items.FirstOrDefault(i => RegoText.Equal(i.Key.Value, key))?.Value.Value;
            case ArrayValue a:
                // term.go Array.Get: Number.Int, i.e. json.Number.Int64.
                return key is NumberValue n
                    && long.TryParse(n.Text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var i)
                    && i >= 0 && i < a.Elements.Count
                    ? a.Elements[(int)i].Value
                    : null;
            case SetValue s:
                return s.Elements.Any(e => RegoText.Equal(e.Value, key)) ? key : null;
            default:
                return null;
        }
    }

    // compile.go valueMembers: every member of a constant collection (array or set elements, object values), in
    // upstream's iteration order (sets and objects by sorted key).
    private static List<AstValue>? ValueMembers(AstValue value) => value switch
    {
        ArrayValue a => [.. a.Elements.Select(e => e.Value)],
        SetValue s => [.. AstComparer.Sorted(s.Elements).Select(e => e.Value)],
        ObjectValue o => [.. AstComparer.SortedItems(o).Select(i => i.Value.Value)],
        _ => null,
    };

    // compile.go varsBefore: the variables that may have a value when the body expression at index is evaluated:
    // those in the head, which a caller or query can bind, and in the expressions ahead of it.
    private static HashSet<string> VarsBefore(Rule rule, int index)
    {
        var vars = new HashSet<string>(StringComparer.Ordinal);
        AstVisitor.WalkVars(rule.Head, v => vars.Add(v.Name));
        for (var i = 0; i < Math.Min(index, rule.Body.Exprs.Count); i++)
        {
            AstVisitor.WalkVars(rule.Body.Exprs[i], v => vars.Add(v.Name));
        }

        return vars;
    }

    // compile.go refSelectsRule (positions == nil): whether reference selects the rule whatever its variable terms
    // hold. A variable not in bound that occurs once in the ref has no value when the ref is evaluated, so it
    // enumerates every child like a wildcard; any other variable may or may not select the rule. Variable terms in
    // the rule's own ref match anything. ruleRef carries the rule name as a string, as Rule.Ref() does.
    private static bool RefSelectsRule(Ref reference, Ref ruleRef, HashSet<string> bound)
    {
        var refTerms = reference.Terms;
        var ruleTerms = ruleRef.Terms;
        for (var i = 1; i < Math.Min(refTerms.Count, ruleTerms.Count); i++)
        {
            if (!RegoText.IsConstant(ruleTerms[i].Value))
            {
                continue;
            }

            var term = refTerms[i].Value;
            if (term is Var v && !bound.Contains(v.Name) && RefVarCount(reference, v.Name) == 1)
            {
                continue;
            }

            if (RegoText.IsConstant(term))
            {
                if (!RegoText.Equal(term, ruleTerms[i].Value))
                {
                    return false;
                }

                continue;
            }

            return false;
        }

        return true;
    }

    // compile.go refVarCount.
    private static int RefVarCount(Ref reference, string name) =>
        reference.Terms.Count(t => t.Value is Var x && x.Name == name);

    // compile.go refHasVarTerm: whether any term past the head is non-constant.
    private static bool RefHasVarTerm(Ref reference) => reference.Terms.Skip(1).Any(t => !RegoText.IsConstant(t.Value));

    // compile.go expandRefVars: the concrete refs the ref can resolve to, replacing each variable term whose values
    // are known. Unresolvable terms, and expansions that would exceed MaxRefExpansion, are left as they are, so the
    // result is never narrower than what the policy can reference, and never empty.
    private static List<Ref> ExpandRefVars(Ref reference, IReadOnlyDictionary<string, List<AstValue>> known)
    {
        var expanded = new List<Ref> { reference };
        for (var i = 1; i < reference.Terms.Count; i++)
        {
            if (RegoText.IsConstant(reference.Terms[i].Value))
            {
                continue;
            }

            // No values means the body cannot be satisfied; narrowing to zero refs would drop every edge on the
            // strength of this analysis alone.
            if (TermValues(reference.Terms[i].Value, known) is not { Count: > 0 } values)
            {
                continue;
            }

            // Leave this term dynamic rather than discard earlier narrowing.
            if (expanded.Count * values.Count > MaxRefExpansion)
            {
                continue;
            }

            var next = new List<Ref>(expanded.Count * values.Count);
            foreach (var prefix in expanded)
            {
                foreach (var value in values)
                {
                    var terms = prefix.Terms.ToArray();
                    terms[i] = new Term(value) { Location = prefix.Terms[i].Location };
                    next.Add(new Ref(terms));
                }
            }

            expanded = next;
        }

        return expanded;
    }

    // compile.go sortGraphNodes: by location, then head ref.
    private static List<Rule> SortNodes(IEnumerable<Rule> rules)
    {
        var list = rules.ToList();
        var ordered = list.OrderBy(r => r.Location, LocationComparer.Instance)
                          .ThenBy(r => r.Head.Reference, Comparer<Ref>.Create((x, y) => AstComparer.Compare(x, y)))
                          .ToList();
        return ordered;
    }

    private void AddNode(Rule rule)
    {
        if (this.nodeSet.Add(rule))
        {
            this.nodes.Add(rule);
        }
    }

    private void AddDependency(Rule u, Rule v, bool dynamic)
    {
        this.AddNode(u);
        this.AddNode(v);
        if (!this.adjacency.TryGetValue(u, out var edges))
        {
            edges = new Dictionary<Rule, bool>(ReferenceEqualityComparer.Instance);
            this.adjacency[u] = edges;
        }

        // An edge any ref selects statically is static.
        edges[v] = edges.TryGetValue(v, out var existing) ? existing && dynamic : dynamic;
    }

    // compile.go varBindingAt: a variable the body expression at Index binds to a finite set of constant values.
    private sealed record VarBindingAt(int Index, string Name, List<AstValue> Values);
}
