// -----------------------------------------------------------------------
// <copyright file="FacadeConformanceTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/exported_test.go (testRun) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Conformance;

using System.Text.Json;
using NodaTime;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;

/// <summary>
/// The conformance target of Stage 4.6 (architecture.md S8): runs every case through the public facade exactly as a
/// library caller would. One <see cref="RegoEngine"/> is built per case at the <see cref="Baseline"/> V1 version (a
/// module importing <c>rego.v2</c> is lifted to V2 by the parser, S8 step 2), with the case's modules (<c>test-&lt;i&gt;.rego</c>) and <c>data</c>; the case query
/// is prepared and evaluated with <c>input</c> (or <c>input_term</c>). A case referencing a builtin outside
/// <see cref="Capabilities.Supported"/> is not run: the target returns
/// <see cref="ConformanceActual.UnsupportedBuiltin(string)"/> (reason <c>unsupported_builtin: &lt;name&gt;</c>), which
/// <see cref="ConformanceRunner"/> classifies as <see cref="ConformanceOutcomeKind.Unsupported"/>, not
/// <see cref="ConformanceOutcomeKind.Inconclusive"/>, so it does not fail the gate (architecture.md 2.3.1).
/// </summary>
public sealed class FacadeConformanceTarget : IConformanceTarget
{
    /// <summary>Error code reported when the engine throws something other than a <see cref="RegoException"/>.</summary>
    public const string UnhandledExceptionCode = "opanet_unhandled_exception";

    // C-43: the corpus never reads the real clock or random source.
    private static readonly BuiltinServices Services = new(new FixedClock(), new SeededRandom(1));

    // Guards the gate against a runaway case; a timeout surfaces as an eval_cancel_error failure, never a hang.
    private static readonly TimeSpan CaseTimeout = TimeSpan.FromSeconds(30);

    // The profile Build() resolves Capabilities.Supported to: the 1.23.0 builtins the facade's registry implements.
    private static readonly Lazy<Capabilities> LazySupported = new(() => new RegoEngineBuilder().Build().Capabilities);

    /// <summary>Gets the resolved <see cref="Capabilities.Supported"/> profile of the facade.</summary>
    public static Capabilities Supported => LazySupported.Value;

    /// <summary>
    /// Gets the engine baseline: V1, as upstream's case runner. S8 step 2's "V1 unless the module imports
    /// <c>rego.v2</c>" is per module: the parser lifts each module with <c>import rego.v2</c> to V2, so a sibling
    /// module without the import keeps V1 (corpus <c>logic_op/rego_v2_import: import is per module</c>).
    /// </summary>
    public const RegoVersion Baseline = RegoVersion.V1;

    /// <summary>Gets the first builtin (ordinal order) the case references that the facade does not support, if any.</summary>
    public static string? FirstUnsupportedBuiltin(ConformanceCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        return CaseBuiltins.Referenced([testCase]).FirstOrDefault(name => !Supported.ContainsBuiltin(name));
    }

    /// <inheritdoc/>
    public ConformanceActual Run(ConformanceCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        if (FirstUnsupportedBuiltin(testCase) is { } unsupported)
        {
            return ConformanceActual.UnsupportedBuiltin(unsupported);
        }

        try
        {
            var builder = new RegoEngineBuilder()
                .WithRegoVersion(Baseline)
                .WithBuiltinServices(Services);
            for (var i = 0; i < testCase.Modules.Count; i++)
            {
                builder.AddModule($"test-{i}.rego", testCase.Modules[i]);
            }

            if (testCase.Data is { } data)
            {
                using var document = JsonDocument.Parse(RegoJson.ToJsonString(data));
                builder.AddData(document);
            }

            var query = builder.Build().Prepare(testCase.Query);
            var input = testCase.InputTerm is { } term ? EvalInputTerm(term) : testCase.Input;
            var options = new EvalOptions { StrictBuiltinErrors = testCase.StrictError, Timeout = CaseTimeout };
            var result = query.EvaluateAsync(input, options).GetAwaiter().GetResult();
            return ConformanceActual.Result(result.Results.Select(r => (IReadOnlyDictionary<string, RegoValue>)r.Bindings));
        }
        catch (RegoCompileException ex)
        {
            return ConformanceActual.Error(ex.Code, ex.Message);
        }
        catch (RegoEvalException ex)
        {
            return ConformanceActual.Error(ex.Code, ex.ToString());
        }
        catch (Exception ex) when (ex is not RegoException)
        {
            // An engine crash fails the case instead of aborting the whole gate. The exception message is left out
            // so it can never satisfy a want_error substring by accident.
            var frame = ex.StackTrace?.Split('\n', 2)[0].Trim();
            return ConformanceActual.Error(UnhandledExceptionCode, $"{UnhandledExceptionCode}: {ex.GetType().FullName} {frame}");
        }
    }

    // Upstream parses input_term as a Rego term and passes its value as the input document; a term is its own value,
    // so evaluating `__input__ := <term>` on an empty engine yields the same document (sets included).
    private static RegoValue EvalInputTerm(string term)
    {
        var result = new RegoEngineBuilder()
            .WithRegoVersion(Baseline)
            .WithBuiltinServices(Services)
            .Build()
            .Prepare($"__input__ := {term}")
            .EvaluateAsync((RegoValue?)null)
            .GetAwaiter()
            .GetResult();
        return result.Results is [{ } row] && row.Bindings.TryGetValue("__input__", out var value)
            ? value
            : throw new RegoEvalException("eval_internal_error", $"input_term {term} did not evaluate", null);
    }

    private sealed class FixedClock : IClock
    {
        public Instant GetCurrentInstant() => Instant.FromUtc(2026, 1, 1, 0, 0);
    }
}
