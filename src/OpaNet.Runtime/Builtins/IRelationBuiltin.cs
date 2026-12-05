// -----------------------------------------------------------------------
// <copyright file="IRelationBuiltin.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>
/// A builtin with any number of results per call (OPA builtins that call <c>iter</c> repeatedly, e.g. <c>walk</c>);
/// the evaluator unifies each result with the output operand in turn.
/// </summary>
internal interface IRelationBuiltin : IBuiltinImplementation
{
    /// <summary>Returns every result for <paramref name="args"/>.</summary>
    IEnumerable<RegoValue> Enumerate(BuiltinContext context, RegoValue[] args);
}
