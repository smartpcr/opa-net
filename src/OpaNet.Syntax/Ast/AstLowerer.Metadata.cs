// -----------------------------------------------------------------------
// <copyright file="AstLowerer.Metadata.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpaNet.Rego.Syntax;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

/// <content>
/// <c># METADATA</c> blocks (parser.go metadataParser, annotations.go attachAnnotationsNodes/attachRuleAnnotations).
/// </content>
public static partial class AstLowerer
{
    /// <summary>
    /// compile.go parseMetadataBlocks for a module lowered without <see cref="ParserOptions.ProcessAnnotations"/>
    /// (annotations.go recordMetadata, parseMetadataBlocks, checkAnnotationScopes, attachRuleAnnotations): parses its
    /// <c># METADATA</c> comments and attaches them to the statements below, as the parser would have.
    /// </summary>
    /// <param name="module">The module; its rules get their annotations attached, as upstream mutates them.</param>
    /// <returns>A copy of the module carrying the annotations, and the metadata errors.</returns>
    public static (Module Module, IReadOnlyList<Diagnostic> Diagnostics) ParseMetadataBlocks(Module module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var diagnostics = new List<Diagnostic>();

        // recordMetadata: once comment rows are gone there is nothing to attach to.
        if (module.Comments.Count == 0 || module.Comments.Any(c => c.Location is null))
        {
            return (module, diagnostics);
        }

        var comments = module.Comments
            .Select(c => (c, c.Location!.Row, c.Location.Col, System.Text.Encoding.UTF8.GetString(c.Text.Span)))
            .ToList();
        var statements = new List<AstNode> { module.Package };
        statements.AddRange(module.Imports);
        statements.AddRange(module.Rules);
        var annotations = new MetadataBinder(null, comments, diagnostics).Bind(statements, module.Rules);
        var copy = new Module
        {
            Package = module.Package,
            Imports = module.Imports,
            Rules = module.Rules,
            Annotations = annotations,
            Comments = [.. comments.Select(c => c.Item1)],
            RegoVersion = module.RegoVersion,
            Location = module.Location,
        };
        foreach (var rule in copy.Rules)
        {
            for (var r = rule; r is not null; r = r.Else)
            {
                r.Module = copy;
            }
        }

        return (copy, diagnostics);
    }

    private sealed partial class MetadataBinder(SourceText? source, List<(Comment Comment, int Row, int Col, string Text)> comments, List<Diagnostic> diagnostics)
    {
        public IReadOnlyList<Annotations> Bind(IEnumerable<AstNode> statements, IReadOnlyList<Rule> rules)
        {
            var below = statements
                .Where(s => s.Location is not null)
                .OrderBy(s => s.Location!.Row)
                .ToList();
            var all = new List<Annotations>();
            foreach (var block in Blocks(comments).ToList())
            {
                var location = block[0].Comment.Location!;
                var raw = this.Parse(block);
                if (raw is null)
                {
                    continue;
                }

                // metadataParser.Parse writes the block text into the METADATA comment's own (shared) location.
                location = location with { Text = BlockText(block) };
                var index = comments.FindIndex(c => ReferenceEquals(c.Comment, block[0].Comment));
                comments[index] = comments[index] with { Comment = new Comment { Text = block[0].Comment.Text, Location = location } };

                var node = below.FirstOrDefault(s => s.Location!.Row > location.Row);
                var scope = raw.Scope ?? node switch
                {
                    Rule => raw.Entrypoint ? "document" : "rule",
                    Package => "package",
                    Import => "import",
                    _ => string.Empty,
                };
                if (!this.CheckScope(scope, raw.Entrypoint, node, location))
                {
                    continue;
                }

                all.Add(new Annotations
                {
                    Scope = scope,
                    Title = raw.Title,
                    Entrypoint = raw.Entrypoint,
                    Description = raw.Description,
                    Organizations = raw.Organizations,
                    RelatedResources = raw.RelatedResources,
                    Authors = raw.Authors,
                    Schemas = raw.Schemas,
                    Custom = raw.Custom,
                    Location = location,
                });
                this.targets[all[^1]] = node;
            }

            AttachToRules(all, rules);
            return all;
        }

        private readonly Dictionary<Annotations, AstNode?> targets = new(ReferenceEqualityComparer.Instance);

        // metadataParser.Parse rebuilds the block text as "# METADATA" plus "# " and each YAML line.
        private static string BlockText(List<(Comment Comment, int Row, int Col, string Text)> block) =>
            string.Concat(block.Skip(1).Select(c => "\n# " + (c.Text.StartsWith(' ') ? c.Text[1..] : c.Text)).Prepend("# METADATA"));

        // The comments of each block: a METADATA comment at column 1 and the column-1 comments on the rows right below.
        private static IEnumerable<List<(Comment Comment, int Row, int Col, string Text)>> Blocks(
            List<(Comment Comment, int Row, int Col, string Text)> comments)
        {
            for (var i = 0; i < comments.Count;)
            {
                if (!IsMetadata(comments[i]))
                {
                    i++;
                    continue;
                }

                var end = i + 1;
                while (end < comments.Count && comments[end].Col == 1 && comments[end].Row - 1 == comments[end - 1].Row && !IsMetadata(comments[end]))
                {
                    end++;
                }

                yield return comments.GetRange(i, end - i);
                i = end;
            }
        }

        private static bool IsMetadata((Comment Comment, int Row, int Col, string Text) c) =>
            c.Col == 1 && c.Text.Trim().StartsWith("METADATA", StringComparison.Ordinal);

        private bool CheckScope(string scope, bool entrypoint, AstNode? node, Location location)
        {
            string? required = scope switch
            {
                "rule" or "document" => node is Rule ? null : "rule",
                "package" or "subpackages" => node is Package ? null : "package",
                _ => string.Empty,
            };
            if (required == string.Empty)
            {
                this.Report(location, $"invalid annotation scope '{scope}'. Use one of 'rule', 'document', 'package', or 'subpackages'");
                return false;
            }

            if (required is not null)
            {
                var have = node switch { Rule => "rule", Package => "package", Import => "import", _ => "unknown" };
                this.Report(location, $"annotation scope '{scope}' must be applied to {required} (have {have})");
                return false;
            }

            if (entrypoint && scope is not ("document" or "package"))
            {
                this.Report(location, $"annotation entrypoint applied to non-document or package scope '{scope}'");
                return false;
            }

            return true;
        }

        // Location.Offset counts UTF-8 bytes; the diagnostic span is in UTF-16 units, so convert from row/column.
        private void Report(Location location, string message)
        {
            if (source is null)
            {
                diagnostics.Add(Diagnostic.Error(DiagnosticCodes.ParseError, message, location));
                return;
            }

            var start = source.GetOffset(location);
            var span = new TextSpan(start, start < source.Length ? 1 : 0);
            diagnostics.Add(Diagnostic.Error(DiagnosticCodes.ParseError, message, location, span));
        }

        // Each rule gets the document-scoped annotations for its path, then claims the nearest unclaimed rule-scoped one
        // above it.
        private void AttachToRules(List<Annotations> all, IReadOnlyList<Rule> rules)
        {
            var claimed = new HashSet<Annotations>(ReferenceEqualityComparer.Instance);
            foreach (var rule in rules)
            {
                var key = GroundKey(rule.Head.Reference);
                var row = 2 * (rule.Location?.Row ?? 0);
                var attached = new List<Annotations>();
                Annotations? claim = null;
                foreach (var a in all)
                {
                    if (!this.targets.TryGetValue(a, out var node) || node is not Rule target || GroundKey(target.Head.Reference) != key)
                    {
                        continue;
                    }

                    if (a.Scope == "document")
                    {
                        attached.Add(a);
                    }
                    else if (a.Scope == "rule" && (2 * a.Location!.Row) + 1 <= row && !claimed.Contains(a))
                    {
                        attached.Add(a);
                        claim = a;
                    }
                }

                // The rule claims the last pending rule-scoped annotation; earlier ones stay pending for later rules.
                if (claim is not null)
                {
                    claimed.Add(claim);
                }

                rule.SetAnnotations(attached);
            }
        }

        private static string GroundKey(Ref reference)
        {
            var parts = new List<string> { reference.Terms[0].Value is Var v ? "v:" + v.Name : "?" };
            foreach (var term in reference.Terms.Skip(1))
            {
                if (term.Value is StringValue s)
                {
                    parts.Add("s:" + s.Value);
                }
                else if (term.Value is NumberValue or BooleanValue or NullValue)
                {
                    parts.Add("t:" + term.Value);
                }
                else
                {
                    break;
                }
            }

            return string.Join("\u0000", parts);
        }
    }
}
