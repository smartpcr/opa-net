// -----------------------------------------------------------------------
// <copyright file="TraceEvent.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using OpaNet.Rego.Runtime;

/// <summary>Trace operation, as OPA's <c>topdown.Op</c>.</summary>
public enum TraceOp
{
    /// <summary>A rule or query body is entered.</summary>
    Enter,

    /// <summary>A rule or query body produced a solution.</summary>
    Exit,

    /// <summary>An expression is evaluated.</summary>
    Eval,

    /// <summary>Evaluation backtracks into an expression for another solution.</summary>
    Redo,

    /// <summary>An expression failed.</summary>
    Fail,

    /// <summary>A <c>trace(...)</c> note.</summary>
    Note,

    /// <summary>Two terms are unified.</summary>
    Unify,

    /// <summary>The rule index selected candidate rules.</summary>
    Index,
}

/// <summary>One trace event (architecture.md 3.4).</summary>
/// <param name="Op">The operation.</param>
/// <param name="QueryId">The id of the query (body) the event belongs to.</param>
/// <param name="ParentId">The id of the enclosing query.</param>
/// <param name="Node">The rule or expression, printed as Rego.</param>
/// <param name="Location">The node location, if any.</param>
/// <param name="Locals">The bindings visible at this event; empty, never <see langword="null"/>.</param>
/// <param name="Message">The note text; set for <see cref="TraceOp.Note"/> only.</param>
public readonly record struct TraceEvent(
    TraceOp Op,
    int QueryId,
    int ParentId,
    string Node,
    Location? Location,
    IReadOnlyDictionary<string, RegoValue> Locals,
    string? Message);
