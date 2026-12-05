// -----------------------------------------------------------------------
// <copyright file="TypeEnv.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/env.go (TypeEnv, typeTreeNode, mergeTypes, insertIntoObject, selectRef)
// at commit 7c0ba9d (tag v1.23.0), Apache-2.0. Upstream's types.Recursive is not ported (it only arises from
// recursive JSON schemas), so the unwrapping steps are omitted.
namespace OpaNet.Rego.Compiler.Types;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>Type information for static analysis: a tree of ref paths to types, chained to enclosing environments.</summary>
public sealed class TypeEnv
{
    private readonly Func<TypeChecker> newChecker;

    internal TypeEnv(Func<TypeChecker> newChecker)
    {
        this.newChecker = newChecker;
        this.Tree = new TypeTreeNode(null);
        this.Vars = this.Tree;
    }

    private TypeEnv(TypeEnv env, TypeTreeNode? tree = null, TypeTreeNode? vars = null)
    {
        this.newChecker = env.newChecker;
        this.Next = env;
        this.Tree = tree ?? new TypeTreeNode(null);
        this.Vars = vars ?? this.Tree;
    }

    internal TypeTreeNode Tree { get; }

    // The tree types inferred for variables are stored in (Tree, except in environments for with modifiers).
    internal TypeTreeNode Vars { get; }

    internal TypeEnv? Next { get; }

    /// <summary>GetByValue: the type of <paramref name="value"/>, or <see langword="null"/> when unknown.</summary>
    public RegoType? GetByValue(AstValue value)
    {
        switch (value)
        {
            case NullValue:
                return RegoTypes.Nl;
            case BooleanValue:
                return RegoTypes.B;
            case NumberValue:
                return RegoTypes.N;
            case StringValue or TemplateString:
                return RegoTypes.S;
            case ArrayValue array:
                return new ArrayType(array.Elements.Select(e => this.GetByValue(e.Value)).ToList(), null);
            case ObjectValue obj:
            {
                var statics = new List<StaticProperty>();
                DynamicProperty? dynamic = null;
                foreach (var item in obj.Items)
                {
                    if (RegoText.IsScalar(item.Key.Value))
                    {
                        statics.Add(new StaticProperty(item.Key.Value, this.GetByValue(item.Value.Value)));
                    }
                    else
                    {
                        dynamic = new DynamicProperty(this.GetByValue(item.Key.Value), this.GetByValue(item.Value.Value));
                    }
                }

                return RegoTypes.NewObject(statics, dynamic);
            }

            case SetValue set:
            {
                RegoType? tpe = null;
                foreach (var elem in set.Elements)
                {
                    tpe = RegoTypes.Or(tpe, this.GetByValue(elem.Value));
                }

                return new SetType(tpe);
            }

            case ArrayComprehension ac:
            {
                var (cpy, errs) = this.newChecker().CheckBody(this, ac.Body);
                return errs.Count == 0 ? new ArrayType([], cpy.GetByValue(ac.Term.Value)) : null;
            }

            case ObjectComprehension oc:
            {
                var (cpy, errs) = this.newChecker().CheckBody(this, oc.Body);
                return errs.Count == 0
                    ? RegoTypes.NewObject(null, new DynamicProperty(cpy.GetByValue(oc.Key.Value), cpy.GetByValue(oc.Value.Value)))
                    : null;
            }

            case SetComprehension sc:
            {
                var (cpy, errs) = this.newChecker().CheckBody(this, sc.Body);
                return errs.Count == 0 ? new SetType(cpy.GetByValue(sc.Term.Value)) : null;
            }

            case Ref r:
                return this.GetByRef(r);
            case Var:
                return this.Tree.Child(value) is { } node ? node.Value : this.Next?.GetByValue(value);
            default:
                return null;
        }
    }

    /// <summary>GetByRef: the type of the value <paramref name="reference"/> refers to.</summary>
    public RegoType? GetByRef(Ref reference)
    {
        var node = this.Tree.Child(reference.Terms[0].Value);
        return node is null ? this.GetRefFallback(reference) : this.GetRefRec(node, reference, 1);
    }

    internal static bool IsRootDocument(Term head) => head.Value is Var { Name: "data" or "input" };

    // getRefRecExtent: the type of a subtree; inner nodes are objects open to further string-keyed properties.
    internal RegoType? GetRefRecExtent(TypeTreeNode node)
    {
        if (node.Leaf)
        {
            return node.Value;
        }

        var children = new List<StaticProperty>();
        foreach (var (key, child) in node.Children)
        {
            if (key is StringValue or NumberValue or BooleanValue)
            {
                children.Add(new StaticProperty(key, this.GetRefRecExtent(child)));
            }
        }

        return RegoTypes.NewObject(children, new DynamicProperty(RegoTypes.S, RegoTypes.A));
    }

    internal TypeEnv Wrap() => new(this);

    // wrapWith: a layer for one expression with `with` modifiers; the vars it infers outlive the expression, so they
    // are kept in the enclosing environment. The layer's tree may be shared by every expression replacing a target.
    internal TypeEnv WrapWith(TypeTreeNode? tree = null) => new(this, tree, this.Vars);

    private RegoType? GetRefFallback(Ref reference) =>
        this.Next is not null ? this.Next.GetByRef(reference)
        : IsRootDocument(reference.Terms[0]) ? RegoTypes.A
        : null;

    private RegoType? GetRefRec(TypeTreeNode node, Ref reference, int tail)
    {
        if (tail == reference.Terms.Count)
        {
            return this.GetRefRecExtent(node);
        }

        var head = reference.Terms[tail].Value;
        if (node.Leaf)
        {
            if (node.Child(head) is { } leafChild)
            {
                return this.GetRefRec(leafChild, reference, tail + 1);
            }

            return SelectRef(node.Value, reference.Terms, tail);
        }

        if (!RegoText.IsConstant(head))
        {
            return SelectRef(this.GetRefRecExtent(node), reference.Terms, tail);
        }

        var child = node.Child(head);
        return child is null ? this.GetRefFallback(reference) : this.GetRefRec(child, reference, tail + 1);
    }

    // selectRef: the type of the nested attribute; non-constant terms select the union of the values.
    internal static RegoType? SelectRef(RegoType? tpe, IReadOnlyList<Term> terms, int from)
    {
        for (var i = from; tpe is not null && i < terms.Count; i++)
        {
            var head = terms[i].Value;
            if (head is Var or Ref or ArrayValue or ObjectValue or SetValue)
            {
                if (TypeChecker.IsEmptyCollectionType(tpe))
                {
                    return RegoTypes.A;
                }

                tpe = RegoTypes.Values(tpe);
            }
            else
            {
                tpe = RegoTypes.Select(tpe, head);
            }
        }

        return tpe;
    }
}

/// <summary>typeTreeNode: one node of a <see cref="TypeEnv"/> tree, keyed by ref term values.</summary>
internal sealed class TypeTreeNode(AstValue? key)
{
    [ThreadStatic]
    private static RecursivePairs? merging;

    private Dictionary<AstValue, TypeTreeNode>? children;

    public AstValue? Key { get; } = key;

    public RegoType? Value { get; set; }

    public bool Leaf => this.Value is not null;

    public IEnumerable<KeyValuePair<AstValue, TypeTreeNode>> Children =>
        this.children ?? Enumerable.Empty<KeyValuePair<AstValue, TypeTreeNode>>();

    public int ChildCount => this.children?.Count ?? 0;

    public TypeTreeNode? Child(AstValue key) =>
        this.children is not null && this.children.TryGetValue(key, out var child) ? child : null;

    public TypeTreeNode ChildOrNew(AstValue key)
    {
        if (this.Child(key) is { } child)
        {
            return child;
        }

        child = new TypeTreeNode(key);
        (this.children ??= new Dictionary<AstValue, TypeTreeNode>(AstValueKeyComparer.Instance))[key] = child;
        return child;
    }

    public void PutOne(AstValue key, RegoType? tpe) => this.ChildOrNew(key).Value = tpe;

    public void Put(IEnumerable<Term> path, RegoType? tpe)
    {
        var curr = this;
        foreach (var term in path)
        {
            curr = curr.ChildOrNew(term.Value);
        }

        curr.Value = tpe;
    }

    // Insert: puts tpe at the (ground) path, merging it into objects found along the way, and merging leaves
    // already below the path into an inserted object.
    public void Insert(IReadOnlyList<Term> path, RegoType tpe, TypeEnv env)
    {
        var curr = this;
        for (var i = 0; i < path.Count; i++)
        {
            var existing = curr.Child(path[i].Value);
            var child = existing ?? curr.ChildOrNew(path[i].Value);
            if (existing is not null && RegoTypes.UnwrapRecursive(child.Value) is ObjectType o && i + 1 < path.Count)
            {
                child.Value = InsertIntoObject(o, path.Skip(i + 1).ToList(), tpe, env);
            }

            curr = child;
        }

        curr.Value = MergeTypes(curr.Value, tpe);
        if (RegoTypes.UnwrapRecursive(tpe) is ObjectType && curr.ChildCount > 0 && RegoTypes.UnwrapRecursive(curr.Value) is ObjectType merged)
        {
            foreach (var (leafPath, leafType) in curr.Leafs())
            {
                merged = InsertIntoObject(merged, leafPath, leafType, env);
            }

            curr.Value = merged;
        }
    }

    // mergeTypes: sets join their element types; objects without static properties join their dynamic
    // properties; anything else is joined with Or.
    public static RegoType? MergeTypes(RegoType? a, RegoType? b)
    {
        if (a is null)
        {
            return b;
        }

        if (b is null)
        {
            return a;
        }

        if (a is not RecursiveType && b is not RecursiveType)
        {
            return MergeUnwrapped(a, b);
        }

        // A pair met again while it is still being merged closes a cycle; join it by reference instead of unfolding it.
        merging ??= new RecursivePairs();
        if (!merging.Enter(a, b))
        {
            return RegoTypes.Or(a, b);
        }

        try
        {
            return MergeUnwrapped(RegoTypes.UnwrapRecursive(a), RegoTypes.UnwrapRecursive(b));
        }
        finally
        {
            merging.Exit(a, b);
        }
    }

    private static RegoType? MergeUnwrapped(RegoType? a, RegoType? b)
    {
        if (a is null || b is null)
        {
            return a ?? b;
        }

        switch (a)
        {
            case ObjectType objA when b is ObjectType objB && objA.Static.Count == 0 && objB.Static.Count == 0:
                if (objA.Dynamic is null)
                {
                    return objB;
                }

                if (objB.Dynamic is null)
                {
                    return objA;
                }

                return RegoTypes.NewObject(null, new DynamicProperty(
                    RegoTypes.Or(objA.Dynamic.Key, objB.Dynamic.Key),
                    MergeTypes(objA.Dynamic.Value, objB.Dynamic.Value)));
            case ObjectType objA when b is AnyType anyB && objA.Static.Count == 0 && objA.Dynamic is not null:
            {
                for (var i = 0; i < anyB.Of.Count; i++)
                {
                    if (anyB.Of[i] is ObjectType { Static.Count: 0, Dynamic: { } d })
                    {
                        var members = anyB.Of.ToList();
                        members[i] = RegoTypes.NewObject(null, new DynamicProperty(
                            RegoTypes.Or(d.Key, objA.Dynamic.Key), RegoTypes.Or(d.Value, objA.Dynamic.Value)));
                        return new AnyType(members);
                    }
                }

                break;
            }

            case SetType setA when b is SetType setB:
                return new SetType(RegoTypes.Or(setA.Of, setB.Of));
            case AnyType when b is not AnyType:
                return MergeTypes(b, a);
        }

        return RegoTypes.Or(a, b);
    }

    private static ObjectType InsertIntoObject(ObjectType o, IReadOnlyList<Term> path, RegoType? tpe, TypeEnv env)
    {
        if (path.Count == 0)
        {
            return o;
        }

        var key = env.GetByValue(path[0].Value);
        RegoType? value = path.Count == 1
            ? tpe
            : InsertIntoObject(RegoTypes.NewObject(null, null), path.Skip(1).ToList(), tpe, env);
        var dynamic = o.Dynamic is { } dp
            ? new DynamicProperty(RegoTypes.Or(dp.Key, key), RegoTypes.Or(dp.Value, value))
            : new DynamicProperty(key, value);
        return RegoTypes.NewObject(o.Static, dynamic);
    }

    private List<(IReadOnlyList<Term> Path, RegoType? Type)> Leafs()
    {
        var leafs = new List<(IReadOnlyList<Term>, RegoType?)>();
        foreach (var (_, child) in this.Children)
        {
            CollectLeafs(child, [], leafs);
        }

        return leafs;
    }

    private static void CollectLeafs(TypeTreeNode node, List<Term> path, List<(IReadOnlyList<Term>, RegoType?)> leafs)
    {
        List<Term> nodePath = [.. path, new Term(node.Key!)];
        if (node.Leaf)
        {
            leafs.Add((nodePath, node.Value));
            return;
        }

        foreach (var (_, child) in node.Children)
        {
            CollectLeafs(child, nodePath, leafs);
        }
    }
}

/// <summary>Keys tree children by upstream value equality (<c>ast.ValueEqual</c>).</summary>
internal sealed class AstValueKeyComparer : IEqualityComparer<AstValue>
{
    public static AstValueKeyComparer Instance { get; } = new();

    public bool Equals(AstValue? x, AstValue? y) => AstComparer.Compare(x, y) == 0;

    // Numbers hash by kind only, as equal numbers may be spelled differently (1, 1.0).
    public int GetHashCode(AstValue obj) =>
        obj switch
        {
            Var v => HashCode.Combine(1, v.Name),
            StringValue s => HashCode.Combine(2, s.Value),
            BooleanValue b => HashCode.Combine(3, b.Value),
            _ => obj.TypeName.GetHashCode(StringComparison.Ordinal),
        };
}
