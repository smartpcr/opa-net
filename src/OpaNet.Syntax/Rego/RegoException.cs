// -----------------------------------------------------------------------
// <copyright file="RegoException.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>
/// Base class of every exception the engine raises for a policy, compile or evaluation error. It lives in
/// <c>OpaNet.Syntax</c> so the parser, compiler, runtime and facade can all raise it without an upward
/// reference (tech-spec 7.0.0, C-27).
/// </summary>
public abstract class RegoException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="RegoException"/> class.</summary>
    /// <param name="code">Catalog code from tech-spec 7.1, e.g. <c>rego_parse_error</c>.</param>
    /// <param name="message">The exception message.</param>
    /// <param name="inner">The exception that caused this one, if any.</param>
    protected RegoException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        this.Code = code;
    }

    /// <summary>Gets the catalog code from tech-spec 7.1.</summary>
    public string Code { get; }
}
