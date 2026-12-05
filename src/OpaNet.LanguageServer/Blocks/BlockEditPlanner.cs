// -----------------------------------------------------------------------
// <copyright file="BlockEditPlanner.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.Json;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Features;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;
using StreamJsonRpc;

/// <summary>
/// Plans <c>rego/applyBlockEdit</c> (architecture.md 3.6, 4.4.2; tech-spec 7.2): resolves the block ids of the
/// current projection, validates the edit in the fixed order of tech-spec 7.2.4 and returns minimal text edits on the
/// lossless tree. Pure: the document is never changed; the client applies the edits and sends <c>didChange</c>.
/// </summary>
public sealed partial class BlockEditPlanner
{
    private readonly BlockProjector projector;
    private readonly BuiltinCatalog? builtins;

    /// <summary>Initializes a new instance of the <see cref="BlockEditPlanner"/> class.</summary>
    /// <param name="projector">The projector that produced the ids the client holds; a type-less one when omitted.</param>
    /// <param name="builtins">The builtin catalog, for the arity of inserted calls; optional.</param>
    public BlockEditPlanner(BlockProjector? projector = null, BuiltinCatalog? builtins = null)
    {
        this.projector = projector ?? new BlockProjector(builtins: builtins);
        this.builtins = builtins;
    }

    /// <summary>Plans <paramref name="edit"/> against <paramref name="document"/>.</summary>
    /// <param name="document">The server's current document state (with the ids of its last projection).</param>
    /// <param name="edit">The edit.</param>
    /// <returns>The edits to apply, or the typed rejection.</returns>
    /// <exception cref="LocalRpcException"><c>-32801</c> when <see cref="BlockEdit.Version"/> is not the document version.</exception>
    public BlockEditResult Plan(DocumentState document, BlockEdit edit)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(edit);
        if (edit.Version != document.Version)
        {
            throw new LocalRpcException($"The edit names version {edit.Version} but the document is at version {document.Version}.")
            {
                ErrorCode = LspErrorCodes.ContentModified,
            };
        }

        var model = this.projector.Project(document).Model;
        try
        {
            var changes = new Request(this, document, model, edit).Run();
            return new AppliedBlockEdit(
                document.Version,
                [.. changes.Select(c => new TextEdit(LspText.ToRange(document.SourceText, c.Span), c.NewText))]);
        }
        catch (Rejection rejection)
        {
            return new RejectedBlockEdit(document.Version, rejection.Code, rejection.Message);
        }
    }

    private static Rejection Reject(string code, string reason) => new(code, reason);

    private static Rejection Invalid(string reason) => new(BlockEditRejectionCodes.InvalidPayload, reason);

    private sealed class Rejection(string code, string reason) : Exception(reason)
    {
        public string Code => code;
    }

    // Where a block sits: its rule, its container (a group, or the iterate owning an `every` body) and its role.
    private sealed record Entry(RuleBlock Rule, ConditionBlock? Block, ConditionBlock? Parent, bool IsRuleBody, bool IsEveryBody);

    /// <content>One planning request: the document, its projection and the id index.</content>
    private sealed partial class Request
    {
        private readonly BlockEditPlanner owner;
        private readonly DocumentState document;
        private readonly SourceText text;
        private readonly SyntaxTree tree;
        private readonly ModuleModel model;
        private readonly BlockEdit edit;
        private readonly Dictionary<string, Entry> index = new(StringComparer.Ordinal);
        private System.Numerics.BigInteger? nextSlot;

        public Request(BlockEditPlanner owner, DocumentState document, ModuleModel model, BlockEdit edit)
        {
            this.owner = owner;
            this.document = document;
            this.text = document.SourceText;
            this.tree = document.SyntaxTree;
            this.model = model;
            this.edit = edit;
            foreach (var rule in model.Rules)
            {
                this.index.TryAdd(rule.Id, new Entry(rule, null, null, false, false));
                if (rule.Body is { } body)
                {
                    this.index.TryAdd(body.Id, new Entry(rule, body, null, true, false));
                    this.IndexChildren(rule, body);
                }
            }
        }

        public IReadOnlyList<TextChange> Run()
        {
            if (this.model.StaleScope == StaleScope.Module)
            {
                throw Reject(
                    BlockEditRejectionCodes.StaleModel,
                    "The package or an import has syntax errors, so the canvas is read-only until they are fixed.");
            }

            var ids = this.CheckAddressing();
            foreach (var id in ids.Where(id => !this.index.ContainsKey(id)))
            {
                throw Reject(BlockEditRejectionCodes.UnknownBlock, $"Block '{id}' does not exist at version {this.document.Version}.");
            }

            var stale = this.model.StaleRuleIds.ToHashSet(StringComparer.Ordinal);
            foreach (var id in ids.Where(id => stale.Contains(this.index[id].Rule.Id)))
            {
                throw Reject(
                    BlockEditRejectionCodes.StaleTarget,
                    $"Block '{id}' is in rule '{this.index[id].Rule.Name}', which has syntax errors; fix them in the text editor first.");
            }

            foreach (var id in ids.Where(id => this.index[id] is { } e && (e.Rule.Kind == RuleKind.Code || e.Block is CodeBlock)))
            {
                throw Reject(BlockEditRejectionCodes.UnmodelledTarget, $"Block '{id}' is shown as code; edit it in the text editor.");
            }

            var changes = this.edit.Op switch
            {
                BlockEditOp.Insert => this.Insert(),
                BlockEditOp.Move => this.Move(),
                BlockEditOp.Delete => this.Delete(),
                BlockEditOp.SetGroupKind => this.SetGroupKind(),
                BlockEditOp.SetOperator => this.SetOperator(),
                BlockEditOp.SetOperand => this.SetOperand(),
                BlockEditOp.InsertRule => this.InsertRule(),
                BlockEditOp.WrapInGroup => this.WrapInGroup(),
                _ => throw Invalid($"Unknown op '{this.edit.Op}'."),
            };
            return this.PostCheck(changes);
        }

        private void IndexChildren(RuleBlock rule, ConditionBlock block)
        {
            switch (block)
            {
                case GroupBlock group:
                    foreach (var child in group.Children)
                    {
                        this.index.TryAdd(child.Id, new Entry(rule, child, group, false, false));
                        this.IndexChildren(rule, child);
                    }

                    break;
                case IterateBlock { Body: { } body } iterate:
                    this.index.TryAdd(body.Id, new Entry(rule, body, iterate, false, true));
                    this.IndexChildren(rule, body);
                    break;
            }
        }

        // tech-spec 7.2.1: which of target / parent / index each op takes. Returns the ids to resolve, in order.
        private List<string> CheckAddressing()
        {
            var (target, parent, index) = (this.edit.Target, this.edit.Parent, this.edit.Index);
            var shape = this.edit.Op switch
            {
                BlockEditOp.Insert => target is null && parent is not null,
                BlockEditOp.Move => target is not null && parent is not null && index is not null,
                BlockEditOp.InsertRule => target is null && parent is null,
                _ => target is not null && parent is null && index is null,
            };
            if (!shape || index < 0)
            {
                throw Invalid($"'{Wire(this.edit.Op)}' does not take this combination of target, parent and index (tech-spec 7.2.1).");
            }

            var payload = this.edit.Payload;
            if (payload.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Object))
            {
                throw Invalid("The payload must be an object.");
            }

            List<string> ids = [.. new[] { target, parent }.OfType<string>()];
            if (this.edit.Op == BlockEditOp.WrapInGroup)
            {
                if (Property(payload, "ids") is not { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() == 0 ||
                    array.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
                {
                    throw Invalid("'wrapInGroup' needs a non-empty 'ids' array of block ids.");
                }

                ids.AddRange(array.EnumerateArray().Select(e => e.GetString()!));
            }

            return ids;
        }

        // architecture.md 3.6.3 rule 2: apply to an in-memory copy and reparse; a new error node rejects the edit.
        private IReadOnlyList<TextChange> PostCheck(IReadOnlyList<TextChange> changes)
        {
            if (changes.Count == 0)
            {
                return changes;
            }

            SourceText candidate;
            try
            {
                candidate = this.text.WithChanges(changes);
            }
            catch (ArgumentException)
            {
                throw Invalid("The edit's changes overlap; split it into two edits.");
            }

            var edited = Parser.Instance.Parse(candidate, this.tree.Options);
            if (NewErrors(this.tree, edited, changes).Select(e => ((string Message, int Start)?)e).FirstOrDefault() is { } fresh)
            {
                throw Reject(BlockEditRejectionCodes.WouldBreakSyntax, $"The edit would introduce a syntax error: {fresh.Message}");
            }

            return edited.ContainsErrors ? changes : this.Polish(changes, edited);
        }

        // The errors of `edited` that are not an error of `original` carried through `changes`. Errors are compared
        // by message and position, so an existing error that moves or changes shape (a stale sibling re-parsed
        // differently) counts as new; an original error that a change rewrites has no image and is dropped.
        private static IEnumerable<(string Message, int Start)> NewErrors(SyntaxTree original, SyntaxTree edited, IReadOnlyList<TextChange> changes)
        {
            var ordered = changes.OrderBy(c => c.Span.Start).ToList();
            var carried = new Dictionary<(string, int), int>();
            foreach (var (message, span) in Errors(original))
            {
                if (Map(span, ordered) is { } start)
                {
                    carried[(message, start)] = carried.GetValueOrDefault((message, start)) + 1;
                }
            }

            foreach (var (message, span) in Errors(edited))
            {
                var key = (message, span?.Start ?? -1);
                if (carried.GetValueOrDefault(key) > 0)
                {
                    carried[key]--;
                }
                else
                {
                    yield return key;
                }
            }
        }

        private static IEnumerable<(string Message, TextSpan? Span)> Errors(SyntaxTree tree) =>
            tree.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => (d.Message, d.Span))
                .Concat(tree.Root.DescendantNodesAndSelf().Where(n => n.Kind == SyntaxKind.ErrorNode).Select(n => ("error node", (TextSpan?)n.Span)));

        private static int? Map(TextSpan? span, List<TextChange> ordered)
        {
            if (span is not { } s)
            {
                return -1;
            }

            var delta = 0;
            foreach (var change in ordered)
            {
                if (change.Span.End <= s.Start)
                {
                    delta += change.NewText.Length - change.Span.Length;
                }
                else if (change.Span.Start < s.End)
                {
                    return null;
                }
            }

            return s.Start + delta;
        }

        // Formatter.FormatRange limited to each synthesised text; kept only when the result still parses as cleanly.
        private IReadOnlyList<TextChange> Polish(IReadOnlyList<TextChange> changes, SyntaxTree edited)
        {
            var ordered = changes.Select((c, i) => (c, i)).OrderBy(x => x.c.Span.Start).ThenBy(x => x.i).Select(x => x.c).ToList();
            var polished = new List<TextChange>(ordered.Count);
            var delta = 0;
            foreach (var change in ordered)
            {
                var region = new TextSpan(change.Span.Start + delta, change.NewText.Length);
                var newText = change.NewText;
                if (!region.IsEmpty)
                {
                    foreach (var format in Formatter.FormatRange(edited, region).Where(f => region.Contains(f.Span)).OrderByDescending(f => f.Span.Start))
                    {
                        var at = format.Span.Start - region.Start;
                        newText = newText[..at] + KeepIndentation(newText.Substring(at, format.Span.Length), format.NewText) + newText[(at + format.Span.Length)..];
                    }
                }

                polished.Add(change with { NewText = newText });
                delta += change.NewText.Length - change.Span.Length;
            }

            var reparsed = Parser.Instance.Parse(this.text.WithChanges(polished), this.tree.Options);
            return reparsed.ContainsErrors ? ordered : polished;
        }

        // The formatted text with the indentation of the planner's lines: the planner indents from the surrounding
        // source, and opa fmt's tab continuation indent would mix with a document indented by spaces.
        private static string KeepIndentation(string original, string formatted)
        {
            var before = original.Split('\n');
            var after = formatted.Split('\n');
            if (before.Length != after.Length)
            {
                return formatted;
            }

            for (var i = 1; i < after.Length; i++)
            {
                after[i] = before[i][..(before[i].Length - before[i].TrimStart(' ', '\t').Length)] + after[i].TrimStart(' ', '\t');
            }

            return string.Join('\n', after);
        }

        private static JsonElement? Property(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

        private static string Wire(BlockEditOp op) => JsonNamingPolicy.CamelCase.ConvertName(op.ToString());
    }
}
