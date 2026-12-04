// -----------------------------------------------------------------------
// <copyright file="FmtModel.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// A source location as upstream's <c>ast.Location</c>: 1-based row and column, an offset and the text the node spans.
/// Locations are compared by reference where upstream compares pointers, so a shared instance means "the same location".
/// </summary>
internal sealed class FLoc(int row, int col, int offset, string text)
{
    public int Row { get; set; } = row;

    public int Col { get; set; } = col;

    public int Offset { get; set; } = offset;

    public string Text { get; set; } = text;

    public FLoc Copy() => new(this.Row, this.Col, this.Offset, this.Text);
}

/// <summary>The value kinds of a term (upstream <c>ast.Value</c>).</summary>
internal enum FTermKind
{
    Null,
    Bool,
    Number,
    String,
    Var,
    Ref,
    Array,
    Object,
    Set,
    ArrayCompr,
    SetCompr,
    ObjectCompr,
    Call,
    Template,
}

/// <summary>A term (upstream <c>ast.Term</c>), flattened into one class with a kind discriminator.</summary>
internal sealed class FTerm(FTermKind kind, FLoc loc)
{
    public FTermKind Kind { get; } = kind;

    public FLoc Loc { get; set; } = loc;

    /// <summary>Gets or sets the scalar value: a var name, number literal, decoded string, or <c>true</c>/<c>false</c>.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Gets or sets the ref segments (head first), array/set elements, or call terms (operator first).</summary>
    public List<FTerm> Items { get; set; } = [];

    /// <summary>Gets or sets the object entries.</summary>
    public List<(FTerm Key, FTerm Value)> Pairs { get; set; } = [];

    /// <summary>Gets or sets the comprehension term (array/set) or key (object).</summary>
    public FTerm? Head { get; set; }

    /// <summary>Gets or sets the object comprehension value.</summary>
    public FTerm? Tail { get; set; }

    /// <summary>Gets or sets the comprehension body.</summary>
    public List<FExpr> Body { get; set; } = [];

    /// <summary>Gets or sets the template string parts: <see cref="FExpr"/> or <see cref="FTerm"/>.</summary>
    public List<object> Parts { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether a template string is raw (multi-line).</summary>
    public bool MultiLine { get; set; }

    public bool IsWildcard => this.Kind == FTermKind.Var && this.Value.StartsWith('$');

    public bool IsTrue => this.Kind == FTermKind.Bool && this.Value == "true";

    public static FTerm Var(string name, FLoc loc) => new(FTermKind.Var, loc) { Value = name };

    public static FTerm Str(string value, FLoc loc) => new(FTermKind.String, loc) { Value = value };

    public static FTerm Bool(bool value, FLoc loc) => new(FTermKind.Bool, loc) { Value = value ? "true" : "false" };

    public static FTerm RefOf(FLoc loc, params FTerm[] items) => new(FTermKind.Ref, loc) { Items = [.. items] };
}

/// <summary>The kinds of an expression's terms (upstream <c>Expr.Terms</c>).</summary>
internal enum FExprKind
{
    Term,
    Call,
    Some,
    Every,
    Not,
    And,
    Or,
}

/// <summary>A <c>with</c> modifier.</summary>
internal sealed class FWith(FTerm target, FTerm value, FLoc loc)
{
    public FTerm Target { get; } = target;

    public FTerm Value { get; } = value;

    public FLoc Loc { get; } = loc;
}

/// <summary>An expression (upstream <c>ast.Expr</c>) and its node payload.</summary>
internal sealed class FExpr(FExprKind kind, FLoc loc)
{
    public FExprKind Kind { get; } = kind;

    public FLoc Loc { get; set; } = loc;

    public bool Negated { get; set; }

    public List<FWith> Withs { get; set; } = [];

    /// <summary>Gets or sets the term of a term expression.</summary>
    public FTerm? Term { get; set; }

    /// <summary>Gets or sets the call terms (operator first), or the <c>some</c> symbols.</summary>
    public List<FTerm> Terms { get; set; } = [];

    /// <summary>Gets or sets the location of the node itself (some/every/not/and/or).</summary>
    public FLoc? NodeLoc { get; set; }

    public FTerm? EveryKey { get; set; }

    public FTerm? EveryValue { get; set; }

    public FTerm? EveryDomain { get; set; }

    /// <summary>Gets or sets the body of every/not, or the lhs of and/or.</summary>
    public List<FExpr> Body { get; set; } = [];

    /// <summary>Gets or sets the rhs of and/or.</summary>
    public List<FExpr> Rhs { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether a not body (or an and/or lhs) is explicit (braced).</summary>
    public bool Explicit { get; set; }

    public bool ExplicitRhs { get; set; }

    public bool IsCall => this.Kind == FExprKind.Call;

    public bool IsLogical => this.Kind is FExprKind.And or FExprKind.Or;

    public string? Operator => this.Kind == FExprKind.Call ? FmtNames.RefName(this.Terms[0]) : null;
}

/// <summary>A rule head.</summary>
internal sealed class FHead
{
    public required FLoc Loc { get; set; }

    public List<FTerm> Reference { get; set; } = [];

    public string Name { get; set; } = string.Empty;

    public List<FTerm> Args { get; set; } = [];

    public FTerm? Key { get; set; }

    public FTerm? Value { get; set; }

    /// <summary>Gets or sets a value indicating whether the head uses <c>:=</c>.</summary>
    public bool Assign { get; set; }

    public FHead Copy() => new()
    {
        Loc = this.Loc,
        Reference = this.Reference,
        Name = this.Name,
        Args = this.Args,
        Key = this.Key,
        Value = this.Value,
        Assign = this.Assign,
    };
}

/// <summary>A rule, with its else chain.</summary>
internal sealed class FRule
{
    public required FLoc Loc { get; set; }

    public required FHead Head { get; set; }

    public List<FExpr> Body { get; set; } = [];

    public FRule? Else { get; set; }

    public bool Default { get; set; }
}

/// <summary>An import.</summary>
internal sealed class FImport
{
    public required FLoc Loc { get; set; }

    public required FTerm Path { get; set; }

    public string? Alias { get; set; }

    public bool Added { get; set; }
}

/// <summary>A comment; <see cref="Text"/> excludes the leading <c>#</c>.</summary>
internal sealed class FComment(string text, FLoc loc)
{
    public string Text { get; set; } = text;

    public FLoc Loc { get; } = loc;
}

/// <summary>A lowered module.</summary>
internal sealed class FModule
{
    public required FLoc PackageLoc { get; set; }

    public required List<FTerm> PackagePath { get; set; }

    public List<FImport> Imports { get; } = [];

    public List<FRule> Rules { get; } = [];

    public List<FComment> Comments { get; } = [];

    /// <summary>Gets or sets a value indicating whether <c>and</c>/<c>or</c> are keywords at the end of the module.</summary>
    public bool RegoV2Imported { get; set; }

    /// <summary>Gets or sets the parse baseline, which is the formatting target (upstream <c>Opts.RegoVersion</c>).</summary>
    public RegoVersion Baseline { get; set; } = RegoVersion.V1;
}
