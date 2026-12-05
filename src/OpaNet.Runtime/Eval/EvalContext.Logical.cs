// -----------------------------------------------------------------------
// <copyright file="EvalContext.Logical.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/eval.go (evalNot, evalLogicalAnd, evalLogicalOr, evalLogicalOperand)
// at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

using OpaNet.Rego.Ast;

/// <content>
/// <c>not</c>, <c>and</c> and <c>or</c> (C-4). Each operand is a closed child query: it stops at its first solution
/// and its bindings are undone before the continuation runs, so the operators bind nothing outward and yield at most
/// one solution. <c>and</c> stops at the first undefined operand and <c>or</c> at the first defined one.
/// </content>
internal sealed partial class EvalContext
{
    // OPA evalNot: iter runs only when the negated body has no solution.
    private bool EvalNot(Dictionary<string, RegoValue> frame, Body body, Func<bool> k) =>
        !this.EvalLogicalOperand(frame, body) && k();

    // OPA evalLogicalAnd: lhs, then rhs, each a closed operand; iter runs once when both are defined.
    private bool EvalLogicalAnd(Dictionary<string, RegoValue> frame, LogicalAnd and, Func<bool> k) =>
        this.EvalLogicalOperand(frame, and.Lhs) && this.EvalLogicalOperand(frame, and.Rhs) && k();

    // OPA evalLogicalOr: rhs is not evaluated once lhs is defined; iter runs once when either is.
    private bool EvalLogicalOr(Dictionary<string, RegoValue> frame, LogicalOr or, Func<bool> k) =>
        (this.EvalLogicalOperand(frame, or.Lhs) || this.EvalLogicalOperand(frame, or.Rhs)) && k();

    // OPA evalLogicalOperand: the operand body as a traced child query that stops at its first solution.
    private bool EvalLogicalOperand(Dictionary<string, RegoValue> frame, Body body)
    {
        var defined = false;
        this.EvalTracedQuery(frame, body, kk => this.EvalBody(frame, body.Exprs, 0, kk), () => defined = true);
        return defined;
    }
}
