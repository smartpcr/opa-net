// -----------------------------------------------------------------------
// <copyright file="EvalContext.Trace.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/eval.go (Run, traceEnter, traceExit, traceEval, traceFail, traceRedo,
// traceIndex, traceUnify, traceEvent, evalStepTrace) and v1/topdown/trace.go at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

using System.Text;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <content>
/// Trace emission. Every nested query (the top-level query, a rule body, a <c>not</c> or <c>and</c>/<c>or</c> operand,
/// a comprehension or <c>every</c> body) gets a fresh query id whose parent is the enclosing query, as OPA's child
/// <c>eval</c>s do. Structural events are raised only at <see cref="TraceLevel.Full"/>; notes at any level but
/// <see cref="TraceLevel.Off"/>. Nothing is built once the tracer is disabled (e.g. its cap was reached).
/// </content>
internal sealed partial class EvalContext
{
    private static readonly IReadOnlyDictionary<string, RegoValue> NoLocals = new Dictionary<string, RegoValue>();

    private readonly Dictionary<object, string> nodeText = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expr, Body> complements = new(ReferenceEqualityComparer.Instance);
    private int queryId;
    private int parentId;
    private int lastQueryId;
    private Location? lastLocation;
    private Expr? currentExpr;
    private Dictionary<string, RegoValue>? currentFrame;

    private bool Tracing => this.traceFull && this.tracer.Enabled;

    /// <summary>Records a <c>trace(...)</c> note against the current query (the builtin's note sink).</summary>
    /// <param name="message">The note.</param>
    /// <param name="location">The call site.</param>
    public void TraceNote(string message, Location? location)
    {
        if (!this.tracer.Enabled)
        {
            return;
        }

        location ??= this.lastLocation;
        var node = this.currentExpr is { } expr ? this.NodeText(expr) : string.Empty;
        this.tracer.Trace(new TraceEvent(TraceOp.Note, this.queryId, this.parentId, node, location, Snapshot(this.currentFrame), message));
    }

    // OPA traceEvent: a node without a location reuses the last location seen (traceLastLocation).
    private void Trace(TraceOp op, object node, Dictionary<string, RegoValue>? frame, string? message = null)
    {
        if (!this.Tracing)
        {
            return;
        }

        var location = NodeLocation(node);
        if (location is null)
        {
            location = this.lastLocation;
        }
        else
        {
            this.lastLocation = location;
        }

        this.tracer.Trace(new TraceEvent(op, this.queryId, this.parentId, this.NodeText(node), location, Snapshot(frame), message));
    }

    // The bindings visible at the event (tech-spec 7.0.4), copied because the frame keeps changing.
    private static IReadOnlyDictionary<string, RegoValue> Snapshot(Dictionary<string, RegoValue>? frame) =>
        frame is null || frame.Count == 0 ? NoLocals : new Dictionary<string, RegoValue>(frame, StringComparer.Ordinal);

    /// <summary>
    /// OPA <c>child.traceEnter(node); child.eval(... traceExit(node); iter(); traceRedo(node))</c>: runs
    /// <paramref name="search"/> as a child query. The continuation <paramref name="k"/> runs in the enclosing query.
    /// Query ids, the current expression and frame are kept whenever the tracer is enabled, so notes carry the same
    /// identity and bindings at <see cref="TraceLevel.Notes"/> as at <see cref="TraceLevel.Full"/>; only the
    /// structural events are filtered by level.
    /// </summary>
    private bool EvalTracedQuery(Dictionary<string, RegoValue> frame, object node, Func<Func<bool>, bool> search, Func<bool> k)
    {
        if (!this.tracer.Enabled)
        {
            return search(k);
        }

        var outer = this.Scope;
        this.Scope = (++this.lastQueryId, this.queryId, this.currentExpr, frame);
        try
        {
            this.Trace(TraceOp.Enter, node, frame);
            return search(() =>
            {
                this.Trace(TraceOp.Exit, node, frame);
                var saved = this.Scope;
                this.Scope = outer;
                bool stop;
                try
                {
                    stop = k();
                }
                finally
                {
                    this.Scope = saved;
                }

                if (!stop)
                {
                    this.Trace(TraceOp.Redo, node, frame);
                }

                return stop;
            });
        }
        finally
        {
            this.Scope = outer;
        }
    }

    private (int QueryId, int ParentId, Expr? Expr, Dictionary<string, RegoValue>? Frame) Scope
    {
        get => (this.queryId, this.parentId, this.currentExpr, this.currentFrame);
        set => (this.queryId, this.parentId, this.currentExpr, this.currentFrame) = value;
    }

    /// <summary>OPA <c>evalStepTrace</c>: Eval, then Redo after each solution, or Fail when there is none.</summary>
    private bool EvalExprTraced(Dictionary<string, RegoValue> frame, Expr expr, Func<bool> k)
    {
        this.currentExpr = expr;
        this.currentFrame = frame;
        this.Trace(TraceOp.Eval, expr, frame);
        var defined = false;
        Func<bool> next = () =>
        {
            defined = true;
            var stop = k();
            if (!stop)
            {
                this.Trace(TraceOp.Redo, expr, frame);
            }

            return stop;
        };
        var result = expr.With.Count > 0 ? this.EvalWith(frame, expr, next) : this.EvalExprNoWith(frame, expr, next);
        if (!defined)
        {
            this.Trace(TraceOp.Fail, expr, frame);
        }

        return result;
    }

    // OPA traceIndex: "(matched N rules[, early exit])" against the expression that referenced the rules.
    private void TraceIndex(IReadOnlyList<Rule> rules, bool earlyExit)
    {
        if (!this.Tracing || rules.Count == 0)
        {
            return;
        }

        var message = new StringBuilder(rules.Count == 1 ? "(matched 1 rule" : $"(matched {rules.Count} rules");
        if (earlyExit)
        {
            message.Append(", early exit");
        }

        message.Append(')');
        this.Trace(TraceOp.Index, this.currentExpr ?? (object)rules[0], null, message.ToString());
    }

    // OPA traceUnify: the node is the equality a = b, which has no location of its own.
    private void TraceUnify(Dictionary<string, RegoValue> frame, Term a, Term b)
    {
        if (this.Tracing)
        {
            this.Trace(TraceOp.Unify, $"{RegoText.Format(a)} = {RegoText.Format(b)}", frame);
        }
    }

    // The body `{ e }` evaluated by a v1 negated expression `not e` (OPA evalNotTrace ComplementNoWith).
    private Body Complement(Expr expr)
    {
        if (!this.complements.TryGetValue(expr, out var body))
        {
            body = new Body([new Expr { Index = 0, Generated = expr.Generated, Terms = expr.Terms, Location = expr.Location }]);
            this.complements[expr] = body;
        }

        return body;
    }

    private static Location? NodeLocation(object node) => node switch
    {
        Body body => body.Exprs.Count > 0 ? body.Exprs[0].Location : null,
        AstNode ast => ast.Location,
        _ => null,
    };

    private string NodeText(object node)
    {
        if (node is string text)
        {
            return text;
        }

        if (!this.nodeText.TryGetValue(node, out var printed))
        {
            printed = node switch
            {
                Expr expr => RegoText.FormatExpr(expr),
                Body body => string.Join("; ", body.Exprs.Select(RegoText.FormatExpr)),
                Rule rule => FormatRule(rule),
                _ => node.ToString() ?? string.Empty,
            };
            this.nodeText[node] = printed;
        }

        return printed;
    }

    // The rule head as Rego: `default p := v`, `f(x) := v`, `s contains x`, `p := v`.
    private static string FormatRule(Rule rule)
    {
        var head = rule.Head;
        var sb = new StringBuilder(rule.Default ? "default " : string.Empty);
        sb.Append(RegoText.Format(head.Reference));
        if (head.Args.Count > 0)
        {
            sb.Append('(').Append(string.Join(", ", head.Args.Select(RegoText.Format))).Append(')');
        }

        if (head.Kind == RuleKind.MultiValue)
        {
            sb.Append(" contains ").Append(RegoText.Format(head.Key!));
        }
        else if (head.Value is { } value)
        {
            if (head.Key is { } key)
            {
                sb.Append('[').Append(RegoText.Format(key)).Append(']');
            }

            sb.Append(" := ").Append(RegoText.Format(value));
        }

        return sb.ToString();
    }
}
