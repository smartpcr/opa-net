// -----------------------------------------------------------------------
// <copyright file="Term.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

/// <summary>
/// Base of every AST node (architecture.md 3.2). Nodes mirror upstream <c>v1/ast</c> and, like the Go pointers
/// they mirror, compare by reference; use <see cref="AstComparer"/> for upstream <c>ast.Compare</c> semantics.
/// </summary>
public abstract class AstNode
{
    private protected AstNode()
    {
    }

    /// <summary>Gets the source location upstream assigns to this node, or <see langword="null"/> when generated without one.</summary>
    public Location? Location { get; init; }
}

/// <summary>A term: a value with a location (<c>ast.Term</c>).</summary>
/// <param name="value">The value.</param>
public sealed class Term(AstValue value) : AstNode
{
    /// <summary>Gets the value.</summary>
    public AstValue Value { get; } = value ?? throw new ArgumentNullException(nameof(value));

    /// <inheritdoc/>
    public override string ToString() => $"{this.Value.TypeName}:{this.Value}";
}

/// <summary>
/// A term value (<c>ast.Value</c>). <see cref="TypeName"/> is upstream's <c>ast.ValueName</c>, the <c>type</c> of the
/// <c>opa parse --format json</c> term object.
/// </summary>
public abstract class AstValue
{
    private protected AstValue()
    {
    }

    /// <summary>Gets upstream's value type name, e.g. <c>var</c> or <c>arraycomprehension</c>.</summary>
    public abstract string TypeName { get; }
}

/// <summary><c>null</c>.</summary>
public sealed class NullValue : AstValue
{
    private NullValue()
    {
    }

    /// <summary>Gets the single instance.</summary>
    public static NullValue Instance { get; } = new();

    /// <inheritdoc/>
    public override string TypeName => "null";

    /// <inheritdoc/>
    public override string ToString() => "null";
}

/// <summary><c>true</c> or <c>false</c>.</summary>
/// <param name="value">The boolean.</param>
public sealed class BooleanValue(bool value) : AstValue
{
    /// <summary>Gets the boolean.</summary>
    public bool Value { get; } = value;

    /// <inheritdoc/>
    public override string TypeName => "boolean";

    /// <inheritdoc/>
    public override string ToString() => this.Value ? "true" : "false";
}

/// <summary>A number kept as its JSON text, as upstream's <c>ast.Number</c> (a <c>json.Number</c>) is.</summary>
/// <param name="text">The JSON number text, e.g. <c>-1.5e3</c>.</param>
public sealed class NumberValue(string text) : AstValue
{
    /// <summary>Gets the JSON number text.</summary>
    public string Text { get; } = text ?? throw new ArgumentNullException(nameof(text));

    /// <inheritdoc/>
    public override string TypeName => "number";

    /// <inheritdoc/>
    public override string ToString() => this.Text;
}

/// <summary>A string, already unescaped.</summary>
/// <param name="value">The string.</param>
public sealed class StringValue(string value) : AstValue
{
    /// <summary>Gets the string.</summary>
    public string Value { get; } = value ?? throw new ArgumentNullException(nameof(value));

    /// <inheritdoc/>
    public override string TypeName => "string";

    /// <inheritdoc/>
    public override string ToString() => $"\"{this.Value}\"";
}

/// <summary>A variable. Wildcards are lowered to generated names starting with <see cref="WildcardPrefix"/>.</summary>
/// <param name="name">The variable name.</param>
public sealed class Var(string name) : AstValue
{
    /// <summary>Prefix of the variables upstream generates for <c>_</c> (<c>$0</c>, <c>$1</c>, ...).</summary>
    public const string WildcardPrefix = "$";

    /// <summary>Gets the variable name.</summary>
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    /// <summary>Gets a value indicating whether this variable was generated for a <c>_</c> wildcard.</summary>
    public bool IsWildcard => this.Name.StartsWith(WildcardPrefix, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override string TypeName => "var";

    /// <inheritdoc/>
    public override string ToString() => this.Name;
}

/// <summary>A reference: a head term (usually a <see cref="Var"/>) followed by path terms.</summary>
/// <param name="terms">The head term followed by the path terms; never empty.</param>
public sealed class Ref(IReadOnlyList<Term> terms) : AstValue
{
    /// <summary>Gets the head term followed by the path terms.</summary>
    public IReadOnlyList<Term> Terms { get; } = terms is { Count: > 0 }
        ? terms
        : throw new ArgumentException("A reference has at least a head term.", nameof(terms));

    /// <inheritdoc/>
    public override string TypeName => "ref";

    /// <inheritdoc/>
    public override string ToString() => string.Join(".", this.Terms.Select(t => t.Value.ToString()));
}

/// <summary><c>[a, b]</c>.</summary>
/// <param name="elements">The elements.</param>
public sealed class ArrayValue(IReadOnlyList<Term> elements) : AstValue
{
    /// <summary>Gets the elements.</summary>
    public IReadOnlyList<Term> Elements { get; } = elements ?? throw new ArgumentNullException(nameof(elements));

    /// <inheritdoc/>
    public override string TypeName => "array";
}

/// <summary>
/// <c>{k: v}</c>. Items are kept in source order; <see cref="AstJsonWriter"/> emits them in upstream's sorted-key order.
/// </summary>
/// <param name="items">The key/value items.</param>
public sealed class ObjectValue(IReadOnlyList<ObjectItem> items) : AstValue
{
    /// <summary>Gets the key/value items in source order.</summary>
    public IReadOnlyList<ObjectItem> Items { get; } = items ?? throw new ArgumentNullException(nameof(items));

    /// <inheritdoc/>
    public override string TypeName => "object";
}

/// <summary>One <c>key: value</c> item of an <see cref="ObjectValue"/>.</summary>
/// <param name="Key">The key term.</param>
/// <param name="Value">The value term.</param>
public sealed record ObjectItem(Term Key, Term Value);

/// <summary>
/// <c>{a, b}</c> or <c>set()</c>. Elements are kept in source order; <see cref="AstJsonWriter"/> emits them sorted.
/// </summary>
/// <param name="elements">The elements.</param>
public sealed class SetValue(IReadOnlyList<Term> elements) : AstValue
{
    /// <summary>Gets the elements in source order.</summary>
    public IReadOnlyList<Term> Elements { get; } = elements ?? throw new ArgumentNullException(nameof(elements));

    /// <inheritdoc/>
    public override string TypeName => "set";
}

/// <summary>A call term <c>f(a, b)</c>: the operator reference followed by the operands (<c>ast.Call</c>).</summary>
/// <param name="terms">The operator term followed by the operands; never empty.</param>
public sealed class Call(IReadOnlyList<Term> terms) : AstValue
{
    /// <summary>Gets the operator term followed by the operands.</summary>
    public IReadOnlyList<Term> Terms { get; } = terms is { Count: > 0 }
        ? terms
        : throw new ArgumentException("A call has an operator.", nameof(terms));

    /// <inheritdoc/>
    public override string TypeName => "call";
}

/// <summary><c>[term | body]</c>.</summary>
/// <param name="term">The output term.</param>
/// <param name="body">The body.</param>
public sealed class ArrayComprehension(Term term, Body body) : AstValue
{
    /// <summary>Gets the output term.</summary>
    public Term Term { get; } = term ?? throw new ArgumentNullException(nameof(term));

    /// <summary>Gets the body.</summary>
    public Body Body { get; } = body ?? throw new ArgumentNullException(nameof(body));

    /// <inheritdoc/>
    public override string TypeName => "arraycomprehension";
}

/// <summary><c>{key: value | body}</c>.</summary>
/// <param name="key">The output key.</param>
/// <param name="value">The output value.</param>
/// <param name="body">The body.</param>
public sealed class ObjectComprehension(Term key, Term value, Body body) : AstValue
{
    /// <summary>Gets the output key.</summary>
    public Term Key { get; } = key ?? throw new ArgumentNullException(nameof(key));

    /// <summary>Gets the output value.</summary>
    public Term Value { get; } = value ?? throw new ArgumentNullException(nameof(value));

    /// <summary>Gets the body.</summary>
    public Body Body { get; } = body ?? throw new ArgumentNullException(nameof(body));

    /// <inheritdoc/>
    public override string TypeName => "objectcomprehension";
}

/// <summary><c>{term | body}</c>.</summary>
/// <param name="term">The output term.</param>
/// <param name="body">The body.</param>
public sealed class SetComprehension(Term term, Body body) : AstValue
{
    /// <summary>Gets the output term.</summary>
    public Term Term { get; } = term ?? throw new ArgumentNullException(nameof(term));

    /// <summary>Gets the body.</summary>
    public Body Body { get; } = body ?? throw new ArgumentNullException(nameof(body));

    /// <inheritdoc/>
    public override string TypeName => "setcomprehension";
}

/// <summary>
/// A template string <c>$"a{x}b"</c> (feature <c>template_strings</c>, implied by v2). Each part is a
/// <see cref="Term"/> (literal text, a string term) or an <see cref="Expr"/> (an interpolation).
/// </summary>
/// <param name="parts">The parts in source order; empty for <c>$""</c>.</param>
/// <param name="multiLine">Whether the raw form <c>$`...`</c> was used.</param>
public sealed class TemplateString(IReadOnlyList<AstNode> parts, bool multiLine) : AstValue
{
    /// <summary>Gets the parts in source order: <see cref="Term"/> or <see cref="Expr"/> only.</summary>
    public IReadOnlyList<AstNode> Parts { get; } = ValidParts(parts);

    /// <summary>Gets a value indicating whether the raw form <c>$`...`</c> was used.</summary>
    public bool MultiLine { get; } = multiLine;

    /// <inheritdoc/>
    public override string TypeName => "templatestring";

    private static IReadOnlyList<AstNode> ValidParts(IReadOnlyList<AstNode> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        foreach (var part in parts)
        {
            if (part is not (Term or Expr))
            {
                throw new ArgumentException($"A template string part is a Term or an Expr, not {part?.GetType().Name ?? "null"}.", nameof(parts));
            }
        }

        return parts;
    }
}
