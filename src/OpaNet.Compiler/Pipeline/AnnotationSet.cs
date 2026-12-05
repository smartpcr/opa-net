// -----------------------------------------------------------------------
// <copyright file="AnnotationSet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/annotations.go (AnnotationSet, BuildAnnotationSet, add, Get*Scope,
// Chain, annotationTreeNode, statementBelow, GetTargetPath) and check.go (errAnnotationRedeclared) at commit
// 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;

/// <summary>One link of an annotation chain (<c>ast.AnnotationsRef</c>).</summary>
/// <param name="Path">The path of the annotated node: the rule's ground head prefix or the package path.</param>
/// <param name="Annotations">The annotations, or <see langword="null"/> for the leading entry of an unannotated rule.</param>
/// <param name="Location">The location of the annotated node.</param>
public sealed record AnnotationsRef(Ref Path, Annotations? Annotations, Location? Location);

/// <summary>
/// The annotations of a compilation indexed by scope (<c>ast.AnnotationSet</c>). Upstream keys rule-scoped entries by
/// rule pointer; rewrite stages here replace rules (keeping their locations), so they are keyed by the declaring
/// module's name (unique within a compilation) and the rule's location.
/// </summary>
public sealed class AnnotationSet
{
    private readonly Dictionary<(string Module, Location Location), List<Annotations>> byRule = [];
    private readonly Dictionary<string, Package> packages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Annotations> byPackage = new(StringComparer.Ordinal);
    private readonly TreeNode byPath = new();
    private readonly Dictionary<Annotations, (AstNode Node, Ref Path)> targets = new(ReferenceEqualityComparer.Instance);

    private AnnotationSet()
    {
    }

    /// <summary>
    /// annotations.go BuildAnnotationSet: indexes every module's annotations by the statement below each; a second
    /// <c>package</c>, <c>document</c> or <c>subpackages</c> annotation for the same path is an error.
    /// </summary>
    /// <param name="modules">The modules with their compilation names, sorted by name for stable errors.</param>
    /// <returns>The set, or <see langword="null"/> with the errors.</returns>
    public static (AnnotationSet? Set, IReadOnlyList<Diagnostic> Errors) Build(IEnumerable<(string Name, Module Module)> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var set = new AnnotationSet();
        var errors = new List<Diagnostic>();
        foreach (var (name, module) in modules)
        {
            set.packages[name] = module.Package;
            var below = StatementBelow(module);
            foreach (var a in module.Annotations)
            {
                if (a.Location is not null && below(a.Location.Row) is { } node && set.Add(a, node, name, module.Package) is { } error)
                {
                    errors.Add(error);
                }
            }
        }

        return errors.Count > 0 ? (null, errors) : (set, errors);
    }

    /// <summary>annotations.go GetTargetPath for a rule: <c>rule.Ref().GroundPrefix()</c>, rooted at its package.</summary>
    /// <param name="package">The package declaring <paramref name="rule"/>.</param>
    /// <param name="rule">The rule.</param>
    /// <returns>The path, e.g. <c>data.x.p</c>.</returns>
    public static Ref RulePath(Package package, Rule rule)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(rule);
        return RegoText.GroundPrefix(RegoText.Extend(package.Path, rule.Head.Reference));
    }

    /// <summary>Returns the rule-scoped annotations of <paramref name="rule"/>.</summary>
    /// <param name="module">The name of the module declaring <paramref name="rule"/>.</param>
    /// <param name="rule">The rule.</param>
    /// <returns>The annotations in source order.</returns>
    public IReadOnlyList<Annotations> GetRuleScope(string module, Rule rule)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Location is not null && this.byRule.TryGetValue((module, rule.Location), out var list) ? list : [];
    }

    /// <summary>Returns the <c>subpackages</c> annotations on the way to <paramref name="path"/>, root first.</summary>
    /// <param name="path">A package path.</param>
    /// <returns>The annotations.</returns>
    public IReadOnlyList<Annotations> GetSubpackagesScope(Ref path)
    {
        var result = new List<Annotations>();
        var node = this.byPath;
        foreach (var term in path.Terms)
        {
            if (!node.Children.TryGetValue(Key(term), out node))
            {
                break;
            }

            if (node.Value is not null)
            {
                result.Add(node.Value);
            }
        }

        return result;
    }

    /// <summary>Returns the <c>document</c> annotation at <paramref name="path"/>, or <see langword="null"/>.</summary>
    /// <param name="path">A rule's ground head prefix.</param>
    /// <returns>The annotation.</returns>
    public Annotations? GetDocumentScope(Ref path) => this.byPath.Get(path)?.Value;

    /// <summary>Returns the <c>package</c> annotation of <paramref name="package"/>, or <see langword="null"/>.</summary>
    /// <param name="package">The package.</param>
    /// <returns>The annotation.</returns>
    public Annotations? GetPackageScope(Package package) =>
        this.byPackage.TryGetValue(RegoText.Format(package.Path), out var a) ? a : null;

    /// <summary>
    /// annotations.go Chain: the rule's own annotations nearest first (or a bare entry for the rule), then its
    /// document, package and subpackages annotations, innermost first.
    /// </summary>
    /// <param name="module">The name of the module declaring <paramref name="rule"/>.</param>
    /// <param name="rule">The rule.</param>
    /// <returns>The chain; never empty.</returns>
    /// <exception cref="ArgumentException"><paramref name="module"/> was not part of the set's compilation.</exception>
    public IReadOnlyList<AnnotationsRef> Chain(string module, Rule rule)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(rule);
        if (!this.packages.TryGetValue(module, out var package))
        {
            throw new ArgumentException($"Module '{module}' is not part of this annotation set.", nameof(module));
        }

        var path = RulePath(package, rule);
        var refs = new List<AnnotationsRef>();
        var own = this.GetRuleScope(module, rule);
        if (own.Count > 0)
        {
            refs.AddRange(own.OrderByDescending(a => a.Location, LocationComparer.Instance).Select(this.RefOf));
        }
        else
        {
            refs.Add(new AnnotationsRef(path, null, rule.Location));
        }

        if (this.GetDocumentScope(path) is { } document)
        {
            refs.Add(this.RefOf(document));
        }

        if (this.GetPackageScope(package) is { } pkg)
        {
            refs.Add(this.RefOf(pkg));
        }

        refs.AddRange(this.GetSubpackagesScope(package.Path).Reverse().Select(this.RefOf));
        return refs;
    }

    // location.go Location.String.
    internal static string FormatLocation(Location? location) => location switch
    {
        null => string.Empty,
        { File.Length: > 0 } => $"{location.File}:{location.Row}",
        { Text.Length: > 0 } => location.Text,
        _ => $"{location.Row}:{location.Col}",
    };

    // annotations.go statementBelow: the top-most package, import or rule below a row, skipping unlocated ones.
    private static Func<int, AstNode?> StatementBelow(Module module)
    {
        var statements = new List<AstNode> { module.Package };
        statements.AddRange(module.Imports);
        statements.AddRange(module.Rules);
        var byRow = statements.Where(s => s.Location is not null).OrderBy(s => s.Location!.Row).ToList();
        return row => byRow.FirstOrDefault(s => s.Location!.Row > row);
    }

    private static string Key(Term term) => RegoText.Format(term);

    private static Diagnostic Redeclared(Annotations a, Location? other) =>
        Diagnostic.Error(DiagnosticCodes.TypeError, $"{a.Scope} annotation redeclared: {FormatLocation(other)}", a.Location);

    private AnnotationsRef RefOf(Annotations a)
    {
        var (node, path) = this.targets[a];
        return new AnnotationsRef(path, a, node.Location);
    }

    // annotations.go AnnotationSet.add; scopes not fitting their node were rejected by the parser.
    private Diagnostic? Add(Annotations a, AstNode node, string module, Package package)
    {
        switch (a.Scope)
        {
            case "rule" when node is Rule { Location: { } ruleLocation } rule:
                this.targets[a] = (rule, RulePath(package, rule));
                if (!this.byRule.TryGetValue((module, ruleLocation), out var list))
                {
                    this.byRule[(module, ruleLocation)] = list = [];
                }

                list.Add(a);
                break;
            case "package" when node is Package pkg:
                var key = RegoText.Format(pkg.Path);
                if (this.byPackage.TryGetValue(key, out var existing))
                {
                    return Redeclared(a, existing.Location);
                }

                this.targets[a] = (pkg, pkg.Path);
                this.byPackage[key] = a;
                break;
            case "document" when node is Rule rule:
                var path = RulePath(package, rule);
                if (this.byPath.Get(path)?.Value is { } x)
                {
                    return Redeclared(a, x.Location);
                }

                this.targets[a] = (rule, path);
                this.byPath.Insert(path, a);
                break;
            case "subpackages" when node is Package pkg:
                var found = this.byPath.Get(pkg.Path);
                if (found?.Value is not null)
                {
                    return Redeclared(a, found.Value.Location);
                }

                this.targets[a] = (pkg, pkg.Path);
                this.byPath.Insert(pkg.Path, a);
                break;
        }

        return null;
    }

    private sealed class TreeNode
    {
        public Annotations? Value { get; set; }

        public Dictionary<string, TreeNode> Children { get; } = new(StringComparer.Ordinal);

        public void Insert(Ref path, Annotations value)
        {
            var node = this;
            foreach (var term in path.Terms)
            {
                if (!node.Children.TryGetValue(Key(term), out var child))
                {
                    node.Children[Key(term)] = child = new TreeNode();
                }

                node = child;
            }

            node.Value = value;
        }

        public TreeNode? Get(Ref path)
        {
            var node = this;
            foreach (var term in path.Terms)
            {
                if (!node.Children.TryGetValue(Key(term), out node))
                {
                    return null;
                }
            }

            return node;
        }
    }
}
