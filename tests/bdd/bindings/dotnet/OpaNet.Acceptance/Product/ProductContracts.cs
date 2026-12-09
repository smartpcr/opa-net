// -----------------------------------------------------------------------
// <copyright file="ProductContracts.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Product;

using OpaNet.Acceptance.Support;

/// <summary>
/// What the drivers ask of the product, implemented by <c>OpaNet.Acceptance.ProductBridge</c> inside
/// <see cref="ProductLoadContext"/>. Only harness-owned types cross this boundary: product values travel as JSON text
/// and product diagnostics as <see cref="ProductError"/>.
/// </summary>
public interface IProductHost
{
    /// <summary>Parses and lowers a module (<c>Parser</c>, <c>AstLowerer</c>, <c>AstJsonWriter</c>).</summary>
    ParseOutcome Parse(ParseSpec spec);

    /// <summary>Formats a module (<c>Formatter</c>).</summary>
    FormatOutcome Format(FormatSpec spec);

    /// <summary>Compiles modules through <c>CompilerPipeline</c>, without building an engine.</summary>
    CompileOutcome Compile(CompileSpec spec);
}

/// <summary>A module by file name.</summary>
/// <param name="Path">The module's file name, as diagnostics report it.</param>
/// <param name="Text">The Rego source.</param>
public sealed record ModuleSource(string Path, string Text);

/// <summary>A <c>syntax.parse</c> request.</summary>
/// <param name="Source">The module.</param>
/// <param name="RegoVersion">The baseline Rego version, 1 or 2.</param>
/// <param name="IncludeLocations">Whether the AST JSON carries node locations.</param>
/// <param name="IncludeComments">Whether the AST JSON carries the module's comments.</param>
public sealed record ParseSpec(ModuleSource Source, int RegoVersion, bool IncludeLocations, bool IncludeComments);

/// <summary>The outcome of a parse.</summary>
/// <param name="Errors">Parse and lowering errors.</param>
/// <param name="AstJson">The AST as <c>opa parse --format json</c> writes it, or <see langword="null"/> on errors.</param>
/// <param name="RoundTripEqual">Whether printing the lossless tree gives back the input.</param>
/// <param name="ErrorNodeCount">The error nodes in the lossless tree.</param>
public sealed record ParseOutcome(IReadOnlyList<ProductError> Errors, string? AstJson, bool RoundTripEqual, int ErrorNodeCount);

/// <summary>A <c>syntax.format</c> request.</summary>
/// <param name="Source">The module.</param>
/// <param name="RegoVersion">The baseline Rego version, 1 or 2.</param>
/// <param name="StartLine">The first 1-based line of a range format, or <see langword="null"/> for the whole module.</param>
/// <param name="EndLine">The last 1-based line of a range format.</param>
public sealed record FormatSpec(ModuleSource Source, int RegoVersion, int? StartLine = null, int? EndLine = null);

/// <summary>The outcome of a format.</summary>
/// <param name="Formatted">The formatted text; the input when it does not parse.</param>
/// <param name="Idempotent">Whether formatting <paramref name="Formatted"/> again gives it back.</param>
/// <param name="Errors">The parse errors that kept the input unformatted.</param>
public sealed record FormatOutcome(string Formatted, bool Idempotent, IReadOnlyList<ProductError> Errors);

/// <summary>A <c>compile.check</c> request.</summary>
/// <param name="Modules">The modules.</param>
/// <param name="RegoVersion">The baseline Rego version, 1 or 2.</param>
/// <param name="Capabilities">
/// <c>supported</c>, <c>v1.23.0</c>, or the JSON text of a capabilities file; <see langword="null"/> for <c>supported</c>.
/// </param>
/// <param name="Schemas">Schema JSON by reference (<c>input</c>, <c>user</c>, <c>schema.kube.pod</c>).</param>
/// <param name="PrintStatements">Whether <c>print</c> calls are kept.</param>
/// <param name="StopAfter">A stage to stop after, or <see langword="null"/>.</param>
/// <param name="Query">A query to compile against the modules, or <see langword="null"/>.</param>
public sealed record CompileSpec(
    IReadOnlyList<ModuleSource> Modules,
    int RegoVersion,
    string? Capabilities,
    IReadOnlyList<KeyValuePair<string, string>> Schemas,
    bool PrintStatements,
    string? StopAfter,
    string? Query);

/// <summary>The outcome of a compilation.</summary>
/// <param name="Errors">Parse, schema and compile errors, sorted as upstream sorts them.</param>
/// <param name="RequiredBuiltins">The builtins the modules call (<c>BuildRequiredCapabilities</c>).</param>
/// <param name="Stages">The compiler stages that ran, in order.</param>
public sealed record CompileOutcome(IReadOnlyList<ProductError> Errors, IReadOnlyList<string> RequiredBuiltins, IReadOnlyList<string> Stages);
