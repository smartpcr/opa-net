// -----------------------------------------------------------------------
// <copyright file="IPrintSink.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>
/// Receives <c>print(...)</c> output (OPA's <c>print.Hook</c>). Without a sink, print calls succeed and print nothing.
/// </summary>
public interface IPrintSink
{
    /// <summary>Receives one printed line: the operands joined by single spaces.</summary>
    /// <param name="location">The location of the print call, if known.</param>
    /// <param name="message">The printed text.</param>
    void Print(Location? location, string message);
}
