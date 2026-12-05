// -----------------------------------------------------------------------
// <copyright file="EvaluatorConformanceTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/test/cases (the topdown case runner, testRun) at commit 7c0ba9d (v1.23.0),
// Apache-2.0.

namespace OpaNet.Conformance;

using NodaTime;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>
/// Runs corpus cases straight through the compiler and <see cref="Evaluator"/> with the skeleton builtins
/// (<see cref="DefaultBuiltins.Registry"/>). Used by the Stage 4.2 v2 gate until the facade-backed target replaces
/// <see cref="NotReadyTarget"/> as <see cref="ConformanceCorpus.Target"/> (Stage 4.4).
/// </summary>
public sealed class EvaluatorConformanceTarget : IConformanceTarget
{
    // C-43: the corpus never reads the real clock or random source.
    private static readonly BuiltinServices Services = new(new FixedClock(), new SeededRandom(1));

    private static readonly CompilerPipeline Pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(true);

    /// <inheritdoc/>
    public ConformanceActual Run(ConformanceCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);

        // Upstream's case runner names the modules test-<i>.rego and parses them at the v1 baseline.
        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        for (var i = 0; i < testCase.Modules.Count; i++)
        {
            var name = $"test-{i}.rego";
            if (Parse(testCase.Modules[i], name) is not { } module)
            {
                return ConformanceActual.Error("rego_parse_error", $"{name}: rego_parse_error");
            }

            modules[name] = module;
        }

        var compiled = Pipeline.Compile(modules);
        if (!compiled.Success)
        {
            return ConformanceActual.Error(compiled.Errors[0].Code, ErrorText(compiled.Errors));
        }

        var query = Parse($"package __q\n\n__r if {{ {testCase.Query} }}\n", "query.rego");
        if (query is null)
        {
            return ConformanceActual.Error("rego_parse_error", "query: rego_parse_error");
        }

        var compiledQuery = new QueryCompiler(compiled).Compile(query.Rules.Single().Body);
        if (!compiledQuery.Success)
        {
            return ConformanceActual.Error(compiledQuery.Errors[0].Code, ErrorText(compiledQuery.Errors));
        }

        var evaluator = new Evaluator(compiled, DefaultBuiltins.Registry, new InMemoryStore(testCase.Data ?? RegoObject.Empty), Services);
        var options = new EvalOptions { StrictBuiltinErrors = testCase.StrictError };
        try
        {
            var input = testCase.InputTerm is { } term ? this.EvalInputTerm(term) : testCase.Input;
            var result = evaluator.Evaluate(compiledQuery, input, options);
            return ConformanceActual.Result(result.Results.Select(r => (IReadOnlyDictionary<string, RegoValue>)r.Bindings));
        }
        catch (RegoEvalException ex)
        {
            return ConformanceActual.Error(ex.Code, ex.ToString());
        }
    }

    private static Module? Parse(string text, string name)
    {
        var tree = Parser.Instance.Parse(SourceText.From(text, name), new ParserOptions(RegoVersion.V1));
        var (module, diagnostics) = AstLowerer.Lower(tree);
        return diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error) ? null : module;
    }

    private static string ErrorText(IReadOnlyList<Diagnostic> errors)
    {
        static string One(Diagnostic e) => e.Location is { } l ? $"{l.File}:{l.Row}: {e.Code}: {e.Message}" : $"{e.Code}: {e.Message}";
        return errors.Count == 1
            ? $"1 error occurred: {One(errors[0])}"
            : $"{errors.Count} errors occurred:\n" + string.Join('\n', errors.Select(One));
    }

    // input_term is Rego term text; its value is the input document.
    private RegoValue? EvalInputTerm(string term)
    {
        var actual = this.Run(new ConformanceCase
        {
            File = "input_term",
            Index = 0,
            Id = "input_term",
            Note = "input_term",
            Query = $"__input__ := {term}",
        });
        return actual.Kind == ConformanceActualKind.Result && actual.Rows.Count == 1
            ? actual.Rows[0]["__input__"]
            : throw new RegoEvalException("eval_internal_error", $"input_term {term} did not evaluate", null);
    }

    private sealed class FixedClock : IClock
    {
        public Instant GetCurrentInstant() => Instant.FromUtc(2026, 1, 1, 0, 0);
    }
}
