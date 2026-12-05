// -----------------------------------------------------------------------
// <copyright file="IBuiltinImplementation.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>
/// The implementation of one builtin. The declaration (argument and result types) lives in
/// <c>Capabilities</c>; the evaluator looks implementations up by <see cref="Name"/>.
/// </summary>
public interface IBuiltinImplementation
{
    /// <summary>Gets the OPA builtin name, e.g. <c>sprintf</c> or <c>crypto.sha256</c>.</summary>
    string Name { get; }

    /// <summary>Invokes the builtin.</summary>
    /// <param name="context">The calling evaluation's context.</param>
    /// <param name="args">The operand values (the output operand is not included).</param>
    /// <returns>The result, or <see langword="null"/> when the call is undefined.</returns>
    /// <exception cref="BuiltinException">The builtin failed; the evaluator raises <c>eval_builtin_error</c>.</exception>
    RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args);
}

/// <summary>
/// Thrown by a builtin to report an error. The evaluator converts it to a <see cref="RegoEvalException"/> with
/// <see cref="Code"/> (normally <c>eval_builtin_error</c>; <c>eval_type_error</c> for operand type errors).
/// </summary>
public class BuiltinException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="BuiltinException"/> class.</summary>
    /// <param name="message">OPA's message, verbatim.</param>
    /// <param name="code">The <c>eval_*</c> code.</param>
    public BuiltinException(string message, string code = RegoEvalException.BuiltinErrorCode)
        : this(message, code, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="BuiltinException"/> class.</summary>
    /// <param name="message">OPA's message, verbatim.</param>
    /// <param name="code">The <c>eval_*</c> code.</param>
    /// <param name="inner">The exception that caused this one.</param>
    public BuiltinException(string message, string code, Exception? inner) // additive
        : base(message, inner)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        this.Code = code;
    }

    /// <summary>Gets the <c>eval_*</c> code the evaluator reports.</summary>
    public string Code { get; }
}
