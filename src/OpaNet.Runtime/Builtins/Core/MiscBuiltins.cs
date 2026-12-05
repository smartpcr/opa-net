// -----------------------------------------------------------------------
// <copyright file="MiscBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/template_string.go, print.go, walk.go and trace.go (builtinTrace) at
// commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

/// <summary><c>internal.template_string</c>, <c>print</c>/<c>internal.print</c>, <c>trace</c> and <c>walk</c>.</summary>
internal static class MiscBuiltins
{
    public static void Register(IBuiltinRegistryBuilder builder)
    {
        builder.Add(new FuncBuiltin("internal.template_string", TemplateString));
        builder.Add(new FuncBuiltin("internal.print", (c, a) => Print(c, a[0])));

        // The compiler rewrites print(x, y) to internal.print([{x}, {y}]) (or erases it); a direct call prints each
        // operand as that rewrite would.
        builder.Add(new FuncBuiltin("print", (c, a) => Print(c, new RegoArray(a.ToArray().Select(v => (RegoValue)new RegoSet([v]))))));
        builder.Add(new FuncBuiltin("trace", Trace));
        builder.Add(new WalkBuiltin());
    }

    // print.go builtinPrint: without a hook the call is defined and prints nothing; otherwise one line per combination.
    private static RegoValue Print(BuiltinContext context, RegoValue operand)
    {
        if (context.PrintSink is not { } sink)
        {
            return RegoBoolean.True;
        }

        var parts = Operands.Array(operand, 1);
        CrossProduct(context, parts, new string[parts.Count], 0, buf => sink.Print(context.CallSite, string.Join(' ', buf)));
        return RegoBoolean.True;
    }

    // trace.go builtinTrace: a Note event when tracing is on; always true.
    private static RegoValue Trace(BuiltinContext context, ReadOnlySpan<RegoValue> args)
    {
        var message = Operands.String(args[0], 1);
        context.NoteSink?.Invoke(message, context.CallSite);
        return RegoBoolean.True;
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

    // walk.go: every [path, value] pair of the operand in pre-order; object keys and set elements in sorted order, a
    // set element's path segment being the element itself. Unifying each pair with the output does OPA's filtering.
    private sealed class WalkBuiltin : IRelationBuiltin
    {
        public string Name => "walk";

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args) =>
            throw new NotSupportedException("walk has many results; the evaluator calls Enumerate");

        private static readonly Comparer<RegoValue> Order = Comparer<RegoValue>.Create(RegoValue.Compare);

        // Lazy, like walk.go's iter: each pair is yielded before the next node is visited, so a consumer that stops
        // early never builds the rest. Live state is one child enumerator per level of the current path.
        public IEnumerable<RegoValue> Enumerate(BuiltinContext context, RegoValue[] args)
        {
            var path = new List<RegoValue>();
            var stack = new Stack<IEnumerator<(RegoValue Key, RegoValue Value)>>();
            try
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                yield return Pair(path, args[0]);
                stack.Push(Children(args[0]).GetEnumerator());
                while (stack.Count > 0)
                {
                    var children = stack.Peek();
                    if (!children.MoveNext())
                    {
                        stack.Pop().Dispose();
                        if (path.Count > 0)
                        {
                            path.RemoveAt(path.Count - 1);
                        }

                        continue;
                    }

                    context.CancellationToken.ThrowIfCancellationRequested();
                    var (key, child) = children.Current;
                    path.Add(key);
                    yield return Pair(path, child);
                    stack.Push(Children(child).GetEnumerator());
                }
            }
            finally
            {
                while (stack.Count > 0)
                {
                    stack.Pop().Dispose();
                }
            }
        }

        private static RegoValue Pair(List<RegoValue> path, RegoValue value) =>
            new RegoArray(System.Collections.Immutable.ImmutableArray.Create<RegoValue>(new RegoArray(path), value));

        private static IEnumerable<(RegoValue Key, RegoValue Value)> Children(RegoValue value) => value switch
        {
            RegoArray a => a.Items.Select((v, i) => ((RegoValue)RegoNumber.FromInt64(i), v)),
            RegoObject o => o.Select(e => (e.Key, e.Value)).OrderBy(e => e.Key, Order),
            RegoSet s => s.Order(Order).Select(v => (v, v)),
            _ => [],
        };
    }
}
