// -----------------------------------------------------------------------
// <copyright file="TypeChecker.Refs.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/check.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0: refChecker
// (Visit, checkApply, checkRef, checkRefLeaf), getOneOfForNode/getOneOfForType and the RefErr*Detail lines.
namespace OpaNet.Rego.Compiler.Types;

using System.Text.RegularExpressions;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <content>The reference checker.</content>
public sealed partial class TypeChecker
{
    [GeneratedRegex(@"__local[0-9]+__")]
    private static partial Regex LocalVarPattern();

    private static string FormatPrefix(Ref reference, int length) =>
        length <= 0 ? string.Empty : RegoText.Format(new Ref(reference.Terms.Take(length).ToList()));

    private static string FormatValues(IReadOnlyList<AstValue> values) =>
        "[" + string.Join(" ", values.Select(RegoText.Format)) + "]";

    private static List<AstValue> OneOfForNode(TypeTreeNode node)
    {
        var keys = node.Children.Select(c => c.Key).ToList();
        keys.Sort(AstComparer.Compare);
        return keys;
    }

    private static List<AstValue> OneOfForType(RegoType? tpe)
    {
        var result = new List<AstValue>();
        switch (tpe)
        {
            case ObjectType obj:
                result.AddRange(obj.Static.Select(p => p.Key));
                break;
            case RecursiveType rec:
                return OneOfForType(rec.Type);
            case AnyType any:
                result.AddRange(any.Of.SelectMany(OneOfForType));
                break;
        }

        var distinct = result.Distinct(AstValueKeyComparer.Instance).ToList();
        distinct.Sort(AstComparer.Compare);
        return distinct;
    }

    private static Diagnostic RefError(Ref reference, Location? location, IReadOnlyList<string> details) =>
        Diagnostic.Error(DiagnosticCodes.TypeError, "undefined ref: " + RegoText.Format(reference), location) with { Details = details };

    private static Diagnostic RefErrInvalid(Ref reference, Location? location, int pos, RegoType? have, RegoType? want, IReadOnlyList<AstValue>? oneOf)
    {
        var pad = new string(' ', FormatPrefix(reference, pos).Length + 1);
        List<string> lines = [RegoText.Format(reference), pad + "^"];
        lines.Add(have is not null ? pad + "have (type): " + have : pad + "have: " + RegoText.Format(reference.Terms[pos]));
        if (oneOf is { Count: > 0 })
        {
            lines.Add(pad + "want (one of): " + FormatValues(oneOf));
        }
        else if (want is null)
        {
            lines.Add(pad + "want (one of): []");
        }
        else
        {
            lines.Add(pad + "want (type): " + want);
        }

        return RefError(reference, location, lines);
    }

    private static Diagnostic RefErrIndexOutOfBounds(Ref reference, Location? location, int pos, long index, int length)
    {
        var pad = new string(' ', FormatPrefix(reference, pos).Length + 1);
        return RefError(
            reference,
            location,
            [RegoText.Format(reference), pad + "^", pad + "index " + index + " out of bounds for array of length " + length]);
    }

    private static Diagnostic RefErrUnsupported(Ref reference, Location? location, int pos, RegoType have)
    {
        List<string> lines = [RegoText.Format(reference), new string('^', FormatPrefix(reference, pos + 1).Length), "have: " + have];
        if (have is not FunctionType)
        {
            return RefError(reference, location, lines);
        }

        // Drop any trailing reference to an unidentified parameter (e.g. __local1__).
        var function = LocalVarPattern().IsMatch(RegoText.Format(reference.Terms[^1]))
            ? FormatPrefix(reference, reference.Terms.Count - 1)
            : RegoText.Format(reference);
        return Diagnostic.Error(DiagnosticCodes.TypeError, "function " + function + " used as reference, not called", location) with { Details = lines };
    }

    // refChecker: checks every ref of an expression against the type environment.
    private sealed class RefChecker(TypeEnv env, Func<Ref, Ref> varRewriter)
    {
        public List<Diagnostic> Errors { get; } = [];

        public void Walk(object node) => new AstVisitor(this.Visit).Walk(node);

        private bool Visit(object x)
        {
            switch (x)
            {
                case ArrayComprehension or ObjectComprehension or SetComprehension:
                    return true;
                case Expr expr:
                    switch (expr.Terms)
                    {
                        case CallTerms call:
                            foreach (var term in call.Terms.Skip(1))
                            {
                                this.Walk(term);
                            }

                            return true;
                        case Term term:
                            this.Walk(term);
                            return true;
                        case Not not:
                            this.Walk(not.Body);
                            return true;
                    }

                    break;
                case Ref reference:
                    if (env.GetByRef(reference) is FunctionType ftpe)
                    {
                        // First-class functions are not supported, except for `with`.
                        this.Errors.Add(RefErrUnsupported(varRewriter(reference), reference.Terms[0].Location, reference.Terms.Count - 1, ftpe));
                        return true;
                    }

                    if (this.CheckRef(env, env.Tree, reference, 0) is { } err)
                    {
                        this.Errors.Add(err);
                    }

                    break;
            }

            return false;
        }

        private Diagnostic? CheckRef(TypeEnv curr, TypeTreeNode node, Ref reference, int idx)
        {
            var terms = reference.Terms;
            if (idx == terms.Count)
            {
                return null;
            }

            var head = terms[idx];
            var location = terms[0].Location;

            // The shortest possible rule ref is data.a.b: elements 1 and 2 must be strings or vars.
            if ((idx == 1 || idx == 2) && head.Value is not (Var or StringValue))
            {
                return RefErrInvalid(varRewriter(reference), location, idx, env.GetByValue(head.Value), RegoTypes.S, OneOfForNode(node));
            }

            if (head.Value is Var && idx != 0)
            {
                var tpe = RegoTypes.Keys(env.GetRefRecExtent(node));
                if (env.GetByValue(head.Value) is { } exist)
                {
                    if (!Unifies(tpe, exist))
                    {
                        return RefErrInvalid(varRewriter(reference), location, idx, exist, tpe, OneOfForNode(node));
                    }
                }
                else
                {
                    env.Vars.PutOne(head.Value, tpe);
                }
            }

            var child = node.Child(head.Value);
            if (child is null)
            {
                // idx is reset on purpose: we start over.
                if (curr.Next is { } next)
                {
                    return this.CheckRef(next, next.Tree, reference, 0);
                }

                if (TypeEnv.IsRootDocument(terms[0]))
                {
                    if (idx != 0)
                    {
                        foreach (var (_, c) in node.Children.ToList())
                        {
                            _ = this.CheckRef(curr, c, reference, idx + 1);
                        }

                        return null;
                    }

                    return this.CheckRefLeaf(RegoTypes.A, reference, 1);
                }

                return this.CheckRefLeaf(RegoTypes.A, reference, 0);
            }

            return child.Leaf
                ? this.CheckRefLeaf(child.Value, reference, idx + 1)
                : this.CheckRef(curr, child, reference, idx + 1);
        }

        private Diagnostic? CheckRefLeaf(RegoType? tpe, Ref reference, int idx)
        {
            var terms = reference.Terms;
            if (idx == terms.Count)
            {
                return null;
            }

            var head = terms[idx];
            var location = terms[0].Location;

            if (IsEmptyCollectionType(tpe))
            {
                // A constant key can never match a collection without members; iterating it just yields nothing.
                if (RegoText.IsScalar(head.Value))
                {
                    return RefErrInvalid(varRewriter(reference), location, idx, null, null, null);
                }

                if (head.Value is Var v)
                {
                    var exist = env.GetByValue(v);
                    if (exist is null)
                    {
                        env.Vars.PutOne(v, RegoTypes.A);
                    }
                    else if (RegoTypes.Keys(tpe) is { } emptyKeys && !Unifies(exist, emptyKeys))
                    {
                        return RefErrInvalid(varRewriter(reference), location, idx, exist, emptyKeys, null);
                    }
                }

                return null;
            }

            var keys = RegoTypes.Keys(tpe);
            if (keys is null)
            {
                return RefErrUnsupported(varRewriter(reference), location, idx - 1, tpe!);
            }

            switch (head.Value)
            {
                case Var:
                    if (env.GetByValue(head.Value) is { } exist)
                    {
                        if (!Unifies(exist, keys))
                        {
                            return RefErrInvalid(varRewriter(reference), location, idx, exist, keys, OneOfForType(tpe));
                        }
                    }
                    else
                    {
                        env.Vars.PutOne(head.Value, keys);
                    }

                    break;
                case Ref r:
                    if (env.GetByRef(r) is { } existRef && !Unifies(existRef, keys))
                    {
                        return RefErrInvalid(varRewriter(reference), location, idx, existRef, keys, OneOfForType(tpe));
                    }

                    break;
                case ArrayValue or ObjectValue or SetValue:
                    if (!Unify1(env, head, keys, false))
                    {
                        return RefErrInvalid(varRewriter(reference), location, idx, env.GetByValue(head.Value), keys, null);
                    }

                    break;
                default:
                    var child = RegoTypes.Select(tpe, head.Value);
                    if (child is null)
                    {
                        if (RegoTypes.UnwrapRecursive(tpe) is ArrayType { Dynamic: null } arr && head.Value is NumberValue n
                            && long.TryParse(RegoText.Format(n), out var index) && (index < 0 || index >= arr.Static.Count))
                        {
                            return RefErrIndexOutOfBounds(varRewriter(reference), location, idx, index, arr.Static.Count);
                        }

                        return RefErrInvalid(varRewriter(reference), location, idx, null, keys, OneOfForType(tpe));
                    }

                    return this.CheckRefLeaf(child, reference, idx + 1);
            }

            return this.CheckRefLeaf(RegoTypes.Values(tpe), reference, idx + 1);
        }
    }
}
