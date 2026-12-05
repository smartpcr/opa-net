// -----------------------------------------------------------------------
// <copyright file="RegoBundleException.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

/// <summary>
/// Raised when a bundle is malformed: an invalid <c>.manifest</c>, unreadable data, data or a package outside the
/// manifest roots, or an unsafe file path. Module syntax errors raise <see cref="RegoCompileException"/> instead.
/// </summary>
public sealed class RegoBundleException : RegoException
{
    /// <summary>The catalog code of this exception.</summary>
    public const string InvalidBundleCode = "opanet_invalid_bundle";

    /// <summary>Initializes a new instance of the <see cref="RegoBundleException"/> class.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="inner">The exception that caused this one, if any.</param>
    public RegoBundleException(string message, Exception? inner = null)
        : base(InvalidBundleCode, message, inner)
    {
    }
}
