// -----------------------------------------------------------------------
// <copyright file="TypeChecker.Exprs.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/check.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0: checkExpr,
// checkExprMember, checkExprBuiltin, checkExprEq, unify1/unify2 and the argument and unification error details.
namespace OpaNet.Rego.Compiler.Types;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <content>Expression checks and unification.</content>
public sealed partial class TypeChecker
{
    private TypeCheckError? CheckExpr(TypeEnv env, Expr expr)
    {
        if (this.CheckExprWith(env, expr) is { } withErr)
        {
            return withErr;
        }

        if (expr.Terms is not CallTerms call || call.Terms[0].Value is not Ref op)
        {
            return null;
        }

        var name = RegoText.Format(op);
        var operands = call.Terms.Skip(1).ToList();
        switch (name)
        {
            case "eq":
                return CheckExprEq(env, expr, op, operands);
            case "internal.member_2" or "internal.member_3":
                if (CheckExprMember(env, expr, operands, name == "internal.member_3") is { } err)
                {
                    return err;
                }

                break;
        }

        return this.CheckExprBuiltin(env, expr, op, name, operands);
    }

    // checkExprMember: what `in` may find depends on the collection's own type.
    private static TypeCheckError? CheckExprMember(TypeEnv env, Expr expr, List<Term> args, bool withKey)
    {
        var arity = withKey ? 3 : 2;
        if (args.Count < arity)
        {
            return null;
        }

        var collection = env.GetByValue(args[arity - 1].Value);
        var values = RegoTypes.Values(collection);
        if (values is null)
        {
            return null;
        }

        if (withKey && CheckExprMemberOperand(env, expr, args[0], RegoTypes.Keys(collection)) is { } err)
        {
            return err;
        }

        return CheckExprMemberOperand(env, expr, args[arity - 2], values);
    }

    private static TypeCheckError? CheckExprMemberOperand(TypeEnv env, Expr expr, Term term, RegoType? tpe)
    {
        if (tpe is null || RegoTypes.Nil(tpe))
        {
            return null;
        }

        var have = env.GetByValue(term.Value);
        if ((!RegoTypes.Nil(have) && !Unifies(have, tpe)) || !Unify1(env, term, tpe, false))
        {
            return MatchError(expr, have, tpe);
        }

        return null;
    }

    private TypeCheckError? CheckExprBuiltin(TypeEnv env, Expr expr, Ref op, string name, List<Term> args)
    {
        var tpe = env.GetByRef(op);
        if (tpe is AnyType { Of.Count: 0 })
        {
            // types.A stands for a potential non-local reference.
            return null;
        }

        if (tpe is not FunctionType ftpe)
        {
            return new TypeCheckError(Diagnostic.Error(DiagnosticCodes.TypeError, "undefined function " + name, expr.Location), false);
        }

        this.builtins.TryGet(name, out var descriptor);
        var fargs = ftpe.Result is null ? ftpe.Args.ToList() : [.. ftpe.Args, ftpe.Result];
        var want = FormatWant(ftpe, descriptor, withResult: true);
        RegoType? Arg(int i) => i < fargs.Count ? fargs[i] : ftpe.Variadic;

        if (args.Count > fargs.Count && ftpe.Variadic is null)
        {
            return ArgError(expr, name, "too many arguments", GetArgTypes(env, args), want);
        }

        if (args.Count < ftpe.Args.Count)
        {
            return ArgError(expr, name, "too few arguments", GetArgTypes(env, args), want);
        }

        var pre = GetArgTypes(env, args);
        for (var i = 0; i < args.Count; i++)
        {
            if (pre[i] is not null && !RegoTypes.Nil(pre[i]) && !Unifies(pre[i], Arg(i)))
            {
                return ArgError(expr, name, "invalid argument(s)", pre, want);
            }

            if (!Unify1(env, args[i], Arg(i), false))
            {
                return ArgError(expr, name, "invalid argument(s)", GetArgTypes(env, args), want);
            }
        }

        return null;
    }

    private static TypeCheckError? CheckExprEq(TypeEnv env, Expr expr, Ref op, List<Term> ops)
    {
        var name = RegoText.Format(op);
        var want = FormatWant(EqualityDecl, null, withResult: false);
        if (ops.Count < 2)
        {
            return ArgError(expr, name, "too few arguments", GetArgTypes(env, ops), want);
        }

        if (ops.Count > 2)
        {
            return ArgError(expr, name, "too many arguments", GetArgTypes(env, ops), want);
        }

        var (a, b) = (ops[0], ops[1]);
        var (typeA, typeB) = (env.GetByValue(a.Value), env.GetByValue(b.Value));
        return Unify2(env, a, typeA, b, typeB) ? null : MatchError(expr, typeA, typeB);
    }

    private static bool Unify2(TypeEnv env, Term a, RegoType? typeA, Term b, RegoType? typeB)
    {
        var (nilA, nilB) = (RegoTypes.Nil(typeA), RegoTypes.Nil(typeB));
        if (nilA && !nilB)
        {
            return Unify1(env, a, typeB, false);
        }

        if (nilB && !nilA)
        {
            return Unify1(env, b, typeA, false);
        }

        if (!nilA && !nilB)
        {
            return Unifies(typeA, typeB);
        }

        switch (a.Value)
        {
            case ArrayValue:
                return Unify2Composite(env, a, b);
            case ObjectValue:
                return Unify2Composite(env, a, b);
            case Var:
                switch (b.Value)
                {
                    case Var:
                        return Unify1(env, a, RegoTypes.A, false) && Unify1(env, b, env.GetByValue(a.Value), false);
                    case ArrayValue or ObjectValue:
                        return Unify2Composite(env, b, a);
                    case Ref:
                        return Unify1(env, a, RegoTypes.A, false);
                }

                break;
            case Ref when b.Value is Var:
                return Unify1(env, b, RegoTypes.A, false);
        }

        // An untyped var takes the partially known structure of the other side.
        if (a.Value is Var && typeA is null && typeB is not null)
        {
            return Unify1(env, a, typeB, false);
        }

        if (b.Value is Var && typeB is null && typeA is not null)
        {
            return Unify1(env, b, typeA, false);
        }

        return false;
    }

    // unify2Array and unify2Object: a is an array or object term.
    private static bool Unify2Composite(TypeEnv env, Term a, Term b)
    {
        if (b.Value is Var)
        {
            return Unify1(env, a, RegoTypes.A, false) && Unify1(env, b, env.GetByValue(a.Value), false);
        }

        bool Pair(Term x, Term y) => Unify2(env, x, env.GetByValue(x.Value), y, env.GetByValue(y.Value));
        switch (a.Value, b.Value)
        {
            case (ArrayValue arrA, ArrayValue arrB) when arrA.Elements.Count == arrB.Elements.Count:
                return arrA.Elements.Select((e, i) => Pair(e, arrB.Elements[i])).All(x => x);
            case (ObjectValue objA, ObjectValue objB) when objA.Items.Count == objB.Items.Count:
            {
                foreach (var item in objA.Items)
                {
                    var other = objB.Items.FirstOrDefault(o => AstComparer.Compare(o.Key, item.Key) == 0);
                    if (other is null || !Pair(item.Value, other.Value))
                    {
                        return false;
                    }
                }

                return true;
            }

            default:
                return false;
        }
    }

    // unify1: walks a term's structure, checks it against tpe and infers the types of vars.
    internal static bool Unify1(TypeEnv env, Term term, RegoType? tpe, bool union)
    {
        // A composite term matches the type a recursive type wraps; the walk is bounded by the term, not the type.
        if (term.Value is ArrayValue or ObjectValue or SetValue)
        {
            tpe = RegoTypes.UnwrapRecursive(tpe);
        }

        switch (term.Value)
        {
            case ArrayValue or ObjectValue or SetValue when tpe is AnyType any:
            {
                if (any.Of.Count == 0)
                {
                    foreach (var child in ChildTerms(term.Value))
                    {
                        Unify1(env, child, RegoTypes.A, true);
                    }

                    return true;
                }

                var unifies = false;
                foreach (var member in any.Of)
                {
                    unifies = Unify1(env, term, member, true) || unifies;
                }

                return unifies;
            }

            case ArrayValue array:
                return tpe is ArrayType arrayType
                       && (array.Elements.Count == arrayType.Static.Count || arrayType.Dynamic is not null)
                       && array.Elements.Select((e, i) => Unify1(env, e, RegoTypes.SelectIndex(arrayType, i), union)).All(x => x);
            case ObjectValue obj:
            {
                if (tpe is not ObjectType objType || (obj.Items.Count != objType.Static.Count && objType.Dynamic?.Value is null))
                {
                    return false;
                }

                foreach (var item in obj.Items)
                {
                    if (!RegoText.IsConstant(item.Key.Value))
                    {
                        // The value under a dynamic key is typed any.
                        Unify1(env, item.Value, RegoTypes.A, union);
                    }
                    else if (RegoTypes.Select(objType, item.Key.Value) is not { } child || !Unify1(env, item.Value, child, union))
                    {
                        return false;
                    }
                }

                return true;
            }

            case SetValue set:
            {
                if (tpe is not SetType setType)
                {
                    return false;
                }

                var of = RegoTypes.Values(setType);
                return set.Elements.All(e => Unify1(env, e, of, union));
            }

            case Var:
            {
                if (!union)
                {
                    if (env.GetByValue(term.Value) is { } exist)
                    {
                        return Unifies(exist, tpe);
                    }

                    env.Vars.PutOne(term.Value, tpe);
                }
                else
                {
                    env.Vars.PutOne(term.Value, RegoTypes.Or(env.GetByValue(term.Value), tpe));
                }

                return true;
            }

            default:
                return Unifies(env.GetByValue(term.Value), tpe);
        }
    }

    private static IEnumerable<Term> ChildTerms(AstValue value) =>
        value switch
        {
            ArrayValue a => a.Elements,
            SetValue s => s.Elements,
            ObjectValue o => o.Items.SelectMany(i => new[] { i.Key, i.Value }),
            _ => [],
        };

    private static bool UnifiesAny(AnyType a, RegoType b) =>
        b is not FunctionType && (a.Of.Count == 0 || a.Of.Any(t => Unifies(t, b)));

    private static bool UnifiesArraysStatic(ArrayType a, ArrayType b) =>
        a.Static.Select((t, i) => Unifies(t, RegoTypes.SelectIndex(b, i))).All(x => x);

    private static bool UnifiesObjectsStatic(ObjectType a, ObjectType b)
    {
        foreach (var p in a.Static)
        {
            var tpeB = RegoTypes.Select(b, p.Key);
            if (tpeB is null)
            {
                if (a.Dynamic?.Value is not null || b.Dynamic?.Value is not null)
                {
                    continue;
                }

                return false;
            }

            if (!Unifies(RegoTypes.Select(a, p.Key), tpeB))
            {
                return false;
            }
        }

        return true;
    }

    private static List<RegoType?> GetArgTypes(TypeEnv env, IEnumerable<Term> args) =>
        args.Select(a => env.GetByValue(a.Value)).ToList();

    // FuncArgs.String over upstream's named declaration: "(name: type, ..., result: type, variadic...)".
    // FuncArgs over upstream's named declaration (NamedFuncArgs, plus NamedResult when withResult).
    private static WantArgs FormatWant(FunctionType f, BuiltinDescriptor? descriptor, bool withResult)
    {
        var args = f.Args.Select((t, i) => (descriptor?.Parameters.ElementAtOrDefault(i)?.Name, t)).ToList();
        if (withResult && f.Result is not null)
        {
            args.Add((descriptor?.ResultParameter?.Name, f.Result));
        }

        return new WantArgs(args, f.Variadic);
    }

    // newArgError with ArgErrDetail.
    private static TypeCheckError ArgError(Expr expr, string name, string msg, List<RegoType?> have, WantArgs want) =>
        new(
            Diagnostic.Error(DiagnosticCodes.TypeError, name + ": " + msg, expr.Location) with { Details = ArgLines(have, want.Args, want.Variadic) },
            have.Any(RegoTypes.Nil));

    // "match error" with UnificationErrDetail.
    private static TypeCheckError MatchError(Expr expr, RegoType? left, RegoType? right) =>
        new(
            Diagnostic.Error(DiagnosticCodes.TypeError, "match error", expr.Location) with { Details = UnificationLines(left, right) },
            RegoTypes.Nil(left) || RegoTypes.Nil(right));

    private sealed record WantArgs(List<(string? Name, RegoType? Type)> Args, RegoType? Variadic);

    // An error and whether it was caused by an unknown type (typeErrorCause.nilType).
    private sealed record TypeCheckError(Diagnostic Diagnostic, bool NilType);
}