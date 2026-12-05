// -----------------------------------------------------------------------
// <copyright file="SessionFaultException.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer;

/// <summary>
/// Thrown by a JSON-RPC handler that finds its session's state unusable, for example a corrupt <c>DocumentState</c>
/// (architecture.md 1.1.1, session fault). The request fails and <see cref="LanguageServerSession.Completion"/>
/// faults, so the host ends that session only. Any other exception fails just the one request.
/// </summary>
public sealed class SessionFaultException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="SessionFaultException"/> class.</summary>
    public SessionFaultException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SessionFaultException"/> class.</summary>
    /// <param name="message">What is wrong with the session.</param>
    public SessionFaultException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SessionFaultException"/> class.</summary>
    /// <param name="message">What is wrong with the session.</param>
    /// <param name="innerException">The failure that exposed it.</param>
    public SessionFaultException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
