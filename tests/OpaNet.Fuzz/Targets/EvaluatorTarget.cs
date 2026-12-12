// -----------------------------------------------------------------------
// <copyright file="EvaluatorTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Text.Json;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;

/// <summary>
/// FUZ-003: builds an engine over a generated module, prepares <c>data.fuzz</c> and evaluates it against the seeded
/// input twice, with <see cref="TraceLevel.Off"/> and <see cref="TraceLevel.Full"/>. Each evaluation returns a result or
/// throws one of the documented <see cref="RegoEvalException"/> codes, and both agree unless either was cancelled.
/// </summary>
public sealed class EvaluatorTarget : IFuzzTarget
{
    /// <summary>The comment line that carries the JSON input inside the module text, so the input stays valid Rego.</summary>
    public const string InputMarker = "# input: ";

    private static readonly HashSet<string> AllowedCodes =
    [
        RegoEvalException.ConflictErrorCode, RegoEvalException.TypeErrorCode,
        RegoEvalException.BuiltinErrorCode, RegoEvalException.CancelErrorCode,
    ];

    private static readonly EvalOptions Options = new()
    {
        Seed = 42,
        Now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        Timeout = TimeSpan.FromSeconds(2),
    };

    /// <inheritdoc/>
    public string Name => "evaluator";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration) =>
        RegoProgramGenerator.Generate(random) + InputMarker + RegoProgramGenerator.GenerateInput(random) + "\n";

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        PreparedQuery query;
        try
        {
            query = new RegoEngineBuilder().AddModule("fuzz.rego", input).Build().Prepare($"data.{RegoProgramGenerator.Package}");
        }
        catch (RegoCompileException ex)
        {
            return FuzzResult.Error(ex.Code);
        }

        var value = ReadInput(input);
        var off = Evaluate(query, value, Options, cancellationToken);
        var full = Evaluate(query, value, Options with { Trace = TraceLevel.Full }, cancellationToken);
        if (off.Code == RegoEvalException.CancelErrorCode || full.Code == RegoEvalException.CancelErrorCode)
        {
            // A timeout can end either evaluation alone, so the two are not comparable.
            return FuzzResult.Error(RegoEvalException.CancelErrorCode);
        }

        if (off.Text != full.Text)
        {
            throw new FuzzInvariantException($"Trace = Off gave {off.Text} but Trace = Full gave {full.Text}");
        }

        if (full.TraceEvents > EvalOptions.DefaultMaxTraceEvents)
        {
            throw new FuzzInvariantException($"the full trace holds {full.TraceEvents} events");
        }

        return off.Code is null ? FuzzResult.Ok : FuzzResult.Error(off.Code);
    }

    private static RegoValue? ReadInput(string input)
    {
        var at = input.LastIndexOf(InputMarker, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        var start = at + InputMarker.Length;
        var end = input.IndexOf('\n', start);
        try
        {
            return RegoJson.Parse(end < 0 ? input[start..] : input[start..end]);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static (string Text, string? Code, int TraceEvents) Evaluate(
        PreparedQuery query, RegoValue? input, EvalOptions options, CancellationToken cancellationToken)
    {
        try
        {
            var results = query.EvaluateAsync(input, options, cancellationToken).GetAwaiter().GetResult();
            var text = string.Join("|", results.Results.SelectMany(r => r.Expressions).Select(e => RegoJson.ToJsonString(e.Value)));
            return (text, null, results.Trace?.Count ?? 0);
        }
        catch (RegoEvalException ex) when (AllowedCodes.Contains(ex.Code))
        {
            return ($"error:{ex.Code}", ex.Code, 0);
        }
    }
}
