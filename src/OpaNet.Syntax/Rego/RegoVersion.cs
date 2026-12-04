// -----------------------------------------------------------------------
// <copyright file="RegoVersion.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>
/// The Rego language baseline a module is parsed and compiled at (architecture.md D1, tech-spec C-2).
/// There is deliberately no <c>V0</c>: requesting it is a configuration error, never a fallback.
/// <see cref="V2"/> is the default everywhere in this port.
/// </summary>
public enum RegoVersion
{
    /// <summary>Rego v1: <c>if</c>, <c>contains</c>, <c>in</c> and <c>every</c> are keywords; <c>and</c>/<c>or</c> are identifiers.</summary>
    V1 = 1,

    /// <summary>Rego v2: v1 plus the reserved <c>and</c>/<c>or</c> operators and v2 <c>not</c> semantics.</summary>
    V2 = 2,
}
