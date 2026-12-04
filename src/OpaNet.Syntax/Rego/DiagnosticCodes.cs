// -----------------------------------------------------------------------
// <copyright file="DiagnosticCodes.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>
/// OPA's parse and compile error codes carried by <see cref="Diagnostic.Code"/> (tech-spec 7.1, C-9).
/// The values equal OPA's codes byte for byte.
/// </summary>
public static class DiagnosticCodes // additive
{
    /// <summary>Raised by the parser (and lexer).</summary>
    public const string ParseError = "rego_parse_error";

    /// <summary>Raised by compiler stages.</summary>
    public const string CompileError = "rego_compile_error";

    /// <summary>Raised by the type checker.</summary>
    public const string TypeError = "rego_type_error";

    /// <summary>Raised by the safety check.</summary>
    public const string UnsafeVarError = "rego_unsafe_var_error";

    /// <summary>Raised by the recursion check.</summary>
    public const string RecursionError = "rego_recursion_error";
}
