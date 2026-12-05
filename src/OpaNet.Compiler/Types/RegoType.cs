// -----------------------------------------------------------------------
// <copyright file="RegoType.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/types/types.go at commit 7c0ba9d (tag v1.23.0): the type shapes used by
// builtin declarations in capabilities.json, and their String() forms (the "type" text in builtin_metadata.json).
namespace OpaNet.Rego.Compiler.Types;

using OpaNet.Rego.Ast;

/// <summary>
/// A Rego static type (architecture.md 3.4), as declared for builtins in OPA's <c>capabilities.json</c>.
/// Every type has structural equality, and <see cref="ToString"/> renders upstream's <c>types.Sprint</c> text.
/// </summary>
public abstract record RegoType
{
    private protected RegoType()
    {
    }

    /// <summary>Renders the type as upstream's <c>types.Sprint</c> does, e.g. <c>any&lt;string, set[any]&gt;</c>.</summary>
    public abstract override string ToString();

    // Upstream prints a missing type (a void function result) as "???".
    internal static string Sprint(RegoType? type) => type?.ToString() ?? "???";

    internal static bool SequenceEqual<T>(IReadOnlyList<T> left, IReadOnlyList<T> right) =>
        ReferenceEquals(left, right) || left.SequenceEqual(right);

    internal static int SequenceHash<T>(IReadOnlyList<T> items)
    {
        var hash = default(HashCode);
        foreach (var item in items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }
}

/// <summary>The <c>null</c> type.</summary>
public sealed record NullType : RegoType
{
    /// <summary>The single instance.</summary>
    public static readonly NullType Instance = new();

    private NullType()
    {
    }

    /// <inheritdoc/>
    public override string ToString() => "null";
}

/// <summary>The <c>boolean</c> type.</summary>
public sealed record BooleanType : RegoType
{
    /// <summary>The single instance.</summary>
    public static readonly BooleanType Instance = new();

    private BooleanType()
    {
    }

    /// <inheritdoc/>
    public override string ToString() => "boolean";
}

/// <summary>The <c>number</c> type.</summary>
public sealed record NumberType : RegoType
{
    /// <summary>The single instance.</summary>
    public static readonly NumberType Instance = new();

    private NumberType()
    {
    }

    /// <inheritdoc/>
    public override string ToString() => "number";
}

/// <summary>The <c>string</c> type.</summary>
public sealed record StringType : RegoType
{
    /// <summary>The single instance.</summary>
    public static readonly StringType Instance = new();

    private StringType()
    {
    }

    /// <inheritdoc/>
    public override string ToString() => "string";
}

/// <summary>
/// <c>any</c> (when <see cref="Of"/> is empty) or the union <c>any&lt;T1, T2, ...&gt;</c>.
/// </summary>
/// <param name="Of">The union members, in declaration order; empty for the unconstrained <c>any</c>.</param>
public sealed record AnyType(IReadOnlyList<RegoType> Of) : RegoType
{
    /// <summary>The unconstrained <c>any</c> type.</summary>
    public static readonly AnyType Instance = new([]);

    /// <summary>Gets the union members (an immutable snapshot).</summary>
    public IReadOnlyList<RegoType> Of { get; init => field = Snapshot.Of(value); } = Snapshot.Of(Of, nameof(Of));

    /// <inheritdoc/>
    public bool Equals(AnyType? other) => other is not null && SequenceEqual(this.Of, other.Of);

    /// <inheritdoc/>
    public override int GetHashCode() => SequenceHash(this.Of);

    /// <inheritdoc/>
    public override string ToString() =>
        this.Of.Count == 0 ? "any" : "any<" + string.Join(", ", this.Of.Select(Sprint)) + ">";
}

/// <summary>
/// An array with a fixed prefix of <see cref="Static"/> element types and, optionally, a <see cref="Dynamic"/>
/// type for the remaining elements.
/// </summary>
/// <param name="Static">Positional element types.</param>
/// <param name="Dynamic">Type of every element after the static prefix; <see langword="null"/> for a fixed-length array.</param>
public sealed record ArrayType(IReadOnlyList<RegoType?> Static, RegoType? Dynamic) : RegoType
{
    /// <summary>Gets the positional element types (an immutable snapshot).</summary>
    public IReadOnlyList<RegoType?> Static { get; init => field = Snapshot.OfNullable(value); } = Snapshot.OfNullable(Static, nameof(Static));

    /// <inheritdoc/>
    public bool Equals(ArrayType? other) =>
        other is not null && SequenceEqual(this.Static, other.Static) && Equals(this.Dynamic, other.Dynamic);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(SequenceHash(this.Static), this.Dynamic);

    /// <inheritdoc/>
    public override string ToString()
    {
        var repr = "array";
        if (this.Static.Count > 0)
        {
            repr += "<" + string.Join(", ", this.Static.Select(Sprint)) + ">";
        }

        if (this.Dynamic is not null)
        {
            repr += "[" + Sprint(this.Dynamic) + "]";
        }

        return repr;
    }
}

/// <summary>A set whose elements have type <paramref name="Of"/>.</summary>
/// <param name="Of">Element type.</param>
public sealed record SetType(RegoType? Of) : RegoType
{
    /// <inheritdoc/>
    public override string ToString() => this.Of is null ? "set" : "set[" + Sprint(this.Of) + "]";
}

/// <summary>One statically known object property.</summary>
/// <param name="Key">Property key: a constant scalar, as upstream keeps the JSON form of the key (string, number, ...).</param>
/// <param name="Value">Property value type.</param>
public sealed record StaticProperty(AstValue Key, RegoType? Value)
{
    /// <summary>Initializes a new instance of the <see cref="StaticProperty"/> class with a string key.</summary>
    /// <param name="key">Property key.</param>
    /// <param name="value">Property value type.</param>
    public StaticProperty(string key, RegoType? value)
        : this(new StringValue(key), value)
    {
    }

    /// <summary>Gets the key as upstream prints it with <c>%v</c>: strings unquoted, other scalars as JSON.</summary>
    public string KeyText => this.Key is StringValue s ? s.Value : this.Key.ToString() ?? string.Empty;

    /// <inheritdoc/>
    public bool Equals(StaticProperty? other) =>
        other is not null && AstComparer.Compare(this.Key, other.Key) == 0 && Equals(this.Value, other.Value);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(AstValueKeyComparer.Instance.GetHashCode(this.Key), this.Value);
}

/// <summary>The key and value types of an object's dynamic (not statically known) properties.</summary>
/// <param name="Key">Key type.</param>
/// <param name="Value">Value type.</param>
public sealed record DynamicProperty(RegoType? Key, RegoType? Value);

/// <summary>An object with statically known properties and, optionally, dynamic properties.</summary>
/// <param name="Static">Statically known properties, in declaration order.</param>
/// <param name="Dynamic">Dynamic property types; <see langword="null"/> when the object is closed.</param>
public sealed record ObjectType(IReadOnlyList<StaticProperty> Static, DynamicProperty? Dynamic) : RegoType
{
    /// <summary>Gets the statically known properties (an immutable snapshot).</summary>
    public IReadOnlyList<StaticProperty> Static { get; init => field = Snapshot.Of(value); } = Snapshot.Of(Static, nameof(Static));

    /// <inheritdoc/>
    public bool Equals(ObjectType? other) =>
        other is not null && SequenceEqual(this.Static, other.Static) && Equals(this.Dynamic, other.Dynamic);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(SequenceHash(this.Static), this.Dynamic);

    /// <inheritdoc/>
    public override string ToString()
    {
        var repr = "object";
        if (this.Static.Count > 0)
        {
            repr += "<" + string.Join(", ", this.Static.Select(p => p.KeyText + ": " + Sprint(p.Value))) + ">";
        }

        if (this.Dynamic is not null)
        {
            repr += "[" + Sprint(this.Dynamic.Key) + ": " + Sprint(this.Dynamic.Value) + "]";
        }

        return repr;
    }
}

/// <summary>A function (builtin) declaration: positional arguments, optional variadic tail and result.</summary>
/// <param name="Args">Positional argument types.</param>
/// <param name="Result">Result type; <see langword="null"/> for a void function (e.g. <c>internal.print</c>).</param>
/// <param name="Variadic">Type of any further arguments; <see langword="null"/> when the arity is fixed.</param>
public sealed record FunctionType(IReadOnlyList<RegoType?> Args, RegoType? Result, RegoType? Variadic = null) : RegoType
{
    /// <summary>Gets the positional argument types (an immutable snapshot).</summary>
    public IReadOnlyList<RegoType?> Args { get; init => field = Snapshot.OfNullable(value); } = Snapshot.OfNullable(Args, nameof(Args));

    /// <inheritdoc/>
    public bool Equals(FunctionType? other) =>
        other is not null
        && SequenceEqual(this.Args, other.Args)
        && Equals(this.Result, other.Result)
        && Equals(this.Variadic, other.Variadic);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(SequenceHash(this.Args), this.Result, this.Variadic);

    /// <summary>Renders upstream's <c>FuncArgs.String()</c>: <c>(T1, T2, V...)</c>.</summary>
    public string ArgsToString()
    {
        var parts = this.Args.Select(Sprint).ToList();
        if (this.Variadic is not null)
        {
            parts.Add(Sprint(this.Variadic) + "...");
        }

        return "(" + string.Join(", ", parts) + ")";
    }

    /// <inheritdoc/>
    public override string ToString() => this.ArgsToString() + " => " + Sprint(this.Result);
}

/// <summary>
/// A recursive JSON schema definition (<c>types.Recursive</c>): a named reference back to a type that contains it,
/// e.g. the <c>child</c> of <c>{"properties": {"child": {"$ref": "#"}}}</c>. It renders by name only and compares,
/// selects and unifies as the type it wraps; equality is by identity, since the wrapped type may contain this one.
/// </summary>
public sealed record RecursiveType : RegoType
{
    /// <summary>Initializes a new instance of the <see cref="RecursiveType"/> class.</summary>
    /// <param name="name">The <c>$ref</c>, e.g. <c>#/definitions/node</c>.</param>
    /// <param name="type">The referenced type, or <see langword="null"/> until the definition is complete.</param>
    public RecursiveType(string name, RegoType? type)
    {
        this.Name = name;
        this.Type = type;
    }

    /// <summary>Gets the <c>$ref</c> naming the definition.</summary>
    public string Name { get; }

    /// <summary>Gets the referenced type (<c>Unwrap</c>); set once the definition it names is parsed.</summary>
    public RegoType? Type { get; internal set; }

    /// <inheritdoc/>
    public bool Equals(RecursiveType? other) => ReferenceEquals(this, other);

    /// <inheritdoc/>
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    /// <inheritdoc/>
    public override string ToString() => "recursive(" + this.Name + ")";
}
