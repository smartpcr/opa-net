// -----------------------------------------------------------------------
// <copyright file="Policy.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

/// <summary>A lowered module (<c>ast.Module</c>); produced by <c>AstLowerer</c> (architecture.md 2.1, 3.2).</summary>
public sealed class Module : AstNode
{
    /// <summary>Gets the package declaration.</summary>
    public required Package Package { get; init; }

    /// <summary>Gets the imports in source order.</summary>
    public IReadOnlyList<Import> Imports { get; init; } = [];

    /// <summary>Gets every <c># METADATA</c> block of the module, in source order.</summary>
    public IReadOnlyList<Annotations> Annotations { get; init; } = [];

    /// <summary>Gets the rules in source order; <c>else</c> clauses hang off <see cref="Rule.Else"/>.</summary>
    public IReadOnlyList<Rule> Rules { get; init; } = [];

    /// <summary>Gets every comment of the module, in source order.</summary>
    public IReadOnlyList<Comment> Comments { get; init; } = [];

    /// <summary>Gets the effective Rego version the module was parsed at.</summary>
    public RegoVersion RegoVersion { get; init; } = RegoVersion.V2;
}

/// <summary><c>package a.b</c>; <see cref="Path"/> is rooted at <c>data</c> (<c>data.a.b</c>).</summary>
public sealed class Package : AstNode
{
    /// <summary>Gets the package path: the <c>data</c> var followed by string terms.</summary>
    public required Ref Path { get; init; }
}

/// <summary><c>import data.x as y</c>.</summary>
public sealed class Import : AstNode
{
    /// <summary>Gets the imported path: a term holding a <see cref="Ref"/> (or a bare <see cref="Var"/>).</summary>
    public required Term Path { get; init; }

    /// <summary>Gets the alias, or <see langword="null"/> when none is given.</summary>
    public string? Alias { get; init; }

    /// <summary>Gets the location of the alias variable, or <see langword="null"/> when there is no alias.</summary>
    public Location? AliasLocation { get; init; }
}

/// <summary>A rule (<c>ast.Rule</c>), a <c>default</c> rule, or an <c>else</c> clause of one.</summary>
public sealed class Rule : AstNode
{
    private IReadOnlyList<Annotations> annotations = [];

    /// <summary>Gets a value indicating whether this is a <c>default</c> rule.</summary>
    public bool Default { get; init; }

    /// <summary>Gets the head.</summary>
    public required Head Head { get; init; }

    /// <summary>Gets the body; rules without one get upstream's generated <c>true</c> body.</summary>
    public required Body Body { get; init; }

    /// <summary>Gets the next <c>else</c> clause, or <see langword="null"/>.</summary>
    public Rule? Else { get; init; }

    /// <summary>Gets the <c># METADATA</c> blocks attached to this rule.</summary>
    public IReadOnlyList<Annotations> Annotations { get => this.annotations; init => this.annotations = value; }

    /// <summary>Gets the module containing this rule (back-reference set by the lowerer; not part of comparisons).</summary>
    public Module? Module { get; internal set; }

    // The lowerer attaches annotations once the whole module is known (annotations.go attachRuleAnnotations).
    internal void SetAnnotations(IReadOnlyList<Annotations> value) => this.annotations = value;
}

/// <summary>The kind of a rule (architecture.md 3.2).</summary>
public enum RuleKind
{
    /// <summary>Produces one value: <c>p := 1</c>, <c>p if ...</c>, <c>p[k] := v</c>.</summary>
    SingleValue,

    /// <summary>Produces a set: <c>p contains x if ...</c>.</summary>
    MultiValue,

    /// <summary>A function: <c>f(x) := y</c>.</summary>
    Function,
}

/// <summary>A rule head (<c>ast.Head</c>).</summary>
public sealed class Head : AstNode
{
    /// <summary>Gets the rule name, or <see langword="null"/> for ref heads whose name upstream leaves empty.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the head reference (<c>a.b[c]</c>; a single var for simple heads).</summary>
    public required Ref Reference { get; init; }

    /// <summary>Gets the function arguments; empty for non-functions.</summary>
    public IReadOnlyList<Term> Args { get; init; } = [];

    /// <summary>Gets the <c>contains</c> key (or legacy partial-set key), or <see langword="null"/>.</summary>
    public Term? Key { get; init; }

    /// <summary>Gets the value, or <see langword="null"/> for multi-value rules.</summary>
    public Term? Value { get; init; }

    /// <summary>Gets a value indicating whether the value was given with <c>:=</c>.</summary>
    public bool Assign { get; init; }

    /// <summary>Gets the rule kind.</summary>
    public RuleKind Kind => this.Args.Count > 0
        ? RuleKind.Function
        : this.Key is not null && this.Value is null ? RuleKind.MultiValue : RuleKind.SingleValue;
}

/// <summary>A body: a conjunction of expressions (<c>ast.Body</c>).</summary>
/// <param name="exprs">The expressions in order.</param>
public sealed class Body(IReadOnlyList<Expr> exprs)
{
    /// <summary>Gets the expressions in order.</summary>
    public IReadOnlyList<Expr> Exprs { get; } = exprs ?? throw new ArgumentNullException(nameof(exprs));
}

/// <summary>
/// A body expression (<c>ast.Expr</c>). <see cref="Terms"/> is a <see cref="Term"/>, <see cref="CallTerms"/>,
/// <see cref="SomeDecl"/>, <see cref="Every"/>, <see cref="Not"/>, <see cref="LogicalAnd"/> or <see cref="LogicalOr"/>.
/// </summary>
public sealed class Expr : AstNode
{
    private readonly AstNode terms = null!;

    /// <summary>Gets the position of the expression within its body.</summary>
    public int Index { get; init; }

    /// <summary>Gets a value indicating whether the expression is negated with <c>not</c>.</summary>
    public bool Negated { get; init; }

    /// <summary>Gets a value indicating whether upstream generated the expression (e.g. the <c>true</c> body).</summary>
    public bool Generated { get; init; }

    /// <summary>
    /// Gets a value indicating whether the compiler rewrote this <c>eq</c> expression from a <c>:=</c> assignment
    /// (upstream's unexported <c>fromAssignment</c>; not serialized and not part of comparisons).
    /// </summary>
    public bool FromAssignment { get; init; }

    /// <summary>Gets the expression payload; see <see cref="Expr"/> for the permitted types.</summary>
    public required AstNode Terms
    {
        get => this.terms;
        init => this.terms = value is Term or CallTerms or SomeDecl or Every or Not or LogicalAnd or LogicalOr
            ? value
            : throw new ArgumentException($"{value?.GetType().Name ?? "null"} cannot be the terms of an expression.", nameof(value));
    }

    /// <summary>Gets the <c>with</c> modifiers.</summary>
    public IReadOnlyList<With> With { get; init; } = [];
}

/// <summary>The terms of a call expression (<c>[]*ast.Term</c>): the operator followed by the operands.</summary>
/// <param name="terms">The operator term followed by the operands; never empty.</param>
public sealed class CallTerms(IReadOnlyList<Term> terms) : AstNode
{
    /// <summary>Gets the operator term followed by the operands.</summary>
    public IReadOnlyList<Term> Terms { get; } = terms is { Count: > 0 }
        ? terms
        : throw new ArgumentException("A call expression has an operator.", nameof(terms));
}

/// <summary><c>some x, y</c> or <c>some k, v in xs</c> (the latter as one <c>internal.member_*</c> call symbol).</summary>
public sealed class SomeDecl : AstNode
{
    /// <summary>Gets the declared symbols: vars, or one call term for the <c>in</c> form.</summary>
    public required IReadOnlyList<Term> Symbols { get; init; }
}

/// <summary><c>every k, v in domain { body }</c>.</summary>
public sealed class Every : AstNode
{
    /// <summary>Gets the key variable, or <see langword="null"/> for <c>every v in xs</c>.</summary>
    public Term? Key { get; init; }

    /// <summary>Gets the value variable.</summary>
    public required Term Value { get; init; }

    /// <summary>Gets the domain.</summary>
    public required Term Domain { get; init; }

    /// <summary>Gets the body.</summary>
    public required Body Body { get; init; }
}

/// <summary>A negated body, <c>not { ... }</c> or a v2 <c>not</c> over a compound operand (<c>ast.Not</c>).</summary>
public sealed class Not : AstNode
{
    /// <summary>Gets the negated body.</summary>
    public required Body Body { get; init; }

    /// <summary>Gets a value indicating whether the body was written as explicit braces.</summary>
    public bool ExplicitBody { get; init; }
}

/// <summary><c>lhs and rhs</c> (v2, or v1 with <c>future.keywords.and</c>).</summary>
public sealed class LogicalAnd : AstNode
{
    /// <summary>Gets the left operand.</summary>
    public required Body Lhs { get; init; }

    /// <summary>Gets the right operand.</summary>
    public required Body Rhs { get; init; }

    /// <summary>Gets a value indicating whether the left operand was an explicit <c>{ ... }</c> body.</summary>
    public bool ExplicitLhs { get; init; }

    /// <summary>Gets a value indicating whether the right operand was an explicit <c>{ ... }</c> body.</summary>
    public bool ExplicitRhs { get; init; }
}

/// <summary><c>lhs or rhs</c> (v2, or v1 with <c>future.keywords.or</c>).</summary>
public sealed class LogicalOr : AstNode
{
    /// <summary>Gets the left operand.</summary>
    public required Body Lhs { get; init; }

    /// <summary>Gets the right operand.</summary>
    public required Body Rhs { get; init; }

    /// <summary>Gets a value indicating whether the left operand was an explicit <c>{ ... }</c> body.</summary>
    public bool ExplicitLhs { get; init; }

    /// <summary>Gets a value indicating whether the right operand was an explicit <c>{ ... }</c> body.</summary>
    public bool ExplicitRhs { get; init; }
}

/// <summary><c>with target as value</c>.</summary>
public sealed class With : AstNode
{
    /// <summary>Gets the target reference.</summary>
    public required Term Target { get; init; }

    /// <summary>Gets the replacement value.</summary>
    public required Term Value { get; init; }
}

/// <summary>A <c>#</c> comment; <see cref="Text"/> excludes the <c>#</c> (<c>ast.Comment</c>).</summary>
public sealed class Comment : AstNode
{
    /// <summary>Gets the comment text after the <c>#</c>, as UTF-8 bytes (upstream emits it base64-encoded).</summary>
    public required ReadOnlyMemory<byte> Text { get; init; }
}
