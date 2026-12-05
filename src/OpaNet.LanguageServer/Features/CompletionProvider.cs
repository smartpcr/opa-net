// -----------------------------------------------------------------------
// <copyright file="CompletionProvider.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Features;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>
/// <c>textDocument/completion</c> (architecture.md 4.4.1). The word before the cursor (identifier characters and
/// dots) is read from the text, so completion works on any document state, broken rules included. Offers:
/// <list type="bullet">
/// <item>keywords of the document's baseline and keyword imports;</item>
/// <item>builtins of the workspace capabilities profile (<c>Capabilities.Supported</c>), so a builtin the engine
/// cannot execute is never offered (C-12); operators, <c>internal.*</c> and deprecated builtins are left out;</item>
/// <item>rules of the document's package (read from the tree) and of other workspace modules in that package;</item>
/// <item>names bound by <c>data</c> and <c>input</c> imports; after such a name and a dot, the members of the
/// imported path (<c>import data.lib</c> makes <c>lib.</c> complete like <c>data.lib.</c>);</item>
/// <item>after <c>data.</c>, the next segment of every workspace package and rule path, and of every path a
/// <c>schemas</c> annotation binds to a <c>SchemaSet</c> schema (then that schema's properties);</item>
/// <item>after <c>input.</c>, the properties of the input schema type with their types as detail.</item>
/// </list>
/// Items are filtered by the typed prefix and ordered by label; each carries the edit replacing the typed word.
/// </summary>
internal static class CompletionProvider
{
    private static readonly string[] Keywords =
        ["and", "as", "contains", "default", "else", "every", "false", "if", "import", "in", "not", "null", "or", "package", "some", "true", "with"];

    public static CompletionList Complete(DocumentState document, int offset, Workspace workspace, IReadOnlyList<Module> modules)
    {
        var tree = document.SyntaxTree;
        var text = tree.Source.Text;
        if (SyntaxQueries.InCommentOrString(tree, offset))
        {
            return new CompletionList(false, []);
        }

        var start = offset;
        while (start > 0 && IsWordChar(text[start - 1]))
        {
            start--;
        }

        var word = text[start..offset];
        var items = new Items(word, LspText.ToRange(tree.Source, TextSpan.FromBounds(start, offset)));
        var lastDot = word.LastIndexOf('.');
        if (lastDot >= 0)
        {
            var path = ResolveImport(tree, word[..lastDot].Split('.'));
            var segment = new Items(word[(lastDot + 1)..], LspText.ToRange(tree.Source, TextSpan.FromBounds(start + lastDot + 1, offset)));
            switch (path[0])
            {
                case "input":
                    AddInputMembers(segment, SchemaTypes.InputTypeAt(workspace.Schemas, modules, document.Module, offset), path);
                    break;
                case "data":
                    AddDataMembers(segment, WorkspacePaths(document, modules), path);
                    AddDataSchemaMembers(segment, SchemaTypes.DataBindings(workspace.Schemas, modules), path);
                    break;
            }

            items.AddRange(segment);
        }
        else
        {
            AddKeywords(items, tree);
            AddPackageRules(items, document, modules);
            AddImportBindings(items, document, modules);
            items.Add("input", CompletionItemKind.Variable, "input document");
            items.Add("data", CompletionItemKind.Variable, "data document");
        }

        AddBuiltins(items, workspace);
        return new CompletionList(false, items.Sorted());
    }

    private static bool IsWordChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.';

    private static void AddKeywords(Items items, SyntaxTree tree)
    {
        var keywords = SyntaxQueries.Imports(tree).Aggregate(KeywordSet.ForBaseline(tree.Options.Baseline), (set, path) => set.WithImport(path));
        foreach (var keyword in Keywords.Where(k => keywords.IsKeyword(k)))
        {
            items.Add(keyword, CompletionItemKind.Keyword, "keyword");
        }
    }

    // Rules a body of this document can name directly: its own (from the tree) and its package's in other modules.
    private static void AddPackageRules(Items items, DocumentState document, IReadOnlyList<Module> modules)
    {
        foreach (var rule in SyntaxQueries.Rules(document.SyntaxTree))
        {
            items.Add(rule.FirstSegment, rule.IsFunction ? CompletionItemKind.Function : CompletionItemKind.Variable, rule.IsFunction ? "function" : "rule");
        }

        if (SyntaxQueries.Package(document.SyntaxTree) is not { } package)
        {
            return;
        }

        foreach (var module in modules.Where(m => string.Join('.', PackageSegments(m)) == package.Path))
        {
            foreach (var rule in module.Rules.Where(r => r.Head.Reference.Terms[0].Value is Var))
            {
                var function = rule.Head.Kind == RuleKind.Function;
                items.Add(((Var)rule.Head.Reference.Terms[0].Value).Name, function ? CompletionItemKind.Function : CompletionItemKind.Variable, function ? "function" : "rule");
            }
        }
    }

    // Names bound by `data` and `input` imports (alias or last segment), typed by what the imported path names.
    private static void AddImportBindings(Items items, DocumentState document, IReadOnlyList<Module> modules)
    {
        var bindings = DataInputImports(document.SyntaxTree).ToList();
        if (bindings.Count == 0)
        {
            return;
        }

        var paths = WorkspacePaths(document, modules);
        foreach (var (path, name) in bindings)
        {
            if (path[0] == "input")
            {
                items.Add(name, CompletionItemKind.Variable, "import " + string.Join('.', path));
                continue;
            }

            var target = paths.FirstOrDefault(p => p.Segments.SequenceEqual(path.Skip(1), StringComparer.Ordinal));
            var kind = target?.Kind switch
            {
                DataPathKind.Function => CompletionItemKind.Function,
                DataPathKind.Rule => CompletionItemKind.Variable,
                _ => CompletionItemKind.Module,
            };
            items.Add(name, kind, "import " + string.Join('.', path));
        }
    }

    // Rewrites a dotted prefix whose root is an import binding (`lib` from `import data.lib`) to the imported path.
    private static string[] ResolveImport(SyntaxTree tree, string[] path)
    {
        if (path[0] is "input" or "data")
        {
            return path;
        }

        var import = DataInputImports(tree).FirstOrDefault(i => i.Name == path[0]);
        return import.Path is null ? path : [.. import.Path, .. path.Skip(1)];
    }

    private static IEnumerable<(IReadOnlyList<string> Path, string Name)> DataInputImports(SyntaxTree tree) =>
        SyntaxQueries.ImportBindings(tree).Where(i => i.Path[0] is "data" or "input");

    private static void AddInputMembers(Items items, RegoType? input, string[] path)
    {
        var type = input;
        foreach (var key in path.Skip(1))
        {
            type = SchemaTypes.Select(type, key);
        }

        foreach (var (key, value) in SchemaTypes.Properties(type))
        {
            items.Add(key, CompletionItemKind.Field, SchemaTypes.Describe(value));
        }
    }

    private static void AddDataMembers(Items items, IReadOnlyList<DataPath> paths, string[] path)
    {
        var prefix = path.Skip(1).ToArray();
        foreach (var candidate in paths)
        {
            if (candidate.Segments.Count <= prefix.Length || !candidate.Segments.Take(prefix.Length).SequenceEqual(prefix, StringComparer.Ordinal))
            {
                continue;
            }

            var next = candidate.Segments[prefix.Length];
            if (candidate.Kind != DataPathKind.Package && prefix.Length == candidate.Segments.Count - 1)
            {
                var function = candidate.Kind == DataPathKind.Function;
                items.Add(next, function ? CompletionItemKind.Function : CompletionItemKind.Variable, function ? "function" : "rule");
            }
            else
            {
                items.Add(next, CompletionItemKind.Module, prefix.Length < candidate.PackageLength ? "package" : "rule");
            }
        }
    }

    // Paths bound to a schema by a `schemas` annotation: their segments down to the binding, then the schema's properties.
    private static void AddDataSchemaMembers(Items items, IReadOnlyList<(IReadOnlyList<string> Path, RegoType Type)> bindings, string[] path)
    {
        var prefix = path.Skip(1).ToArray();
        foreach (var (bound, type) in bindings)
        {
            if (bound.Count > prefix.Length && bound.Take(prefix.Length).SequenceEqual(prefix, StringComparer.Ordinal))
            {
                var leaf = bound.Count == prefix.Length + 1;
                items.Add(bound[prefix.Length], leaf ? CompletionItemKind.Field : CompletionItemKind.Module, leaf ? SchemaTypes.Describe(type) : "object");
            }
            else if (bound.Count <= prefix.Length && prefix.Take(bound.Count).SequenceEqual(bound, StringComparer.Ordinal))
            {
                AddInputMembers(items, type, ["data", .. prefix.Skip(bound.Count)]);
            }
        }
    }

    private static void AddBuiltins(Items items, Workspace workspace)
    {
        foreach (var builtin in workspace.Capabilities.Builtins.Where(b => b.Infix is null && !b.Deprecated && !b.Name.StartsWith("internal.", StringComparison.Ordinal)))
        {
            items.Add(builtin.Name, CompletionItemKind.Function, builtin.Decl.ToString(), builtin.Description is { Length: > 0 } d ? MarkupContent.Markdown(d) : null);
        }
    }

    // Package paths and rule paths under data. Rules come first so a rule wins a name it shares with a namespace.
    // The open document's rules are read from its tree, so a rule with a syntax error is still offered.
    private static IReadOnlyList<DataPath> WorkspacePaths(DocumentState document, IReadOnlyList<Module> modules)
    {
        var rules = new List<DataPath>();
        var packages = new List<DataPath>();
        foreach (var module in modules.Where(m => !ReferenceEquals(m, document.Module)))
        {
            var package = PackageSegments(module);
            packages.Add(new DataPath(package, package.Count, DataPathKind.Package));
            foreach (var rule in module.Rules)
            {
                var head = rule.Head.Reference.Terms
                    .TakeWhile((t, i) => i == 0 ? t.Value is Var : t.Value is StringValue)
                    .Select(t => t.Value is Var v ? v.Name : ((StringValue)t.Value).Value);
                rules.Add(new DataPath([.. package, .. head], package.Count, rule.Head.Kind == RuleKind.Function ? DataPathKind.Function : DataPathKind.Rule));
            }
        }

        if (SyntaxQueries.Package(document.SyntaxTree) is { } own)
        {
            var package = own.Path.Split('.');
            packages.Add(new DataPath(package, package.Length, DataPathKind.Package));
            foreach (var rule in SyntaxQueries.Rules(document.SyntaxTree))
            {
                var head = rule.Name.Split('[')[0].Split('.');
                rules.Add(new DataPath([.. package, .. head], package.Length, rule.IsFunction ? DataPathKind.Function : DataPathKind.Rule));
            }
        }

        return [.. rules, .. packages];
    }

    private static IReadOnlyList<string> PackageSegments(Module module) =>
        [.. module.Package.Path.Terms.Skip(1).Select(t => t.Value is StringValue s ? s.Value : t.Value.ToString() ?? string.Empty)];

    private enum DataPathKind
    {
        Package,
        Rule,
        Function,
    }

    private sealed record DataPath(IReadOnlyList<string> Segments, int PackageLength, DataPathKind Kind);

    /// <summary>Items matching a typed prefix, deduplicated by label (the first added wins).</summary>
    private sealed class Items(string prefix, Protocol.Range range)
    {
        private readonly Dictionary<string, CompletionItem> byLabel = new(StringComparer.Ordinal);

        public void Add(string label, int kind, string? detail, MarkupContent? documentation = null)
        {
            if (label.Length > 0 && label.StartsWith(prefix, StringComparison.Ordinal) && !this.byLabel.ContainsKey(label))
            {
                this.byLabel[label] = new CompletionItem(label, kind, detail, documentation, new TextEdit(range, label));
            }
        }

        public void AddRange(Items other)
        {
            foreach (var item in other.byLabel.Values)
            {
                this.byLabel.TryAdd(item.Label, item);
            }
        }

        public IReadOnlyList<CompletionItem> Sorted() => [.. this.byLabel.Values.OrderBy(i => i.Label, StringComparer.Ordinal)];
    }
}
