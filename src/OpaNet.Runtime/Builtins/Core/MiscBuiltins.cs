// -----------------------------------------------------------------------
// <copyright file="MiscBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/template_string.go and print.go at commit 7c0ba9d (v1.23.0),
// Apache-2.0.

namespace OpaNet.Rego.Runtime;

/// <summary><c>internal.template_string</c>, the compiled form of <c>$"..."</c> template strings.</summary>
internal static class MiscBuiltins
{
    public static void Register(IBuiltinRegistryBuilder builder)
    {
        builder.Add(new FuncBuiltin("internal.template_string", TemplateString));
    }

    // Each embedded expression arrives as the set of its values (a comprehension); the compiler guarantees at most one.
    private static RegoValue TemplateString(BuiltinContext context, ReadOnlySpan<RegoValue> args)
    {
        var parts = Operands.Array(args[0], 1);
        string? result = null;
        CrossProduct(context, parts, new string[parts.Count], 0, buf =>
        {
            if (result is not null)
            {
                throw new RegoEvalException(
                    RegoEvalException.ConflictErrorCode, "template-strings must not produce multiple outputs", context.CallSite);
            }

            result = string.Concat(buf);
        });
        return new RegoString(result ?? string.Empty);
    }

    // print.go builtinPrintCrossProductOperands: strings verbatim, other scalars as their term text, a set once per
    // element ("<undefined>" when empty); any other operand halts evaluation with an internal error.
    internal static void CrossProduct(BuiltinContext context, RegoArray operands, string[] buf, int i, Action<string[]> emit)
    {
        if (i >= operands.Count)
        {
            emit(buf);
            return;
        }

        switch (operands[i])
        {
            case RegoString s:
                buf[i] = s.Value;
                CrossProduct(context, operands, buf, i + 1, emit);
                return;
            case RegoNumber or RegoBoolean or RegoNull:
                buf[i] = StringBuiltins.TermString(operands[i]);
                CrossProduct(context, operands, buf, i + 1, emit);
                return;
            case RegoSet { Count: 0 }:
                buf[i] = "<undefined>";
                CrossProduct(context, operands, buf, i + 1, emit);
                return;
            case RegoSet set:
                foreach (var item in set)
                {
                    buf[i] = item is RegoString text ? text.Value : StringBuiltins.TermString(item);
                    CrossProduct(context, operands, buf, i + 1, emit);
                }

                return;
            default:
                throw new RegoEvalException(
                    "eval_internal_error", "illegal argument type: " + Operands.TypeName(operands[i]), context.CallSite);
        }
    }
}
