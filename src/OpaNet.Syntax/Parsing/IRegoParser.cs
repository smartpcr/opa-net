// -----------------------------------------------------------------------
// <copyright file="IRegoParser.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>Parses Rego source into a lossless <see cref="SyntaxTree"/> (tech-spec 7.0.3).</summary>
public interface IRegoParser
{
    /// <summary>Parses <paramref name="text"/>. Never throws for any input; errors are on <see cref="SyntaxTree.Diagnostics"/>.</summary>
    /// <param name="text">The module source.</param>
    /// <param name="options">The parse options.</param>
    /// <returns>A tree that prints back to <paramref name="text"/> byte for byte.</returns>
    SyntaxTree Parse(SourceText text, ParserOptions options);
}
