// -----------------------------------------------------------------------
// <copyright file="RegoCompileException.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using System.Globalization;

/// <summary>
/// Raised when modules or a query fail to parse or compile. <see cref="RegoException.Code"/> is the code of the
/// first error; the message is formatted as OPA's <c>ast.Errors.Error()</c>.
/// </summary>
public sealed class RegoCompileException : RegoException
{
    /// <summary>Initializes a new instance of the <see cref="RegoCompileException"/> class.</summary>
    /// <param name="errors">The diagnostics; must contain at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="errors"/> is empty.</exception>
    public RegoCompileException(IReadOnlyList<Diagnostic> errors)
        : this(Snapshot(errors))
    {
    }

    private RegoCompileException(Diagnostic[] errors)
        : base(errors[0].Code, FormatMessage(errors))
    {
        this.Errors = errors;
    }

    /// <summary>Gets the diagnostics, in the order they were reported.</summary>
    public IReadOnlyList<Diagnostic> Errors { get; }

    private static Diagnostic[] Snapshot(IReadOnlyList<Diagnostic> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
        {
            throw new ArgumentException("At least one diagnostic is required.", nameof(errors));
        }

        var copy = new Diagnostic[errors.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = errors[i] ?? throw new ArgumentException("Diagnostics must not be null.", nameof(errors));
        }

        return copy;
    }

    private static string FormatMessage(Diagnostic[] errors) =>
        errors.Length == 1
            ? "1 error occurred: " + errors[0]
            : errors.Length.ToString(CultureInfo.InvariantCulture) + " errors occurred:\n" +
              string.Join("\n", errors.Select(e => e.ToString()));
}
