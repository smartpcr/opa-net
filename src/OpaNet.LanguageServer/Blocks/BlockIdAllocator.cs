// -----------------------------------------------------------------------
// <copyright file="BlockIdAllocator.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Collections.Immutable;
using OpaNet.Rego.Syntax;

/// <summary>One block id handed out by a projection, with the facts the next projection matches on (architecture.md 3.6.2).</summary>
/// <param name="Id">The block id.</param>
/// <param name="Kind">The block kind: <c>rule</c> for rules, else the condition kind.</param>
/// <param name="ParentId">The parent block id; <see langword="null"/> for rules.</param>
/// <param name="NormalizedText">The block's tokens joined by single spaces (trivia dropped).</param>
/// <param name="Index">The position among the parent's children (among the module's rules for rules).</param>
/// <param name="Green">The green node the block was projected from.</param>
public sealed record BlockIdEntry(string Id, string Kind, string? ParentId, string NormalizedText, int Index, GreenNode Green);

/// <summary>The ids of one projection and the per-document counter; immutable, stored on the document state.</summary>
/// <param name="Entries">The ids, in allocation order.</param>
/// <param name="Counter">The last number used for an <c>r&lt;n&gt;</c> / <c>b&lt;n&gt;</c> id.</param>
public sealed record BlockIdMap(ImmutableArray<BlockIdEntry> Entries, int Counter)
{
    /// <summary>Gets the map of a document that has not been projected yet.</summary>
    public static BlockIdMap Empty { get; } = new([], 0);
}

/// <summary>
/// Assigns block ids for one projection (architecture.md 3.6.2). Each new block takes the id of a block of the previous
/// projection, tried in order: (1) the same green node instance, (2) the same kind, parent id and normalized text,
/// (3) the same kind, parent id and sibling position. Unmatched blocks get a fresh <c>r&lt;n&gt;</c> / <c>b&lt;n&gt;</c>.
/// Blocks must be allocated parent first so parent ids are known.
/// </summary>
public sealed class BlockIdAllocator
{
    /// <summary>The kind recorded for rules.</summary>
    public const string RuleKindName = "rule";

    private readonly Dictionary<GreenNode, BlockIdEntry> byGreen = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string Kind, string? Parent, string Text), List<string>> byText = [];
    private readonly Dictionary<(string Kind, string? Parent, int Index), string> byPosition = [];
    private readonly Dictionary<string, BlockIdEntry> previousById = new(StringComparer.Ordinal);
    private readonly HashSet<string> reservedForGreen = new(StringComparer.Ordinal);
    private readonly HashSet<string> used = new(StringComparer.Ordinal);
    private readonly List<BlockIdEntry> entries = [];
    private int counter;

    /// <summary>Initializes a new instance of the <see cref="BlockIdAllocator"/> class.</summary>
    /// <param name="previous">The ids of the previous projection of the document.</param>
    /// <param name="root">The root of the tree about to be projected.</param>
    public BlockIdAllocator(BlockIdMap previous, SyntaxNode root)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(root);
        this.counter = previous.Counter;
        foreach (var entry in previous.Entries)
        {
            this.previousById.TryAdd(entry.Id, entry);
            this.byGreen.TryAdd(entry.Green, entry);
            var key = (entry.Kind, entry.ParentId, entry.NormalizedText);
            if (!this.byText.TryGetValue(key, out var ids))
            {
                this.byText[key] = ids = [];
            }

            ids.Add(entry.Id);
            this.byPosition.TryAdd((entry.Kind, entry.ParentId, entry.Index), entry.Id);
        }

        // Rule (1) wins over (2) and (3): ids whose green node survived the reparse are kept for that node.
        foreach (var node in root.DescendantNodesAndSelf())
        {
            if (this.byGreen.TryGetValue(node.Green, out var entry))
            {
                this.reservedForGreen.Add(entry.Id);
            }
        }
    }

    /// <summary>Returns the normalized text of <paramref name="node"/>: its tokens joined by single spaces.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The text.</returns>
    public static string Normalize(SyntaxNode node) =>
        string.Join(' ', node.DescendantTokens().Where(t => t.Text.Length > 0).Select(t => t.Text));

    /// <summary>Returns the id of a block projected from <paramref name="node"/>.</summary>
    /// <param name="kind">The block kind (<see cref="RuleKindName"/> or a condition kind).</param>
    /// <param name="parentId">The parent block id; <see langword="null"/> for rules.</param>
    /// <param name="index">The position among the parent's children.</param>
    /// <param name="node">The node the block is projected from.</param>
    /// <returns>The id.</returns>
    public string Allocate(string kind, string? parentId, int index, SyntaxNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var text = Normalize(node);
        string? id = null;
        if (this.byGreen.TryGetValue(node.Green, out var same) && same.Kind == kind && !this.used.Contains(same.Id))
        {
            id = same.Id;
        }
        else if (this.byText.TryGetValue((kind, parentId, text), out var candidates))
        {
            id = candidates.FirstOrDefault(this.IsFree);
        }

        if (id is null && this.byPosition.TryGetValue((kind, parentId, index), out var positional) && this.IsFree(positional))
        {
            id = positional;
        }

        id ??= (kind == RuleKindName ? "r" : "b") + (++this.counter).ToString(System.Globalization.CultureInfo.InvariantCulture);
        this.used.Add(id);
        this.entries.Add(new BlockIdEntry(id, kind, parentId, text, index, node.Green));
        return id;
    }

    /// <summary>
    /// Keeps the ids of a rule served from its last good projection: no other block may take them, and the next
    /// projection can match the repaired rule back to them.
    /// </summary>
    /// <param name="rule">The cached rule.</param>
    public void Claim(RuleBlock rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        foreach (var id in IdsOf(rule))
        {
            if (this.used.Add(id) && this.previousById.TryGetValue(id, out var entry))
            {
                this.entries.Add(entry);
            }
        }
    }

    /// <summary>Returns the ids allocated so far, for the next projection.</summary>
    /// <returns>The map.</returns>
    public BlockIdMap ToMap() => new([.. this.entries], this.counter);

    /// <summary>Returns the id of <paramref name="rule"/> and of every block inside it, parents first.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The ids.</returns>
    public static IEnumerable<string> IdsOf(RuleBlock rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        yield return rule.Id;
        if (rule.Body is null)
        {
            yield break;
        }

        var stack = new Stack<ConditionBlock>();
        stack.Push(rule.Body);
        while (stack.Count > 0)
        {
            var block = stack.Pop();
            yield return block.Id;
            var children = block switch
            {
                GroupBlock group => group.Children,
                IterateBlock { Body: { } body } => [body],
                _ => [],
            };

            for (var i = children.Count - 1; i >= 0; i--)
            {
                stack.Push(children[i]);
            }
        }
    }

    private bool IsFree(string id) => !this.used.Contains(id) && !this.reservedForGreen.Contains(id);
}
