// -----------------------------------------------------------------------
// <copyright file="SchemaTreeProvider.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Features;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;

/// <summary>
/// <c>rego/schemaTree</c> (architecture.md 4.4): the palette's tree of known paths, as two roots.
/// <list type="bullet">
/// <item><c>input</c>: the properties of the input schema, recursively;</item>
/// <item><c>data</c>: workspace packages (<c>package</c>), their rules (the kind of the type <c>CheckTypes</c>
/// inferred, or <c>function</c>), and paths a <c>schemas</c> annotation binds, expanded through the schema.</item>
/// </list>
/// Arrays and sets are leaves; children are ordered by key.
/// </summary>
internal static class SchemaTreeProvider
{
    // Bounds expansion of deep or self-referencing schemas.
    private const int MaxDepth = 16;

    public static IReadOnlyList<SchemaTreeNode> Tree(Workspace workspace, IReadOnlyList<Module> modules, TypeEnv? types) =>
        [FromType("input", SchemaTypes.InputType(workspace.Schemas), 0), Data(workspace, modules, types)];

    private static SchemaTreeNode FromType(string path, RegoType? type, int depth, IReadOnlySet<string>? skip = null)
    {
        var children = type is RecursiveType || depth >= MaxDepth
            ? []
            : SchemaTypes.Properties(type)
                .Where(p => skip is null || !skip.Contains(p.Key))
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => FromType(path + "." + p.Key, p.Type, depth + 1))
                .ToList();
        return new SchemaTreeNode(path, SchemaTypes.Kind(type), children);
    }

    private static SchemaTreeNode Data(Workspace workspace, IReadOnlyList<Module> modules, TypeEnv? types)
    {
        var root = new Node { Kind = "object" };
        foreach (var module in modules)
        {
            var package = module.Package.Path.Terms.Skip(1).Select(t => t.Value is StringValue s ? s.Value : t.Value.ToString() ?? string.Empty).ToList();
            var node = root.Walk(package, "package");
            foreach (var rule in module.Rules)
            {
                var head = rule.Head.Reference.Terms
                    .TakeWhile((t, i) => i == 0 ? t.Value is Var : t.Value is StringValue)
                    .Select(t => t.Value is Var v ? v.Name : ((StringValue)t.Value).Value)
                    .ToList();
                var leaf = node.Walk(head, "object");
                leaf.Kind = rule.Head.Kind == RuleKind.Function ? "function" : SchemaTypes.Kind(types?.GetByRef(SchemaTypes.DataRef([.. package, .. head])));
            }
        }

        foreach (var (path, type) in SchemaTypes.DataBindings(workspace.Schemas, modules))
        {
            var leaf = root.Walk(path, "object");
            leaf.Type ??= type;
            leaf.Kind = leaf.Kind is null or "object" ? SchemaTypes.Kind(type) : leaf.Kind;
        }

        return root.ToTree("data", 0);
    }

    private sealed class Node
    {
        public SortedDictionary<string, Node> Children { get; } = new(StringComparer.Ordinal);

        public string? Kind { get; set; }

        public RegoType? Type { get; set; }

        // Returns the node at `path`, creating missing nodes; nodes created on the way get `kind`.
        public Node Walk(IEnumerable<string> path, string kind)
        {
            var node = this;
            foreach (var segment in path)
            {
                if (!node.Children.TryGetValue(segment, out var child))
                {
                    node.Children[segment] = child = new Node();
                }

                child.Kind ??= kind;
                node = child;
            }

            return node;
        }

        public SchemaTreeNode ToTree(string path, int depth)
        {
            var children = this.Children.Select(c => c.Value.ToTree(path + "." + c.Key, depth + 1)).ToList();
            if (this.Type is not null)
            {
                children.AddRange(FromType(path, this.Type, depth, this.Children.Keys.ToHashSet(StringComparer.Ordinal)).Children);
                children.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            }

            return new SchemaTreeNode(path, this.Kind ?? "any", children);
        }
    }
}
