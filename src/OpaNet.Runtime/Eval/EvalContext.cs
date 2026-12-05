// -----------------------------------------------------------------------
// <copyright file="EvalContext.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/eval.go (eval, evalExpr, biunify, evalTerm) at commit 7c0ba9d (v1.23.0),
// Apache-2.0.

namespace OpaNet.Rego.Runtime;

using System.Collections.Immutable;
using OpaNet.Rego.Ast;

/// <summary>
/// One evaluation (OPA <c>eval</c>): continuation-passing evaluation of bodies, unification and term values. Every
/// evaluation function takes a continuation and returns <see langword="true"/> to stop the search; bindings made
/// before a continuation runs are undone before the function returns.
/// </summary>
internal sealed partial class EvalContext
{
    private static readonly Location NoLocation = new(string.Empty, 0, 0, 0, string.Empty);
    private static readonly Term TrueTerm = new(new BooleanValue(true));

    private readonly Evaluator evaluator;
    private readonly IStoreTransaction transaction;
    private readonly EvalOptions options;
    private readonly BuiltinContext builtinContext;
    private readonly CancellationToken token;
    private readonly ITracer tracer;
    private readonly bool traceFull;
    private readonly List<(Dictionary<string, RegoValue> Frame, string Name)> trail = [];
    private RegoValue? input;
    private ImmutableList<(ImmutableArray<string> Path, RegoValue Value)> dataOverrides = [];
    private ImmutableDictionary<string, Mock> mocks = ImmutableDictionary<string, Mock>.Empty;
    private EvalCache cache = new();
    private readonly Dictionary<Expr, RegoValue> captured = new(ReferenceEqualityComparer.Instance);
    private bool captureMustBeTruthy;
    private int depth;

    public EvalContext(Evaluator evaluator, IStoreTransaction transaction, RegoValue? input, EvalOptions options,
                       BuiltinContext builtinContext, ITracer? tracer = null)
    {
        this.evaluator = evaluator;
        this.transaction = transaction;
        this.input = input;
        this.options = options;
        this.builtinContext = builtinContext;
        this.token = builtinContext.CancellationToken;
        this.tracer = tracer ?? NullTracer.Instance;
        this.traceFull = options.Trace == OpaNet.Rego.TraceLevel.Full;
    }

    public long RuleEvaluations { get; private set; }

    public long BuiltinCalls { get; private set; }

    public long CacheHits { get; private set; }

    public IReadOnlyList<Result> EvalQuery(Body query, IReadOnlyDictionary<string, string> rewrittenVars)
    {
        var frame = new Dictionary<string, RegoValue>(StringComparer.Ordinal);
        var results = new List<Result>();
        // OPA rego.go rewriteQueryToCaptureValue: a bare term, or a call to a non-void function given exactly its
        // declared inputs, reports its value. With several expressions or iteration, a false value fails the query.
        foreach (var expr in query.Exprs.Where(e => !e.Generated && !e.Negated && (e.Terms is Term || this.CapturesCallValue(e))))
        {
            this.captured[expr] = RegoBoolean.True;
        }

        this.captureMustBeTruthy = query.Exprs.Count > 1 || this.HasIteration(query);

        this.EvalTracedQuery(frame, query, kk => this.EvalBody(frame, query.Exprs, 0, kk), () =>
        {
            results.Add(this.CaptureResult(frame, query, rewrittenVars));
            return false;
        });
        return results;
    }

    internal static RegoEvalException Conflict(Location? location, string message) =>
        new(RegoEvalException.ConflictErrorCode, message, location);

    internal static RegoEvalException Internal(Location? location, string message) =>
        new(Evaluator.InternalErrorCode, message, location);

    private static bool IsFalse(RegoValue value) => value is RegoBoolean { Value: false };

    private bool Capture(Expr expr, RegoValue value, Func<bool> k)
    {
        if (this.captureMustBeTruthy && IsFalse(value))
        {
            return false;
        }

        this.captured[expr] = value;
        return k();
    }

    // OPA skips eq/assign and captures only when types.Arity(operator) == len(operands) and the result is not void.
    private bool CapturesCallValue(Expr expr)
    {
        if (expr.Terms is not CallTerms call || RefName(call.Terms[0]) is not { } name || name is "eq" or "assign")
        {
            return false;
        }

        var operands = call.Terms.Count - 1;
        if (this.FunctionNode(name) is { } node)
        {
            return node.Values[0].Head.Args.Count == operands;
        }

        return this.evaluator.Policy.Context.Capabilities.Catalog.TryGet(name, out var builtin)
            && builtin.Decl.Result is not null && builtin.Decl.Args.Count == operands;
    }

    // OPA rego.go iteration: a ref with a var operand, or a relation builtin, outside comprehensions.
    private bool HasIteration(object node) => node switch
    {
        Body body => body.Exprs.Any(this.HasIteration),
        Expr expr => this.HasIteration(expr.Terms) || expr.With.Any(w => this.HasIteration(w.Target) || this.HasIteration(w.Value)),
        CallTerms call => this.IsRelation(call.Terms[0]) || call.Terms.Any(this.HasIteration),
        SomeDecl some => some.Symbols.Any(this.HasIteration),
        Every every => (every.Key is { } key && this.HasIteration(key)) || this.HasIteration(every.Value)
            || this.HasIteration(every.Domain) || this.HasIteration(every.Body),
        Not not => this.HasIteration(not.Body),
        LogicalAnd and => this.HasIteration(and.Lhs) || this.HasIteration(and.Rhs),
        LogicalOr or => this.HasIteration(or.Lhs) || this.HasIteration(or.Rhs),
        Term term => this.HasIteration(term.Value),
        Ref r => r.Terms.Skip(1).Any(t => t.Value is Var) || r.Terms.Any(this.HasIteration),
        Call c => this.IsRelation(c.Terms[0]) || c.Terms.Any(this.HasIteration),
        ArrayValue a => a.Elements.Any(this.HasIteration),
        SetValue s => s.Elements.Any(this.HasIteration),
        ObjectValue o => o.Items.Any(i => this.HasIteration(i.Key) || this.HasIteration(i.Value)),
        _ => false,
    };

    private bool IsRelation(Term op) =>
        RefName(op) is { } name && this.evaluator.Policy.Context.Capabilities.Catalog.TryGet(name, out var builtin) && builtin.Relation;

    private Result CaptureResult(Dictionary<string, RegoValue> frame, Body query, IReadOnlyDictionary<string, string> rewritten)
    {
        var expressions = new List<ExprValue>();
        foreach (var expr in query.Exprs)
        {
            if (expr.Generated)
            {
                continue;
            }

            var value = this.captured.GetValueOrDefault(expr) ?? RegoBoolean.True;
            expressions.Add(new ExprValue(value, expr.Location?.Text ?? string.Empty, expr.Location ?? NoLocation));
        }

        var bindings = new SortedDictionary<string, RegoValue>(StringComparer.Ordinal);
        foreach (var (name, value) in frame)
        {
            if (rewritten.TryGetValue(name, out var original))
            {
                bindings[original] = value;
            }
            else if (!name.StartsWith("__", StringComparison.Ordinal) && !name.StartsWith(Var.WildcardPrefix, StringComparison.Ordinal))
            {
                bindings[name] = value;
            }
        }

        return new Result(expressions, bindings);
    }

    private bool Bind(Dictionary<string, RegoValue> frame, string name, RegoValue value, Func<bool> k)
    {
        var mark = this.trail.Count;
        frame[name] = value;
        this.trail.Add((frame, name));
        var stop = k();
        this.Undo(mark);
        return stop;
    }

    private void Undo(int mark)
    {
        for (var i = this.trail.Count - 1; i >= mark; i--)
        {
            var (frame, name) = this.trail[i];
            frame.Remove(name);
        }

        this.trail.RemoveRange(mark, this.trail.Count - mark);
    }

    private bool EvalBody(Dictionary<string, RegoValue> frame, IReadOnlyList<Expr> exprs, int index, Func<bool> k) =>
        index == exprs.Count ? k() : this.EvalExpr(frame, exprs[index], () => this.EvalBody(frame, exprs, index + 1, k));

    private bool EvalExpr(Dictionary<string, RegoValue> frame, Expr expr, Func<bool> k)
    {
        this.CheckCancelled();
        if (this.Tracing)
        {
            return this.EvalExprTraced(frame, expr, k);
        }

        this.currentExpr = expr;
        this.currentFrame = frame;
        return expr.With.Count > 0 ? this.EvalWith(frame, expr, k) : this.EvalExprNoWith(frame, expr, k);
    }

    // Observed at every expression, rule entry, enumeration step and builtin call, so builtin-free scans also stop.
    private void CheckCancelled()
    {
        if (this.token.IsCancellationRequested)
        {
            throw Evaluator.Cancelled();
        }
    }

    private bool EvalExprNoWith(Dictionary<string, RegoValue> frame, Expr expr, Func<bool> k)
    {
        if (expr.Negated)
        {
            return this.EvalNot(frame, this.Complement(expr), k);
        }

        return this.EvalExprPositive(frame, expr, k);
    }

    private bool EvalExprPositive(Dictionary<string, RegoValue> frame, Expr expr, Func<bool> k) => expr.Terms switch
    {
        Term term when this.captured.ContainsKey(expr) => this.EvalTerm(frame, term, v => this.Capture(expr, v, k)),
        Term term => this.EvalTerm(frame, term, v => !IsFalse(v) && k()),
        CallTerms call when this.captured.ContainsKey(expr) =>
            this.EvalCallValue(frame, call.Terms, expr.Location, v => this.Capture(expr, v, k)),
        CallTerms call => this.EvalCall(frame, call.Terms, expr.Location, k),
        SomeDecl some => this.EvalSome(frame, some.Symbols, 0, expr.Location, k),
        Every every => this.EvalEvery(frame, every, k),
        Not not => this.EvalNot(frame, not.Body, k),
        LogicalAnd and => this.EvalLogicalAnd(frame, and, k),
        LogicalOr or => this.EvalLogicalOr(frame, or, k),
        _ => throw Internal(expr.Location, $"unsupported expression {expr.Terms.GetType().Name}"),
    };

    // A leftover `some` declaration only introduces names; `some x in xs` the compiler did not rewrite is a call.
    private bool EvalSome(Dictionary<string, RegoValue> frame, IReadOnlyList<Term> symbols, int index, Location? location, Func<bool> k)
    {
        if (index == symbols.Count)
        {
            return k();
        }

        Func<bool> next = () => this.EvalSome(frame, symbols, index + 1, location, k);
        return symbols[index].Value is Call call ? this.EvalCall(frame, call.Terms, location, next) : next();
    }

    private RegoValue? EvalFirst(Dictionary<string, RegoValue> frame, Term term)
    {
        RegoValue? first = null;
        this.EvalTerm(frame, term, v =>
        {
            first = v;
            return true;
        });
        return first;
    }

    // parser.go parseNumber keeps a leading-dot literal such as `.5` or `-.5` verbatim (big.Float accepts it); JSON
    // numbers need the zero.
    private static string JsonNumberLiteral(string text) => text switch
    {
        ['.', ..] => "0" + text,
        ['-', '.', ..] => "-0" + text[1..],
        _ => text,
    };

    /// <summary>Enumerates the values of <paramref name="term"/>, binding the unbound variables of its refs.</summary>
    private bool EvalTerm(Dictionary<string, RegoValue> frame, Term term, Func<RegoValue, bool> k)
    {
        switch (term.Value)
        {
            case NullValue:
                return k(RegoNull.Instance);
            case BooleanValue b:
                return k(RegoBoolean.Of(b.Value));
            case NumberValue n:
                return k(RegoNumber.Parse(JsonNumberLiteral(n.Text)));
            case StringValue s:
                return k(new RegoString(s.Value));
            case Var v:
                if (frame.TryGetValue(v.Name, out var bound))
                {
                    return k(bound);
                }

                return v.Name switch
                {
                    "input" => this.input is { } inputValue && k(inputValue),
                    "data" => this.EvalData(frame, this.DataRoot, [], [term], 1, k),
                    _ => throw Internal(term.Location, $"var {v.Name} is unbound"),
                };
            case Ref r:
                return this.EvalRef(frame, r, k);
            case ArrayValue a:
                return this.EvalTerms(frame, a.Elements, 0, new RegoValue[a.Elements.Count], vs => k(new RegoArray(vs)));
            case SetValue s:
                return this.EvalTerms(frame, s.Elements, 0, new RegoValue[s.Elements.Count], vs => k(new RegoSet(vs)));
            case ObjectValue o:
                var flat = o.Items.SelectMany(i => new[] { i.Key, i.Value }).ToArray();
                return this.EvalTerms(frame, flat, 0, new RegoValue[flat.Length], vs =>
                {
                    var entries = new List<KeyValuePair<RegoValue, RegoValue>>(o.Items.Count);
                    for (var i = 0; i < vs.Length; i += 2)
                    {
                        entries.Add(new(vs[i], vs[i + 1]));
                    }

                    return k(new RegoObject(entries));
                });
            case Call call:
                return this.EvalCallValue(frame, call.Terms, term.Location, k);
            case ArrayComprehension or SetComprehension or ObjectComprehension:
                return this.EvalComprehension(frame, term, k);
            default:
                throw Internal(term.Location, $"unsupported term {term.Value.TypeName}");
        }
    }

    private bool EvalTerms(Dictionary<string, RegoValue> frame, IReadOnlyList<Term> terms, int index, RegoValue[] buffer,
                           Func<RegoValue[], bool> k)
    {
        if (index == terms.Count)
        {
            return k((RegoValue[])buffer.Clone());
        }

        return this.EvalTerm(frame, terms[index], v =>
        {
            buffer[index] = v;
            return this.EvalTerms(frame, terms, index + 1, buffer, k);
        });
    }

    /// <summary>Whether <paramref name="term"/> has a value under the current bindings (its refs may enumerate).</summary>
    private static bool IsEvaluable(Dictionary<string, RegoValue> frame, Term term) => term.Value switch
    {
        Var v => frame.ContainsKey(v.Name) || v.Name is "input" or "data",
        Ref r => IsEvaluable(frame, r.Terms[0]),
        ArrayValue a => a.Elements.All(e => IsEvaluable(frame, e)),
        SetValue s => s.Elements.All(e => IsEvaluable(frame, e)),
        ObjectValue o => o.Items.All(i => IsEvaluable(frame, i.Key) && IsEvaluable(frame, i.Value)),
        Call c => c.Terms.Skip(1).All(e => IsEvaluable(frame, e)),
        _ => true,
    };

    /// <summary>OPA <c>biunify</c>: unifies two terms.</summary>
    private bool Unify(Dictionary<string, RegoValue> frame, Term a, Term b, Func<bool> k)
    {
        this.TraceUnify(frame, a, b);
        return this.UnifyPending(frame, ImmutableList.Create((a, b)), k);
    }

    // Structural pairs are flattened into pending (lhs, rhs) pairs. A pair whose sides are both unbound (an alias such
    // as `x = y` inside `[x, y] = [y, 1]`) is postponed until another pair binds one of its variables; bindings made
    // through the trail are undone on backtracking, so postponement is reversible.
    private bool UnifyPending(Dictionary<string, RegoValue> frame, ImmutableList<(Term A, Term B)> pending, Func<bool> k)
    {
        if (pending.IsEmpty)
        {
            return k();
        }

        for (var i = 0; i < pending.Count; i++)
        {
            var (a, b) = pending[i];
            var rest = pending.RemoveAt(i);
            if (IsEvaluable(frame, a))
            {
                return this.EvalTerm(frame, a, va => this.UnifyValue(frame, b, va, () => this.UnifyPending(frame, rest, k)));
            }

            if (IsEvaluable(frame, b))
            {
                return this.EvalTerm(frame, b, vb => this.UnifyValue(frame, a, vb, () => this.UnifyPending(frame, rest, k)));
            }

            if (a.Value is ArrayValue aa && b.Value is ArrayValue ba)
            {
                return aa.Elements.Count == ba.Elements.Count
                    && this.UnifyPending(frame, rest.AddRange(aa.Elements.Zip(ba.Elements)), k);
            }

            if (a.Value is ObjectValue ao && b.Value is ObjectValue bo)
            {
                return this.PairObjects(frame, ao.Items, bo.Items) is { } pairs && this.UnifyPending(frame, rest.AddRange(pairs), k);
            }
        }

        var (x, y) = pending[0];
        throw Internal(x.Location, $"cannot unify {x.Value.TypeName} with {y.Value.TypeName}: both sides are unbound");
    }

    // OPA biunifyObjects: object keys are ground, so pair the values of equal keys; null when the key sets differ.
    private List<(Term, Term)>? PairObjects(Dictionary<string, RegoValue> frame, IReadOnlyList<ObjectItem> a, IReadOnlyList<ObjectItem> b)
    {
        if (a.Count != b.Count)
        {
            return null;
        }

        var right = new Dictionary<RegoValue, Term>();
        foreach (var item in b)
        {
            if (this.EvalFirst(frame, item.Key) is not { } key)
            {
                return null;
            }

            right[key] = item.Value;
        }

        var pairs = new List<(Term, Term)>(a.Count);
        foreach (var item in a)
        {
            if (this.EvalFirst(frame, item.Key) is not { } key || !right.TryGetValue(key, out var value))
            {
                return null;
            }

            pairs.Add((item.Value, value));
        }

        return pairs;
    }

    /// <summary>Unifies the pattern <paramref name="pattern"/> with the ground <paramref name="value"/>.</summary>
    private bool UnifyValue(Dictionary<string, RegoValue> frame, Term pattern, RegoValue value, Func<bool> k)
    {
        switch (pattern.Value)
        {
            case Var v when !IsEvaluable(frame, pattern):
                return this.Bind(frame, v.Name, value, k);
            case ArrayValue a when !IsEvaluable(frame, pattern):
                return value is RegoArray array && array.Count == a.Elements.Count
                    && this.UnifyValues(frame, a.Elements, array.Items, 0, k);
            case ObjectValue o when !IsEvaluable(frame, pattern):
                return value is RegoObject obj && obj.Count == o.Items.Count && this.UnifyItems(frame, o.Items, obj, 0, k);
            default:
                return this.EvalTerm(frame, pattern, pv => pv == value && k());
        }
    }

    private bool UnifyValues(Dictionary<string, RegoValue> frame, IReadOnlyList<Term> patterns, IReadOnlyList<RegoValue> values,
                             int index, Func<bool> k) =>
        index == patterns.Count
            ? k()
            : this.UnifyValue(frame, patterns[index], values[index], () => this.UnifyValues(frame, patterns, values, index + 1, k));

    private bool UnifyItems(Dictionary<string, RegoValue> frame, IReadOnlyList<ObjectItem> items, RegoObject obj, int index, Func<bool> k)
    {
        if (index == items.Count)
        {
            return k();
        }

        return this.EvalTerm(frame, items[index].Key, key =>
            obj.TryGetValue(key, out var value)
            && this.UnifyValue(frame, items[index].Value, value, () => this.UnifyItems(frame, items, obj, index + 1, k)));
    }

    private sealed class EvalCache
    {
        public Dictionary<Compiler.Pipeline.RuleTreeNode, RegoValue?> Documents { get; } = new(ReferenceEqualityComparer.Instance);

        public Dictionary<(Term Term, RegoValue Context), Dictionary<RegoValue, RegoValue>> Comprehensions { get; } = [];
    }

    private sealed record Mock(RegoValue? Value, string? Function);
}
