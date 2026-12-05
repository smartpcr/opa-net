// -----------------------------------------------------------------------
// <copyright file="RegoEvalException.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>
/// An evaluation error (architecture.md 3.4), mirroring OPA's <c>topdown.Error</c>: <see cref="RegoException.Code"/>
/// is an <c>eval_*</c> code from tech-spec 7.1 and <see cref="Exception.Message"/> is OPA's message verbatim, without
/// the code or location prefix (see <see cref="ToString"/> for that form).
/// </summary>
public sealed class RegoEvalException : RegoException
{
    /// <summary>OPA's code for multiple outputs from a complete rule, function or object key.</summary>
    public const string ConflictErrorCode = "eval_conflict_error"; // additive

    /// <summary>OPA's code for evaluation-time type errors.</summary>
    public const string TypeErrorCode = "eval_type_error"; // additive

    /// <summary>OPA's code for builtin errors.</summary>
    public const string BuiltinErrorCode = "eval_builtin_error"; // additive

    /// <summary>OPA's code for cancelled or timed-out evaluations.</summary>
    public const string CancelErrorCode = "eval_cancel_error"; // additive

    /// <summary>Initializes a new instance of the <see cref="RegoEvalException"/> class.</summary>
    /// <param name="code">An <c>eval_*</c> code from tech-spec 7.1.</param>
    /// <param name="message">OPA's message, verbatim.</param>
    /// <param name="location">The location of the failing node, if known.</param>
    /// <param name="inner">The exception that caused this one, if any.</param>
    public RegoEvalException(string code, string message, Location? location, Exception? inner = null)
        : base(code, message, inner)
    {
        this.Location = location;
    }

    /// <summary>Gets the location of the failing node, if known.</summary>
    public Location? Location { get; }

    /// <summary>Converts the error to the diagnostic shared by the CLI, HTTP and LSP surfaces.</summary>
    public Diagnostic ToDiagnostic() => Diagnostic.Error(this.Code, this.Message, this.Location); // additive

    /// <summary>Formats the error as OPA's <c>topdown.Error.Error()</c>: <c>location: code: message</c>.</summary>
    public override string ToString() => this.ToDiagnostic().ToString();
}
