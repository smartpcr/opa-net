// -----------------------------------------------------------------------
// <copyright file="ConformanceCase.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using OpaNet.Rego.Runtime;

/// <summary>
/// One case of the vendored OPA 1.23.0 conformance corpus: one entry of a YAML file's <c>cases</c> list,
/// field for field (upstream <c>v1/test/cases/cases.go</c> <c>TestCase</c>). YAML values are loaded into
/// <see cref="RegoValue"/> so comparison uses OPA's value equality and total order (C-8).
/// </summary>
public sealed record ConformanceCase
{
    /// <summary>Corpus-relative path of the YAML file, e.g. <c>negation/test-not-body-rego-v2.yaml</c>.</summary>
    public required string File { get; init; }

    /// <summary>Zero-based position of the case in its file's <c>cases</c> list.</summary>
    public required int Index { get; init; }

    /// <summary>
    /// Stable case id <c>&lt;file&gt;#&lt;note&gt;</c>, also the test display name and the key used by
    /// <c>exclusions.json</c>. A note repeated within one file gets a <c> (n)</c> occurrence suffix from its
    /// second occurrence on, because upstream does not keep notes unique.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>YAML <c>note</c>.</summary>
    public required string Note { get; init; }

    /// <summary>YAML <c>query</c>.</summary>
    public required string Query { get; init; }

    /// <summary>YAML <c>modules</c> (Rego source texts, in file order).</summary>
    public IReadOnlyList<string> Modules { get; init; } = [];

    /// <summary>YAML <c>data</c>; <see langword="null"/> when absent or explicitly null.</summary>
    public RegoObject? Data { get; init; }

    /// <summary>YAML <c>input</c>; <see langword="null"/> when absent.</summary>
    public RegoValue? Input { get; init; }

    /// <summary>YAML <c>input_term</c>: Rego term text that takes precedence over <see cref="Input"/>.</summary>
    public string? InputTerm { get; init; }

    /// <summary>YAML <c>want_result</c>: expected binding rows; <see langword="null"/> when absent.</summary>
    public IReadOnlyList<RegoObject>? WantResult { get; init; }

    /// <summary>YAML <c>want_error_code</c>, e.g. <c>eval_type_error</c>.</summary>
    public string? WantErrorCode { get; init; }

    /// <summary>YAML <c>want_error</c>: expected error text.</summary>
    public string? WantError { get; init; }

    /// <summary>YAML <c>strict_error</c>.</summary>
    public bool StrictError { get; init; }

    /// <summary>YAML <c>sort_bindings</c>.</summary>
    public bool SortBindings { get; init; }

    /// <summary>YAML <c>ignore_generated_vars</c>: drop compiler-generated <c>__localq*</c> bindings before comparing.</summary>
    public bool IgnoreGeneratedVars { get; init; }

    /// <summary>YAML <c>skip</c>: upstream marks the case as not to be run.</summary>
    public bool Skip { get; init; }

    /// <summary>
    /// Gets the compile case this case was projected from (<see cref="CompileCase.ToConformanceCase"/>), whose settings
    /// and full <c>want_errors</c> <see cref="CompileCaseTarget"/> applies; <see langword="null"/> for a corpus case.
    /// </summary>
    internal CompileCase? Compile { get; init; }

    /// <inheritdoc/>
    public override string ToString() => this.Id;
}
