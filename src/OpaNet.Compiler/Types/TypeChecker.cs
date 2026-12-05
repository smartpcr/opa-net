// -----------------------------------------------------------------------
// <copyright file="TypeChecker.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/check.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0: CheckTypes,
// CheckBody, checkClosures, checkRule, nestedObject, checkExpr(Member|Builtin|Eq), unify1/unify2, unifies, the
// refChecker, the error details (detail elision is in TypeChecker.Elide.cs), schema annotations (getSchemaType,
// processAnnotation, getPrefix, override, getObjectType), with modifiers (withEnv, relaxedDependents,
// checkExprWith) and recursive types (types.Recursive via RecursiveType, with coinductive unifies/Compare guarded
// by RecursivePairs; SchemaParser handles cachedDef). Not ported: relaxEmptyCollections for rules replaced by
// `with` (isReplaced).
namespace OpaNet.Rego.Compiler.Types;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>check.go typeChecker: infers types for refs, calls, comprehensions and rule values.</summary>
public sealed partial class TypeChecker
{
    private const string MatchErrorDocsUrl = "https://www.openpolicyagent.org/docs/errors/rego-type-error/match-error";

    private static readonly FunctionType EqualityDecl = new([RegoTypes.A, RegoTypes.A], RegoTypes.B);

    private readonly BuiltinCatalog builtins;
    private readonly Func<Ref, Ref> varRewriter;
    private static readonly DynamicProperty DynamicAnyAny = new(RegoTypes.A, RegoTypes.A);

    [ThreadStatic]
    private static RecursivePairs? unifying;

    private readonly SchemaSet? schemas;
    private readonly List<Diagnostic> errs = [];
    private readonly Dictionary<string, RegoType> schemaTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeTreeNode?> withTrees = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="TypeChecker"/> class.</summary>
    /// <param name="builtins">The builtins of the active capabilities.</param>
    /// <param name="varRewriter">Maps generated vars in refs back to source vars, for error messages.</param>
    /// <param name="schemas">The schemas <c># METADATA</c> <c>schemas:</c> annotations refer to.</param>
    public TypeChecker(BuiltinCatalog builtins, Func<Ref, Ref>? varRewriter = null, SchemaSet? schemas = null)
    {
        this.builtins = builtins ?? throw new ArgumentNullException(nameof(builtins));
        this.varRewriter = varRewriter ?? (r => r);
        this.schemas = schemas;
    }

    /// <summary>Gets the type of <c>input</c> (from the input schema), or <see langword="null"/> when unknown.</summary>
    public RegoType? InputType { get; init; }

    /// <summary>Gets getRuleAnnotation: the schema annotations that apply to a rule, outermost scope first.</summary>
    public Func<Rule, IEnumerable<SchemaAnnotation>>? RuleSchemas { get; init; }

    /// <summary>Gets the dependentsResolver: the ground refs of the rules that depend on a <c>with</c> target.</summary>
    public Func<Ref, IEnumerable<Ref>>? DependentsResolver { get; init; }

    /// <summary>Env: a type environment holding the declarations of the builtins.</summary>
    public TypeEnv Env()
    {
        var env = new TypeEnv(this.Copy);
        foreach (var builtin in this.builtins.Descriptors)
        {
            var parts = builtin.Name.Split('.');
            var node = env.Tree.ChildOrNew(new Var(parts[0]));
            foreach (var part in parts.Skip(1))
            {
                node = node.ChildOrNew(new StringValue(part));
            }

            node.Value = builtin.Decl;
        }

        if (this.InputType is not null)
        {
            env.Tree.Put([new Term(new Var("input"))], this.InputType);
        }

        return env;
    }

    /// <summary>CheckTypes: checks <paramref name="sorted"/> rules (dependencies first) and types their refs.</summary>
    public (TypeEnv Env, IReadOnlyList<Diagnostic> Errors) CheckTypes(TypeEnv env, IEnumerable<Rule> sorted, Func<Rule, Ref> ruleRef)
    {
        env = env.Wrap();
        foreach (var rule in sorted)
        {
            this.CheckRule(env, rule, ruleRef(rule));
        }

        return (env, this.errs);
    }

    /// <summary>CheckBody: checks <paramref name="body"/>; the returned environment types the body's vars.</summary>
    public (TypeEnv Env, IReadOnlyList<Diagnostic> Errors) CheckBody(TypeEnv env, Body body)
    {
        var errors = new List<Diagnostic>();
        env = env.Wrap();
        this.CheckExprs(env, body, errors);
        this.errs.AddRange(errors);
        return (env, errors);
    }

    internal static bool IsEmptyCollectionType(RegoType? tpe) =>
        RegoTypes.UnwrapRecursive(tpe) switch
        {
            ObjectType o => o.Static.Count == 0 && o.Dynamic is null,
            ArrayType a => a.Static.Count == 0 && a.Dynamic is null,
            SetType s => s.Of is null,
            _ => false,
        };

    // unifies: whether two types are compatible.
    internal static bool Unifies(RegoType? a, RegoType? b)
    {
        if (a is null || b is null)
        {
            return false;
        }

        if (a is not RecursiveType && b is not RecursiveType)
        {
            return UnifiesUnwrapped(a, b);
        }

        // A pair met again while it is still being unified closes a cycle: nothing conflicted so far (coinduction).
        unifying ??= new RecursivePairs();
        if (!unifying.Enter(a, b))
        {
            return true;
        }

        try
        {
            return UnifiesUnwrapped(RegoTypes.UnwrapRecursive(a), RegoTypes.UnwrapRecursive(b));
        }
        finally
        {
            unifying.Exit(a, b);
        }
    }

    private static bool UnifiesUnwrapped(RegoType? a, RegoType? b)
    {
        if (a is null || b is null)
        {
            return false;
        }

        if (a is AnyType anyA && UnifiesAny(anyA, b))
        {
            return true;
        }

        if (b is AnyType anyB && UnifiesAny(anyB, a))
        {
            return true;
        }

        if (a is AnyType || b is AnyType)
        {
            return false;
        }

        switch (a)
        {
            case NullType:
                return b is NullType;
            case BooleanType:
                return b is BooleanType;
            case NumberType:
                return b is NumberType;
            case StringType:
                return b is StringType;
            case ArrayType arrA:
                return b is ArrayType arrB && UnifiesArraysStatic(arrA, arrB) && UnifiesArraysStatic(arrB, arrA)
                       && (arrA.Dynamic is null || arrB.Dynamic is null || Unifies(arrA.Dynamic, arrB.Dynamic));
            case ObjectType objA:
                return b is ObjectType objB && UnifiesObjectsStatic(objA, objB) && UnifiesObjectsStatic(objB, objA)
                       && (objA.Dynamic?.Value is null || objB.Dynamic?.Value is null || Unifies(objA.Dynamic.Value, objB.Dynamic.Value));
            case SetType setA:
                return b is SetType setB && (setA.Of is null || setB.Of is null || Unifies(RegoTypes.Values(setA), RegoTypes.Values(setB)));
            case FunctionType fA:
                return b is FunctionType fB && RegoTypes.Arity(fA) == RegoTypes.Arity(fB)
                       && fA.Args.Select((t, i) => Unifies(t, fB.Args[i])).All(x => x);

            default:
                throw new InvalidOperationException("unreachable");
        }
    }

    // Ref.IsGround: the head is not part of a ref's groundness (data.x.q is ground).
    private static bool IsGroundRef(Ref reference) => RegoText.GroundPrefix(reference).Terms.Count == reference.Terms.Count;

    private TypeChecker Copy() => new(this.builtins, this.varRewriter, this.schemas)
    {
        InputType = this.InputType,
        RuleSchemas = this.RuleSchemas,
        DependentsResolver = this.DependentsResolver,
    };

    // CheckBody's WalkExprs loop. Upstream has no not/and/or bodies: their expressions are checked like top-level ones,
    // `not` and `and` in the enclosing scope and each `or` branch in its own (bindings of one branch are not visible to
    // the other or afterwards). `every` bodies are skipped exactly like upstream, whose WalkExprs callback returns true.
    private void CheckExprs(TypeEnv env, Body body, List<Diagnostic> errors)
    {
        foreach (var expr in body.Exprs)
        {
            switch (expr.Terms)
            {
                case Not n:
                    this.CheckExprs(env, n.Body, errors);
                    continue;
                case LogicalAnd and:
                    this.CheckExprs(env, and.Lhs, errors);
                    this.CheckExprs(env, and.Rhs, errors);
                    continue;
                case LogicalOr or:
                    this.CheckExprs(env.Wrap(), or.Lhs, errors);
                    this.CheckExprs(env.Wrap(), or.Rhs, errors);
                    continue;
            }

            var exprEnv = this.WithEnv(env, expr);
            var closureErrs = this.CheckClosures(exprEnv, expr);
            errors.AddRange(closureErrs);
            var refs = new RefChecker(exprEnv, this.varRewriter);
            refs.Walk(expr);
            errors.AddRange(refs.Errors);
            if (this.CheckExpr(exprEnv, expr) is { } err)
            {
                // A nil-typed error is likely the result of a more specific error in a ref or closure.
                var skip = (closureErrs.Count > 0 || refs.Errors.Count > 0) && err.NilType;
                if (!skip)
                {
                    errors.Add(err.Diagnostic);
                }
            }
        }
    }

    private List<Diagnostic> CheckClosures(TypeEnv env, Expr expr)
    {
        var result = new List<Diagnostic>();
        new AstVisitor(x =>
        {
            var body = x switch
            {
                ArrayComprehension ac => ac.Body,
                SetComprehension sc => sc.Body,
                ObjectComprehension oc => oc.Body,
                _ => null,
            };
            if (body is null)
            {
                return false;
            }

            var (_, errs) = this.Copy().CheckBody(env, body);
            if (errs.Count > 0)
            {
                result = [.. errs];
                return true;
            }

            return false;
        }).Walk(expr);
        return result;
    }

    private void CheckRule(TypeEnv env, Rule rule, Ref path)
    {
        env = env.Wrap();
        foreach (var annot in this.RuleSchemas?.Invoke(rule) ?? [])
        {
            if (this.ApplySchemaAnnotation(env, annot, rule) is { } annotErr)
            {
                this.errs.Add(annotErr);
            }
        }

        var (cpy, err) = this.CheckBody(env, rule.Body);
        env = env.Next!;
        if (err.Count > 0)
        {
            // Rules with errors are typed any so that refs to them do not cause further errors.
            env.Tree.Put(path.Terms, RegoTypes.A);
            return;
        }

        RegoType? tpe = null;
        var head = rule.Head;
        if (head.Args.Count > 0)
        {
            foreach (var arg in head.Args)
            {
                // Args not referred to in the body are inferred as any.
                AstVisitor.WalkVars(arg, v =>
                {
                    if (cpy.GetByValue(v) is null)
                    {
                        cpy.Vars.PutOne(v, RegoTypes.A);
                    }
                });
            }

            tpe = new FunctionType(head.Args.Select(a => cpy.GetByValue(a.Value)).ToList(), cpy.GetByValue(head.Value!.Value));
        }
        else if (head.Kind == RuleKind.SingleValue)
        {
            var typeV = head.Value is null ? null : cpy.GetByValue(head.Value.Value);
            if (!IsGroundRef(path))
            {
                // e.g. store object[string: whatever] at data.p.q.r, not data.p.q.r[x].
                var ground = RegoText.GroundPrefix(path);
                tpe = NestedObject(cpy, path.Terms.Skip(ground.Terms.Count).ToList(), typeV);
                path = ground;
            }
            else
            {
                tpe = typeV;
            }
        }
        else if (head.Key is not null && cpy.GetByValue(head.Key.Value) is { } typeK)
        {
            tpe = new SetType(typeK);
            if (!IsGroundRef(path))
            {
                var ground = RegoText.GroundPrefix(path);
                tpe = NestedObject(cpy, path.Terms.Skip(ground.Terms.Count).ToList(), tpe);
                path = ground;
            }
        }

        if (tpe is not null)
        {
            env.Tree.Insert(path.Terms, tpe, env);
        }
    }

    // nestedObject: one object level per path term, each contributing only to the dynamic part.
    private static RegoType? NestedObject(TypeEnv env, IReadOnlyList<Term> path, RegoType? tpe)
    {
        for (var i = path.Count - 1; i >= 0 && tpe is not null; i--)
        {
            var typeK = env.GetByValue(path[i].Value);
            tpe = typeK is null ? null : RegoTypes.NewObject(null, new DynamicProperty(typeK, tpe));
        }

        return tpe;
    }
}
