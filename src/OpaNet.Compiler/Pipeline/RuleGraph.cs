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
        var graph = new RuleGraph();
        foreach (var module in modules)
        {
            foreach (var rule in module.Rules)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    graph.AddNode(r);
                    WalkRuleDependencies(r, list, (b, dynamic) =>
                    {
                        for (var node = b; node is not null; node = node.Else)
                        {
                            graph.AddDependency(r, node, dynamic);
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

    // compile.go walkRuleDependencies, without variable narrowing: body refs first, then the head's.
    private static void WalkRuleDependencies(Rule rule, Func<Ref, IReadOnlyList<Rule>> list, Action<Rule, bool> f)
    {
        bool Visit(Ref reference)
        {
            var dynamic = RegoText.HasVarTerm(reference);
            foreach (var b in list(reference))
            {
                f(b, dynamic);
            }

            return false;
        }

        foreach (var expr in rule.Body.Exprs)
        {
            AstVisitor.WalkRefs(expr, Visit);
        }

        AstVisitor.WalkRefs(rule.Head, Visit);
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
}
