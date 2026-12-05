// -----------------------------------------------------------------------
// <copyright file="RuleTree.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (ModuleTreeNode, TreeNode) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;

/// <summary>
/// compile.go <c>ModuleTreeNode</c>: modules arranged by package path. Children are visited in key order so
/// every walk is deterministic (upstream iterates its map in random order).
/// </summary>
public sealed class ModuleTreeNode
{
    private readonly SortedDictionary<AstValue, ModuleTreeNode> children = new(Comparer<AstValue>.Create(AstComparer.Compare));

    internal ModuleTreeNode(AstValue? key, bool hide)
    {
        this.Key = key;
        this.Hide = hide;
    }

    /// <summary>Gets the path segment this node stands for; <see langword="null"/> at the root.</summary>
    public AstValue? Key { get; }

    /// <summary>Gets the modules whose package path ends here.</summary>
    public List<Module> Modules { get; } = [];

    /// <summary>Gets the children by key, in key order.</summary>
    public IReadOnlyDictionary<AstValue, ModuleTreeNode> Children => this.children;

    /// <summary>Gets a value indicating whether the node is under <c>data.system</c>.</summary>
    public bool Hide { get; }

    /// <summary>compile.go NewModuleTree.</summary>
    /// <param name="modules">The modules by name.</param>
    /// <returns>The root node.</returns>
    public static ModuleTreeNode Build(IReadOnlyDictionary<string, Module> modules)
    {
        var root = new ModuleTreeNode(null, false);
        foreach (var name in modules.Keys.Order(StringComparer.Ordinal))
        {
            var module = modules[name];
            var node = root;
            var path = module.Package.Path.Terms;
            for (var i = 0; i < path.Count; i++)
            {
                var key = path[i].Value;
                if (!node.children.TryGetValue(key, out var child))
                {
                    child = new ModuleTreeNode(key, i == 1 && key is StringValue { Value: "system" });
                    node.children[key] = child;
                }

                node = child;
            }

            node.Modules.Add(module);
        }

        return root;
    }

    /// <summary>Visits the tree depth-first; returning <see langword="true"/> skips a node's children.</summary>
    public void DepthFirst(Func<ModuleTreeNode, bool> f)
    {
        if (f(this))
        {
            return;
        }

        foreach (var child in this.children.Values)
        {
            child.DepthFirst(f);
        }
    }
}

/// <summary>compile.go <c>TreeNode</c>: rules arranged by the ground prefix of their refs.</summary>
public sealed class RuleTreeNode
{
    private readonly SortedDictionary<AstValue, RuleTreeNode> children = new(Comparer<AstValue>.Create(AstComparer.Compare));

    internal RuleTreeNode(AstValue? key)
    {
        this.Key = key;
    }

    /// <summary>Gets the path segment this node stands for; <see langword="null"/> at the root.</summary>
    public AstValue? Key { get; }

    /// <summary>Gets the rules stored at this node.</summary>
    public List<Rule> Values { get; } = [];

    /// <summary>Gets the children by key, in key order.</summary>
    public IReadOnlyDictionary<AstValue, RuleTreeNode> Children => this.children;

    /// <summary>Gets a value indicating whether the node is <c>data.system</c>.</summary>
    public bool Hide { get; internal set; }

    /// <summary>Gets or sets the rule index attached by <c>BuildRuleIndices</c>; <see langword="null"/> until then.</summary>
    public Indexing.IRuleIndex? Index { get; set; }

    /// <summary>compile.go NewRuleTree.</summary>
    /// <param name="moduleTree">The module tree.</param>
    /// <param name="ruleRef">Returns a rule's full ref (<c>Rule.Ref()</c>).</param>
    /// <returns>The root node.</returns>
    public static RuleTreeNode Build(ModuleTreeNode moduleTree, Func<Rule, Ref> ruleRef)
    {
        var root = new RuleTreeNode(moduleTree.Key);
        moduleTree.DepthFirst(m =>
        {
            foreach (var module in m.Modules)
            {
                if (module.Rules.Count == 0)
                {
                    root.Add(module.Package.Path.Terms, null);
                }

                foreach (var rule in module.Rules)
                {
                    root.Add(RegoText.GroundPrefix(ruleRef(rule)).Terms, rule);
                }
            }

            return false;
        });

        var system = root.Find([new Term(new Var("data")), new Term(new StringValue("system"))]);
        if (system is not null)
        {
            system.Hide = true;
        }

        return root;
    }

    /// <summary>TreeNode.Child: refs and calls never match a child.</summary>
    public RuleTreeNode? Child(AstValue key) =>
        key is Ref or Call ? null : this.children.GetValueOrDefault(key);

    /// <summary>TreeNode.Find: dereferences <paramref name="path"/> along the tree.</summary>
    public RuleTreeNode? Find(IReadOnlyList<Term> path)
    {
        var node = this;
        foreach (var term in path)
        {
            node = node.Child(term.Value);
            if (node is null)
            {
                return null;
            }
        }

        return node;
    }

    /// <summary>
    /// compile.go isVirtual: whether <paramref name="reference"/> is, or is inside or above, a virtual document --
    /// its ground prefix reaches a node with rules, or ends on a node of the tree.
    /// </summary>
    public bool IsVirtual(Ref reference)
    {
        var node = this;
        foreach (var term in RegoText.GroundPrefix(reference).Terms)
        {
            node = node.Child(term.Value);
            if (node is null)
            {
                return false;
            }

            if (node.Values.Count > 0)
            {
                return true;
            }
        }

        return true;
    }

    /// <summary>Visits the tree depth-first in key order; returning <see langword="true"/> skips a node's children.</summary>
    public void DepthFirst(Func<RuleTreeNode, bool> f)
    {
        if (f(this))
        {
            return;
        }

        foreach (var child in this.children.Values)
        {
            child.DepthFirst(f);
        }
    }

    private void Add(IReadOnlyList<Term> path, Rule? rule)
    {
        var node = this;
        foreach (var term in path)
        {
            var key = term.Value;
            if (node.Child(key) is not { } next)
            {
                next = new RuleTreeNode(key);
                node.children[key] = next;
            }

            node = next;
        }

        if (rule is not null)
        {
            node.Values.Add(rule);
        }
    }
}
