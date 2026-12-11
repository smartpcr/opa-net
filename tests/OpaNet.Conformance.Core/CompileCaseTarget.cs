// -----------------------------------------------------------------------
// <copyright file="CompileCaseTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/test/compilecases (the compile-case runner) at commit 7c0ba9d (v1.23.0),
// Apache-2.0.

namespace OpaNet.Conformance;

using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Syntax;

/// <summary>
/// Runs a vendored compile case (<see cref="ConformanceCase.Compile"/>) with its own settings (D-29 (d)): each module is
/// parsed as <c>test-&lt;i&gt;.rego</c> at the case's <c>rego_version</c>, then compiled through
/// <c>CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0)</c> with the case's <c>print_statements</c>. Every wanted
/// diagnostic must be reported (code, message, module, row, and col when non-zero), and nothing else when the case is
/// <c>exhaustive</c>. A <c>strict</c> case is <see cref="ConformanceOutcomeKind.Unsupported"/>: strict compilation is
/// not in the product API (PG-18).
/// </summary>
internal sealed class CompileCaseTarget : IConformanceTarget
{
    /// <summary>The error code of a compilation whose diagnostics do not match the case's <c>want_errors</c>.</summary>
    internal const string MismatchCode = "opanet_compile_case_mismatch";

    /// <summary>The reason a <c>strict: true</c> case is not run.</summary>
    internal const string StrictReason = "strict compilation is not in the product API (PG-18)";

    private static readonly CompilerPipeline PrintPipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(true);

    private static readonly CompilerPipeline NoPrintPipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(false);

    /// <inheritdoc/>
    public ConformanceActual Run(ConformanceCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        var compileCase = testCase.Compile
            ?? throw new ArgumentException($"{testCase.Id} is not a compile case.", nameof(testCase));
        if (compileCase.Strict)
        {
            return ConformanceActual.UnsupportedSetting(StrictReason);
        }

        if (Version(compileCase.RegoVersion) is not { } version)
        {
            return ConformanceActual.UnsupportedSetting($"rego_version {compileCase.RegoVersion} is not parsed by OpaNet (C-2)");
        }

        var errors = new List<Diagnostic>();
        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        for (var i = 0; i < compileCase.Modules.Count; i++)
        {
            var name = $"test-{i}.rego";
            var tree = Parser.Instance.Parse(SourceText.From(compileCase.Modules[i], name), new ParserOptions(version));
            var (module, diagnostics) = AstLowerer.Lower(tree);
            var moduleErrors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            errors.AddRange(moduleErrors);
            if (moduleErrors.Count == 0 && module is not null)
            {
                modules[name] = module;
            }
        }

        if (errors.Count == 0)
        {
            var pipeline = compileCase.PrintStatements ? PrintPipeline : NoPrintPipeline;
            errors.AddRange(pipeline.Compile(modules).Errors);
        }

        if (errors.Count == 0)
        {
            return ConformanceActual.Result([]);
        }

        var unmatched = errors.ToList();
        var missing = new List<string>();
        for (var i = 0; i < compileCase.WantErrors.Count; i++)
        {
            var want = compileCase.WantErrors[i];
            var index = unmatched.FindIndex(e => Matches(want, e));
            if (index < 0)
            {
                missing.Add($"want_errors[{i}] ({want.Code} at {want.Module}:{want.Row}:{want.Col})");
            }
            else
            {
                unmatched.RemoveAt(index);
            }
        }

        if (missing.Count == 0 && (!compileCase.Exhaustive || unmatched.Count == 0))
        {
            return ConformanceActual.Error(compileCase.WantErrors[0].Code, Text(errors));
        }

        var problems = new List<string>();
        if (missing.Count > 0)
        {
            problems.Add($"missing {string.Join(", ", missing)}");
        }

        if (compileCase.Exhaustive && unmatched.Count > 0)
        {
            problems.Add($"unexpected (exhaustive) {string.Join("; ", unmatched.Select(One))}");
        }

        return ConformanceActual.Error(MismatchCode, $"{MismatchCode}: {string.Join("; ", problems)}");
    }

    // Upstream's rego_version values; v0 is not a baseline OpaNet parses (RegoVersion has no V0, C-2).
    private static RegoVersion? Version(string? regoVersion) => regoVersion switch
    {
        null or "v1" => RegoVersion.V1,
        _ => null,
    };

    private static bool Matches(CompileCaseError want, Diagnostic actual) =>
        string.Equals(want.Code, actual.Code, StringComparison.Ordinal) &&
        string.Equals(want.Message, actual.Message, StringComparison.Ordinal) &&
        actual.Location is { } location &&
        string.Equals(want.Module, location.File, StringComparison.Ordinal) &&
        want.Row == location.Row &&
        (want.Col == 0 || want.Col == location.Col);

    private static string One(Diagnostic error) =>
        error.Location is { } l ? $"{l.File}:{l.Row}:{l.Col}: {error.Code}: {error.Message}" : $"{error.Code}: {error.Message}";

    private static string Text(IReadOnlyList<Diagnostic> errors) =>
        errors.Count == 1
            ? $"1 error occurred: {One(errors[0])}"
            : $"{errors.Count} errors occurred:\n" + string.Join('\n', errors.Select(One));
}

/// <summary>
/// The value of <see cref="ConformanceCorpus.Target"/>: a compile case (<see cref="ConformanceCase.Compile"/>) goes to
/// <see cref="CompileCaseTarget"/>, every other case to the unchanged <see cref="FacadeConformanceTarget"/> (D-29 (d)).
/// </summary>
internal sealed class RoutingConformanceTarget : IConformanceTarget
{
    /// <summary>Gets the target of every case that is not a compile case.</summary>
    internal FacadeConformanceTarget Facade { get; } = new();

    /// <summary>Gets the target of the compile cases.</summary>
    internal CompileCaseTarget Compile { get; } = new();

    /// <inheritdoc/>
    public ConformanceActual Run(ConformanceCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        return testCase.Compile is null ? this.Facade.Run(testCase) : this.Compile.Run(testCase);
    }
}
