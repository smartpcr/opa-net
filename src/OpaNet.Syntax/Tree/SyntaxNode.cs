// -----------------------------------------------------------------------
// <copyright file="SyntaxNode.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// A node of a <see cref="SyntaxTree"/>: a <see cref="GreenNode"/> with an absolute position and a parent. Child
/// elements are materialized on first access and cached; the cache is thread-safe (architecture.md 3.1).
/// </summary>
public sealed class SyntaxNode : SyntaxElement
{
    private IReadOnlyList<SyntaxElement>? children;

    internal SyntaxNode(SyntaxTree tree, GreenNode green, SyntaxNode? parent, int position)
        : base(tree, green, parent, position)
    {
    }

    /// <summary>Gets the child nodes and tokens in source order, missing tokens included.</summary>
    public IReadOnlyList<SyntaxElement> ChildNodesAndTokens
    {
        get
        {
            var cached = Volatile.Read(ref this.children);
            if (cached is not null)
            {
                return cached;
            }

            var green = this.Green.Children;
            var created = new SyntaxElement[green.Count];
            var position = this.Position;
            for (var i = 0; i < created.Length; i++)
            {
                created[i] = green[i] is GreenToken token
                    ? new SyntaxToken(this.Tree, token, this, position)
                    : new SyntaxNode(this.Tree, green[i], this, position);
                position += green[i].FullWidth;
            }

            IReadOnlyList<SyntaxElement> wrapped = Array.AsReadOnly(created);
            return Interlocked.CompareExchange(ref this.children, wrapped, null) ?? wrapped;
        }
    }

    /// <summary>Returns the child nodes (no tokens) in source order.</summary>
    public IEnumerable<SyntaxNode> ChildNodes() => this.ChildNodesAndTokens.OfType<SyntaxNode>();

    /// <summary>Returns the child tokens (no nodes) in source order.</summary>
    public IEnumerable<SyntaxToken> ChildTokens() => this.ChildNodesAndTokens.OfType<SyntaxToken>();

    /// <summary>Returns this node and every descendant node in pre-order. Iterative, so deep trees are safe.</summary>
    public IEnumerable<SyntaxNode> DescendantNodesAndSelf()
    {
        var stack = new Stack<SyntaxNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            var children = node.ChildNodesAndTokens;
            for (var i = children.Count - 1; i >= 0; i--)
            {
                if (children[i] is SyntaxNode child)
                {
                    stack.Push(child);
                }
            }
        }
    }

    /// <summary>Returns every descendant token in source order, missing tokens included.</summary>
    public IEnumerable<SyntaxToken> DescendantTokens()
    {
        var stack = new Stack<SyntaxElement>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (element is SyntaxToken token)
            {
                yield return token;
                continue;
            }

            var children = ((SyntaxNode)element).ChildNodesAndTokens;
            for (var i = children.Count - 1; i >= 0; i--)
            {
                stack.Push(children[i]);
            }
        }
    }

    /// <summary>Returns the ancestors of this node, nearest first.</summary>
    public IEnumerable<SyntaxNode> Ancestors()
    {
        for (var node = this.Parent; node is not null; node = node.Parent)
        {
            yield return node;
        }
    }

    /// <summary>
    /// Returns the token whose full span contains <paramref name="position"/>, or the last token when
    /// <paramref name="position"/> is the end of the node; <see langword="null"/> when outside the node.
    /// </summary>
    public SyntaxToken? FindToken(int position)
    {
        if (position < this.Position || position > this.FullSpan.End)
        {
            return null;
        }

        SyntaxElement current = this;
        while (current is SyntaxNode node)
        {
            SyntaxElement? next = null;
            foreach (var child in node.ChildNodesAndTokens)
            {
                if (child.Green.FullWidth == 0)
                {
                    continue;
                }

                next = child;
                if (position < child.FullSpan.End)
                {
                    break;
                }
            }

            if (next is null)
            {
                return null;
            }

            current = next;
        }

        return (SyntaxToken)current;
    }
}
