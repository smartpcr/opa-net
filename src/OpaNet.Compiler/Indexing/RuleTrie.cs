// -----------------------------------------------------------------------
// <copyright file="RuleTrie.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/index.go (trieNode, levelDetail, arrayTrie, alternativeChildren,
// trieTraversalResult) at commit 7c0ba9d (v1.23.0), Apache-2.0. Not ported yet: the prefix/suffix tries
// (startswith/endswith) and the glob value mappers.

namespace OpaNet.Rego.Compiler.Indexing;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>index.go trieNode: the rules whose path ends here, and the level below.</summary>
internal sealed class TrieNode
{
    /// <summary>Gets or sets the level below this node, <see langword="null"/> where the paths under it end.</summary>
    public LevelDetail? Next { get; set; }

    /// <summary>Gets the ids of the rules whose path ends here.</summary>
    public List<int> Rules { get; } = [];

    /// <summary>Gets the value of the first complete-document rule ending here.</summary>
    public Term? Value { get; private set; }

    /// <summary>Gets a value indicating whether rules ending here disagree on their value.</summary>
    public bool Multiple { get; private set; }

    public void Append(int id, Rule rule)
    {
        this.Rules.Add(id);
        if (this.Value is not null && rule.Head.Value is not null && !RegoText.Equal(this.Value.Value, rule.Head.Value.Value))
        {
            this.Multiple = true;
        }

        if (this.Value is null && RuleIndex.IsCompleteDoc(rule.Head))
        {
            this.Value = rule.Head.Value;
        }
    }

    public LevelDetail Level() => this.Next ??= new LevelDetail();

    /// <summary>index.go trieNode.Insert: a <see langword="null"/> value is "not constrained at this level".</summary>
    public TrieNode Insert(Ref reference, AstValue? value)
    {
        var level = this.Level();
        level.Ref = reference;
        return level.InsertValue(value);
    }

    /// <summary>index.go trieNode.InsertMember: the rules requiring <paramref name="value"/> in the collection at <paramref name="reference"/>.</summary>
    public TrieNode InsertMember(Ref reference, AstValue value)
    {
        var level = this.Level();
        level.Ref = reference;
        level.Members ??= LevelDetail.NewValueMap<TrieNode>();
        if (!level.Members.TryGetValue(value, out var child))
        {
            child = new TrieNode();
            level.Members[value] = child;
        }

        return child;
    }

    /// <summary>
    /// index.go trieNode.insertAlternatives: a level a rule reaches by any one of several values; every value keys
    /// to one node, from which the rest of the path is built once.
    /// </summary>
    public TrieNode InsertAlternatives(Ref reference, IReadOnlyList<RefIndex> values)
    {
        var level = this.Level();
        level.Ref = reference;
        var alt = level.Alternatives ??= new AlternativeChildren();
        var converge = new TrieNode();
        alt.Converged.Add(converge);
        foreach (var val in values)
        {
            var keys = alt.Values;
            if (val.Member)
            {
                keys = alt.Members ??= LevelDetail.NewValueMap<List<TrieNode>>();
                level.Members ??= LevelDetail.NewValueMap<TrieNode>();
            }

            if (!keys.TryGetValue(val.Value, out var nodes))
            {
                nodes = [];
                keys[val.Value] = nodes;
            }

            nodes.Add(converge);
        }

        return converge;
    }

    public void Traverse(IValueResolver resolver, TraversalResult tr)
    {
        tr.Add(this);
        this.Next?.Traverse(resolver, tr);
    }

    /// <summary>index.go trieNode.Do: visits every node of the trie.</summary>
    public void Do(Action<TrieNode> walker)
    {
        walker(this);
        this.Next?.Do(walker);
    }
}

/// <summary>index.go levelDetail: the ref a level resolves and the children it dispatches the value to.</summary>
internal sealed class LevelDetail
{
    private static readonly IComparer<AstValue> ValueOrder = Comparer<AstValue>.Create(AstComparer.Compare);

    public Ref Ref { get; set; } = null!;

    /// <summary>Gets or sets the rules that accept any defined value.</summary>
    public TrieNode? Any { get; set; }

    /// <summary>Gets or sets the rules that do not constrain this level; reached whatever the ref resolves to.</summary>
    public TrieNode? Undefined { get; set; }

    public ArrayTrie? Array { get; set; }

    public SortedDictionary<AstValue, TrieNode>? Scalars { get; set; }

    public SortedDictionary<AstValue, TrieNode>? Members { get; set; }

    public AlternativeChildren? Alternatives { get; set; }

    public static SortedDictionary<AstValue, T> NewValueMap<T>() => new(ValueOrder);

    public TrieNode InsertValue(AstValue? value)
    {
        switch (value)
        {
            case null:
                return this.Undefined ??= new TrieNode();
            case Var:
            // A ground object or set element of an `in` collection cannot be keyed precisely: like a var, it
            // keeps the rule a candidate for every defined value.
            case ObjectValue or SetValue:
                return this.Any ??= new TrieNode();
            case NullValue or BooleanValue or NumberValue or StringValue:
                this.Scalars ??= NewValueMap<TrieNode>();
                if (!this.Scalars.TryGetValue(value, out var child))
                {
                    child = new TrieNode();
                    this.Scalars[value] = child;
                }

                return child;
            case ArrayValue arr:
                return (this.Array ??= new ArrayTrie()).Insert(arr.Elements, 0);
            default:
                throw new InvalidOperationException($"illegal value: {value.TypeName}");
        }
    }

    public void Traverse(IValueResolver resolver, TraversalResult tr)
    {
        if (!resolver.TryResolve(this.Ref, out var v))
        {
            this.TraverseUnknown(resolver, tr);
            return;
        }

        // Only undefined coming before the null return is load-bearing: a ref that resolved to nothing admits the
        // rules not constraining it and no others.
        this.Undefined?.Traverse(resolver, tr);
        if (v is null)
        {
            return;
        }

        this.Any?.Traverse(resolver, tr);
        this.TraverseValue(resolver, tr, v);
        if (this.Members is not null)
        {
            this.TraverseMembers(resolver, tr, v);
        }
    }

    public void Do(Action<TrieNode> walker)
    {
        this.Any?.Do(walker);
        this.Undefined?.Do(walker);
        foreach (var child in this.Scalars?.Values ?? Enumerable.Empty<TrieNode>())
        {
            child.Do(walker);
        }

        foreach (var child in this.Members?.Values ?? Enumerable.Empty<TrieNode>())
        {
            child.Do(walker);
        }

        foreach (var child in this.Alternatives?.Converged ?? [])
        {
            child.Do(walker);
        }

        this.Array?.Do(walker);
    }

    private void TraverseValue(IValueResolver resolver, TraversalResult tr, AstValue value)
    {
        switch (value)
        {
            case ArrayValue arr:
                this.Array?.Traverse(resolver, tr, arr.Elements, 0);
                break;
            case NullValue or BooleanValue or NumberValue or StringValue:
                if (this.Scalars is not null && this.Scalars.TryGetValue(value, out var child))
                {
                    child.Traverse(resolver, tr);
                }

                if (this.Alternatives is not null && this.Alternatives.Values.TryGetValue(value, out var nodes))
                {
                    foreach (var node in nodes)
                    {
                        node.Traverse(resolver, tr);
                    }
                }

                break;
        }
    }

    // index.go traverseMembers: only a collection holding the value satisfies a membership.
    private void TraverseMembers(IValueResolver resolver, TraversalResult tr, AstValue collection)
    {
        IEnumerable<Term> elements = collection switch
        {
            ArrayValue a => a.Elements,
            SetValue s => s.Elements,
            ObjectValue o => AstComparer.SortedItems(o).Select(i => i.Value),
            _ => [],
        };

        foreach (var t in elements)
        {
            if (!RegoText.IsScalar(t.Value))
            {
                continue;
            }

            if (this.Members!.TryGetValue(t.Value, out var child))
            {
                child.Traverse(resolver, tr);
            }

            if (this.Alternatives?.Members is { } alt && alt.TryGetValue(t.Value, out var nodes))
            {
                foreach (var node in nodes)
                {
                    node.Traverse(resolver, tr);
                }
            }
        }
    }

    // index.go traverseUnknown: a ref the resolver cannot answer for admits every child.
    private void TraverseUnknown(IValueResolver resolver, TraversalResult tr)
    {
        this.Undefined?.Traverse(resolver, tr);
        this.Any?.Traverse(resolver, tr);
        this.Array?.TraverseUnknown(resolver, tr);
        foreach (var child in this.Alternatives?.Converged ?? [])
        {
            child.Traverse(resolver, tr);
        }

        foreach (var child in this.Scalars?.Values ?? Enumerable.Empty<TrieNode>())
        {
            child.Traverse(resolver, tr);
        }

        foreach (var child in this.Members?.Values ?? Enumerable.Empty<TrieNode>())
        {
            child.Traverse(resolver, tr);
        }
    }
}

/// <summary>index.go alternativeChildren: the nodes rules reaching a level by several values continue from.</summary>
internal sealed class AlternativeChildren
{
    public SortedDictionary<AstValue, List<TrieNode>> Values { get; } = LevelDetail.NewValueMap<List<TrieNode>>();

    public SortedDictionary<AstValue, List<TrieNode>>? Members { get; set; }

    /// <summary>Gets each node once, for the walks over the whole trie.</summary>
    public List<TrieNode> Converged { get; } = [];
}

/// <summary>index.go arrayTrie: dispatches on the elements of an array, one node per position.</summary>
internal sealed class ArrayTrie
{
    private ArrayTrie? any;
    private SortedDictionary<AstValue, ArrayTrie>? scalars;
    private TrieNode? end;

    public TrieNode Insert(IReadOnlyList<Term> elements, int pos)
    {
        if (pos == elements.Count)
        {
            return this.end ??= new TrieNode();
        }

        var head = elements[pos].Value;
        switch (head)
        {
            case NullValue or BooleanValue or NumberValue or StringValue:
                this.scalars ??= LevelDetail.NewValueMap<ArrayTrie>();
                if (!this.scalars.TryGetValue(head, out var child))
                {
                    child = new ArrayTrie();
                    this.scalars[head] = child;
                }

                return child.Insert(elements, pos + 1);

            // A nested collection cannot be keyed precisely at this position, so -- as for a var -- it falls back
            // to any, and the elements after it go on being indexed.
            case Var or ArrayValue or ObjectValue or SetValue:
                return (this.any ??= new ArrayTrie()).Insert(elements, pos + 1);
            default:
                throw new InvalidOperationException($"illegal value: {head.TypeName}");
        }
    }

    public void Traverse(IValueResolver resolver, TraversalResult tr, IReadOnlyList<Term> elements, int pos)
    {
        if (pos == elements.Count)
        {
            this.end?.Traverse(resolver, tr);
            return;
        }

        this.any?.Traverse(resolver, tr, elements, pos + 1);
        var head = elements[pos].Value;
        if (RegoText.IsScalar(head) && this.scalars is not null && this.scalars.TryGetValue(head, out var child))
        {
            child.Traverse(resolver, tr, elements, pos + 1);
        }
    }

    public void TraverseUnknown(IValueResolver resolver, TraversalResult tr)
    {
        this.end?.Traverse(resolver, tr);
        this.any?.TraverseUnknown(resolver, tr);
        foreach (var child in this.scalars?.Values ?? Enumerable.Empty<ArrayTrie>())
        {
            child.TraverseUnknown(resolver, tr);
        }
    }

    public void Do(Action<TrieNode> walker)
    {
        this.end?.Do(walker);
        this.any?.Do(walker);
        foreach (var child in this.scalars?.Values ?? Enumerable.Empty<ArrayTrie>())
        {
            child.Do(walker);
        }
    }
}

/// <summary>
/// index.go trieTraversalResult: the rule ids a walk reached, in id order (ids ascend with priority, so reading
/// them in order groups each ruleset's definitions and else branches), and whether their values agree.
/// </summary>
internal sealed class TraversalResult
{
    private Term? exist;

    public SortedSet<int> Hits { get; } = [];

    public bool Multiple { get; private set; }

    public void Add(TrieNode node)
    {
        foreach (var id in node.Rules)
        {
            this.Hits.Add(id);
        }

        if (node.Multiple)
        {
            this.Multiple = true;
        }

        if (this.Multiple || node.Value is null)
        {
            return;
        }

        if (this.exist is null ? RegoText.IsGround(node.Value.Value) : RegoText.Equal(this.exist.Value, node.Value.Value))
        {
            this.exist ??= node.Value;
            return;
        }

        this.Multiple = true;
    }
}
