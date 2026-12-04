// -----------------------------------------------------------------------
// <copyright file="DiagnosticSeverity.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>Severity of a <see cref="Diagnostic"/> (tech-spec 7.0.1).</summary>
public enum DiagnosticSeverity
{
    /// <summary>The policy cannot be compiled or evaluated.</summary>
    Error,

    /// <summary>A problem that does not stop compilation.</summary>
    Warning,

    /// <summary>Informational message.</summary>
    Information,
}
