// -----------------------------------------------------------------------
// <copyright file="FeatureSupport.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Features;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;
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
}
