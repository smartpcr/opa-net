// -----------------------------------------------------------------------
// <copyright file="CompilerTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Syntax;

/// <summary>
/// FUZ-002: compiles each generated module with <c>CompilerPipeline.StopAfter("CheckTypes")</c> and with
/// <see cref="RegoEngineBuilder.Build"/>. Each compiles or fails only with OPA's parse and compile codes.
/// </summary>
public sealed class CompilerTarget : IFuzzTarget
{
    private static readonly HashSet<string> AllowedCodes =
    [
        DiagnosticCodes.ParseError, DiagnosticCodes.CompileError, DiagnosticCodes.TypeError,
        DiagnosticCodes.UnsafeVarError, DiagnosticCodes.RecursionError,
    ];

    private static readonly CompilerPipeline Pipeline =
        CompilerPipeline.CreateDefault(RegoEngineBuilder.SupportedCapabilities()).StopAfter("CheckTypes");

    /// <inheritdoc/>
    public string Name => "compiler";

    /// <inheritdoc/>
    public TimeSpan Watchdog => TimeSpan.FromSeconds(10);

    /// <inheritdoc/>
    public string Generate(Random random, int iteration) => RegoProgramGenerator.Generate(random);

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        // Odd-length inputs compile as v1, even-length as v2, so both versions are covered without doubling the cost.
        var version = input.Length % 2 == 1 ? RegoVersion.V1 : RegoVersion.V2;
        var (module, lowered) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(input, "fuzz.rego"), new ParserOptions(version)));
        IReadOnlyList<Diagnostic> errors = module is null
            ? [.. lowered.Where(d => d.Severity == DiagnosticSeverity.Error)]
            : Pipeline.Compile(new Dictionary<string, Module> { ["fuzz.rego"] = module }).Errors;
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            new RegoEngineBuilder().WithRegoVersion(version).AddModule("fuzz.rego", input).Build();
        }
        catch (RegoCompileException ex)
        {
            errors = [.. errors, .. ex.Errors];
        }

        var unexpected = errors.FirstOrDefault(d => !AllowedCodes.Contains(d.Code));
        if (unexpected is not null)
        {
            throw new FuzzInvariantException($"unexpected compile error code: {unexpected}");
        }

        return errors.Count == 0 ? FuzzResult.Ok : FuzzResult.Error(errors[0].Code);
    }
}
