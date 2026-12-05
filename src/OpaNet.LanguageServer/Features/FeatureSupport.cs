// -----------------------------------------------------------------------
// <copyright file="FeatureSupport.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Features;

using System.Globalization;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>Converts between LSP positions and UTF-16 offsets of a <see cref="SourceText"/>.</summary>
internal static class LspText
{
    /// <summary>Returns the offset of <paramref name="position"/>; <c>-32602</c> when the line does not exist.</summary>
    public static int ToOffset(SourceText text, Position position)
    {
        if (position.Line < 0 || position.Line >= text.LineCount || position.Character < 0)
        {
            throw new StreamJsonRpc.LocalRpcException($"Position {position.Line}:{position.Character} is outside the document.")
            {
                ErrorCode = LspErrorCodes.InvalidParams,
            };
        }

        return text.GetOffset(new LinePosition(position.Line, position.Character));
    }

    /// <summary>Returns the LSP range of <paramref name="span"/>.</summary>
    public static Protocol.Range ToRange(SourceText text, TextSpan span)
    {
        var range = text.GetLinePositionSpan(span);
        return new Protocol.Range(new Position(range.Start.Line, range.Start.Character), new Position(range.End.Line, range.End.Character));
    }
}

/// <summary>
/// Reads declarations straight from the lossless tree, so features keep working on rules the lowerer dropped for
/// syntax errors (a broken rule still has a head).
/// </summary>
internal static class SyntaxQueries
{
    /// <summary>Returns the package path text (<c>a.b</c>) and its node, or <see langword="null"/> when missing.</summary>
    public static (string Path, SyntaxNode Node)? Package(SyntaxTree tree)
    {
        var declaration = tree.Root.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.PackageDeclaration);
        var path = declaration?.ChildNodes().FirstOrDefault(n => n.Kind is SyntaxKind.Ref or SyntaxKind.Variable);
        return path is null || path.Span.IsEmpty ? null : (Compact(path.ToString()), path);
    }

    /// <summary>Returns the top-level rules that have a head name, in source order.</summary>
    public static IEnumerable<RuleDeclaration> Rules(SyntaxTree tree)
    {
        foreach (var rule in tree.Root.ChildNodes().Where(n => n.Kind == SyntaxKind.Rule))
        {
            var head = rule.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.RuleHead);
            var name = head?.ChildNodes().FirstOrDefault();
            if (head is null || name is null || name.Kind is not (SyntaxKind.Variable or SyntaxKind.Ref) || name.Span.IsEmpty)
            {
                continue;
            }

            yield return new RuleDeclaration(
                rule,
                head,
                name,
                Compact(name.ToString()),
                head.ChildNodes().Any(n => n.Kind == SyntaxKind.RuleArguments),
                rule.ChildTokens().Any(t => t.Kind == SyntaxKind.DefaultKeyword));
        }
    }

    /// <summary>Returns the segments of every import path, e.g. <c>["rego", "v2"]</c>.</summary>
    public static IEnumerable<IReadOnlyList<string>> Imports(SyntaxTree tree) =>
        tree.Root.ChildNodes()
            .Where(n => n.Kind == SyntaxKind.ImportDeclaration)
            .Select(n => n.ChildNodes().FirstOrDefault(c => c.Kind is SyntaxKind.Ref or SyntaxKind.Variable))
            .Where(r => r is not null)
            .Select(r => (IReadOnlyList<string>)[.. r!.DescendantTokens().Where(t => t.Kind == SyntaxKind.IdentifierToken).Select(t => t.Text)]);

    /// <summary>
    /// Returns every import with the name it binds: the <c>as</c> alias, else the last path segment
    /// (<c>import data.lib.add as plus</c> binds <c>plus</c> to <c>["data", "lib", "add"]</c>).
    /// </summary>
    public static IEnumerable<(IReadOnlyList<string> Path, string Name)> ImportBindings(SyntaxTree tree)
    {
        foreach (var declaration in tree.Root.ChildNodes().Where(n => n.Kind == SyntaxKind.ImportDeclaration))
        {
            var terms = declaration.ChildNodes().Where(c => c.Kind is SyntaxKind.Ref or SyntaxKind.Variable).ToList();
            if (terms.Count == 0)
            {
                continue;
            }

            IReadOnlyList<string> path = [.. terms[0].DescendantTokens().Where(t => t.Kind == SyntaxKind.IdentifierToken).Select(t => t.Text)];
            var alias = terms.Count > 1 ? Compact(terms[1].ToString()) : null;
            if (path.Count > 0)
            {
                yield return (path, string.IsNullOrEmpty(alias) ? path[^1] : alias);
            }
        }
    }

    /// <summary>Returns whether <paramref name="offset"/> lies inside a comment or a string literal.</summary>
    public static bool InCommentOrString(SyntaxTree tree, int offset)
    {
        foreach (var probe in new[] { offset, offset - 1 })
        {
            if (tree.Root.FindToken(Math.Max(0, probe)) is not { } token)
            {
                continue;
            }

            if (token.LeadingTrivia.Concat(token.TrailingTrivia)
                .Any(t => t.Kind == SyntaxKind.CommentTrivia && offset > t.Span.Start && offset <= t.Span.End))
            {
                return true;
            }

            if (token.Kind is >= SyntaxKind.StringToken and <= SyntaxKind.RawTemplateStringEndToken
                && offset > token.Span.Start && offset < token.Span.End)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Collapses runs of whitespace into one space.</summary>
    public static string Compact(string text) =>
        string.Join(' ', text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>A rule found in the tree.</summary>
/// <param name="Node">The <c>Rule</c> node.</param>
/// <param name="Head">The <c>RuleHead</c> node.</param>
/// <param name="NameNode">The head reference node.</param>
/// <param name="Name">The head reference text, e.g. <c>allow</c> or <c>p.q</c>.</param>
/// <param name="IsFunction">Whether the head has arguments.</param>
/// <param name="IsDefault">Whether this is a <c>default</c> rule.</param>
internal sealed record RuleDeclaration(SyntaxNode Node, SyntaxNode Head, SyntaxNode NameNode, string Name, bool IsFunction, bool IsDefault)
{
    /// <summary>Gets the first segment of <see cref="Name"/>: what a body in the same package refers to.</summary>
    public string FirstSegment => this.Name.Split('.', '[')[0];
}

/// <summary>Walks the Rego types of the workspace schemas (the same types the type checker assigns to <c>input</c>).</summary>
internal static class SchemaTypes
{
    private static readonly Ref InputSchemaRef = new([.. SchemaSet.RootRef.Terms, new Term(new StringValue("input"))]);

    /// <summary>
    /// Returns the type of <c>input</c>: the schema at <c>schema</c> (what <c>CheckTypes</c> reads), else the schema at
    /// <c>schema.input</c> (a <c>--schema</c> directory's <c>input.json</c>); <see langword="null"/> without one or when
    /// it is invalid (the compile already reports that).
    /// </summary>
    public static RegoType? InputType(SchemaSet? schemas)
    {
        if ((schemas?.Get(SchemaSet.RootRef) ?? schemas?.Get(InputSchemaRef)) is not { } schema)
        {
            return null;
        }

        try
        {
            return SchemaSet.LoadType(schema);
        }
        catch (SchemaException)
        {
            return null;
        }
    }

    /// <summary>Returns the type of <paramref name="key"/> in <paramref name="type"/>, or <see langword="null"/>.</summary>
    public static RegoType? Select(RegoType? type, string key) => type is null ? null : RegoTypes.Select(type, new StringValue(key));

    /// <summary>
    /// Returns the type of <c>input</c> inside the rule of <paramref name="module"/> at <paramref name="offset"/>: the
    /// workspace input type with the <c>input</c> entries of the <c>schemas</c> annotations in scope of that rule put
    /// over it, outermost scope first (subpackages, package, document, rule), as <c>CheckTypes</c> does. Outside a
    /// rule, the workspace input type.
    /// </summary>
    public static RegoType? InputTypeAt(SchemaSet? schemas, IReadOnlyList<Module> modules, Module? module, int offset)
    {
        var type = InputType(schemas);
        var rule = module?.Rules.FirstOrDefault(r => r.Location is { } l && offset >= l.Offset && offset <= l.Offset + l.Text.Length);
        var name = modules.Select((m, i) => (Module: m, Name: i.ToString(CultureInfo.InvariantCulture))).FirstOrDefault(n => ReferenceEquals(n.Module, module)).Name;
        if (module is null || rule is null || name is null
            || AnnotationSet.Build(modules.Select((m, i) => (i.ToString(CultureInfo.InvariantCulture), m))).Set is not { } set)
        {
            return type;
        }

        var scopes = set.GetSubpackagesScope(module.Package.Path)
            .Append(set.GetPackageScope(module.Package))
            .Append(set.GetDocumentScope(AnnotationSet.RulePath(module.Package, rule)))
            .Concat(set.GetRuleScope(name, rule));
        foreach (var binding in scopes.OfType<Annotations>().SelectMany(a => a.Schemas))
        {
            var terms = binding.Path.Terms;
            if (terms[0].Value is not Var { Name: "input" } || terms.Skip(1).Any(t => t.Value is not StringValue))
            {
                continue;
            }

            try
            {
                if ((binding.Schema is { } reference ? schemas?.Get(reference) : binding.Definition) is { } schema)
                {
                    type = Override([.. terms.Skip(1).Select(t => ((StringValue)t.Value).Value)], type, SchemaSet.LoadType(schema));
                }
            }
            catch (SchemaException)
            {
            }
        }

        return type;
    }

    /// <summary>Returns the static properties of an object type (or of every object in an <c>any</c>), first wins.</summary>
    public static IReadOnlyList<(string Key, RegoType? Type)> Properties(RegoType? type)
    {
        var result = new List<(string, RegoType?)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Collect(RegoTypes.UnwrapRecursive(type));
        return result;

        void Collect(RegoType? current)
        {
            switch (current)
            {
                case ObjectType obj:
                    foreach (var property in obj.Static.Where(p => p.Key is StringValue && seen.Add(p.KeyText)))
                    {
                        result.Add((property.KeyText, property.Value));
                    }

                    break;
                case AnyType any:
                    foreach (var member in any.Of)
                    {
                        Collect(RegoTypes.UnwrapRecursive(member));
                    }

                    break;
            }
        }
    }

    /// <summary>Returns the display text of a type; an unknown type is <c>any</c>.</summary>
    public static string Describe(RegoType? type) => type?.ToString() ?? "any";

    /// <summary>
    /// Returns the <c>data</c> paths bound to a schema by a <c># METADATA</c> <c>schemas</c> entry in any module
    /// (<c>- data.users: schema.users</c> or an inline definition), with the schema's type. The first binding of a
    /// path wins; a reference to a missing or invalid schema is skipped (the compile reports it).
    /// </summary>
    public static IReadOnlyList<(IReadOnlyList<string> Path, RegoType Type)> DataBindings(SchemaSet? schemas, IReadOnlyList<Module> modules)
    {
        var result = new List<(IReadOnlyList<string>, RegoType)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in modules.SelectMany(m => m.Annotations).SelectMany(a => a.Schemas))
        {
            var terms = binding.Path.Terms;
            if (terms[0].Value is not Var { Name: "data" } || terms.Skip(1).Any(t => t.Value is not StringValue))
            {
                continue;
            }

            IReadOnlyList<string> path = [.. terms.Skip(1).Select(t => ((StringValue)t.Value).Value)];
            if (!seen.Add(string.Join('.', path)))
            {
                continue;
            }

            try
            {
                var schema = binding.Schema is { } reference ? schemas?.Get(reference) : binding.Definition;
                if (schema is not null)
                {
                    result.Add((path, SchemaSet.LoadType(schema)));
                }
            }
            catch (SchemaException)
            {
            }
        }

        return result;
    }

    /// <summary>Returns the kind of a type: <c>object</c>, <c>array</c>, <c>set</c>, a scalar name, <c>function</c> or <c>any</c>.</summary>
    public static string Kind(RegoType? type)
    {
        switch (RegoTypes.UnwrapRecursive(type))
        {
            case NullType:
                return "null";
            case BooleanType:
                return "boolean";
            case NumberType:
                return "number";
            case StringType:
                return "string";
            case ArrayType:
                return "array";
            case SetType:
                return "set";
            case ObjectType:
                return "object";
            case FunctionType:
                return "function";
            case AnyType any:
                var kinds = any.Of.Select(Kind).Distinct(StringComparer.Ordinal).ToList();
                return kinds.Count == 1 ? kinds[0] : "any";
            default:
                return "any";
        }
    }

    /// <summary>Returns <c>data.&lt;segments&gt;</c> as a ref.</summary>
    public static Ref DataRef(IEnumerable<string> segments) =>
        new([new Term(new Var("data")), .. segments.Select(s => new Term(new StringValue(s)))]);

    // check.go override: puts `value` at `path` within object type `type`, keeping its other properties.
    private static RegoType Override(IReadOnlyList<string> path, RegoType? type, RegoType value)
    {
        if (path.Count == 0)
        {
            return value;
        }

        var rest = path.Skip(1).ToList();
        if (RegoTypes.UnwrapRecursive(type) is not ObjectType obj)
        {
            return RegoTypes.NewObject([new StaticProperty(new StringValue(path[0]), Override(rest, null, value))], null);
        }

        var props = obj.Static.Select(p => p.Key is StringValue s && s.Value == path[0] ? p with { Value = Override(rest, p.Value, value) } : p).ToList();
        if (!obj.Static.Any(p => p.Key is StringValue s && s.Value == path[0]))
        {
            props.Add(new StaticProperty(new StringValue(path[0]), Override(rest, null, value)));
        }

        return RegoTypes.NewObject(props, obj.Dynamic);
    }
}

/// <summary>Resolves names to builtins of the workspace profile and to rules of the workspace.</summary>
internal static class Symbols
{
    /// <summary>Returns the builtin <paramref name="name"/> when the workspace profile has it (and it is no operator).</summary>
    public static BuiltinDescriptor? Builtin(Workspace workspace, string name, bool includeOperators = false) =>
        workspace.Capabilities.Builtins.FirstOrDefault(b => b.Name == name && (includeOperators || b.Infix is null));

    /// <summary>Returns <c>name(p1: T1, p2: T2) =&gt; R</c> with one parameter per declared argument.</summary>
    public static SignatureInformation BuiltinSignature(BuiltinDescriptor builtin)
    {
        var decl = builtin.Decl;
        var parameters = new List<ParameterInformation>();
        for (var i = 0; i < decl.Args.Count; i++)
        {
            parameters.Add(Parameter(builtin.Parameters.ElementAtOrDefault(i), $"arg{i}", string.Empty, decl.Args[i]));
        }

        if (decl.Variadic is not null)
        {
            parameters.Add(Parameter(builtin.Parameters.ElementAtOrDefault(decl.Args.Count), "args", "...", decl.Variadic));
        }

        var label = $"{builtin.Name}({string.Join(", ", parameters.Select(p => p.Label))}) => {SchemaTypes.Describe(decl.Result)}";
        return new SignatureInformation(label, builtin.Description is { Length: > 0 } d ? MarkupContent.Markdown(d) : null, parameters);

        static ParameterInformation Parameter(BuiltinParameter? metadata, string fallback, string suffix, RegoType? type) =>
            new(
                $"{metadata?.Name ?? fallback}{suffix}: {SchemaTypes.Describe(type)}",
                metadata?.Description is { Length: > 0 } d ? MarkupContent.Markdown(d) : null);
    }

    /// <summary>
    /// Resolves a reference to a path under <c>data</c>: <c>data.a.b</c>; a rule name of the document's package
    /// (from its tree or another module of the package); or the name a <c>data</c> import binds (its alias or last segment).
    /// </summary>
    public static IReadOnlyList<string>? DataPath(SyntaxTree tree, IReadOnlyList<Module> modules, IReadOnlyList<string> segments)
    {
        if (segments[0] == "data")
        {
            return [.. segments.Skip(1)];
        }

        var package = SyntaxQueries.Package(tree)?.Path.Split('.');
        if (package is not null
            && (SyntaxQueries.Rules(tree).Any(r => r.FirstSegment == segments[0])
                || RulesAt(modules, [.. package, segments[0]]).Any()))
        {
            return [.. package, .. segments];
        }

        var import = SyntaxQueries.ImportBindings(tree).FirstOrDefault(i => i.Path.Count > 1 && i.Path[0] == "data" && i.Name == segments[0]);
        return import.Path is null ? null : [.. import.Path.Skip(1), .. segments.Skip(1)];
    }

    /// <summary>Returns the rules whose package and head path (up to its first non-string term) is <paramref name="path"/>.</summary>
    public static IEnumerable<Rule> RulesAt(IReadOnlyList<Module> modules, IReadOnlyList<string> path)
    {
        foreach (var module in modules)
        {
            var package = module.Package.Path.Terms.Skip(1).Select(t => t.Value is StringValue s ? s.Value : null).ToList();
            if (package.Count >= path.Count || !package.SequenceEqual(path.Take(package.Count)))
            {
                continue;
            }

            foreach (var rule in module.Rules)
            {
                var head = rule.Head.Reference.Terms
                    .TakeWhile((t, i) => i == 0 ? t.Value is Var : t.Value is StringValue)
                    .Select(t => t.Value is Var v ? v.Name : ((StringValue)t.Value).Value);
                if (head.SequenceEqual(path.Skip(package.Count), StringComparer.Ordinal))
                {
                    yield return rule;
                }
            }
        }
    }

    /// <summary>Returns the titles and descriptions of the rules' <c># METADATA</c> blocks as markdown, or <see langword="null"/>.</summary>
    public static string? Documentation(IEnumerable<Rule> rules)
    {
        var parts = rules
            .SelectMany(r => r.Annotations)
            .Distinct()
            .SelectMany(a => new[] { a.Title is { Length: > 0 } title ? $"**{title}**" : null, a.Description })
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }
}
