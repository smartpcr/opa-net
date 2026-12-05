// -----------------------------------------------------------------------
// <copyright file="PreparedQuery.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using System.Diagnostics;
using System.Text.Json;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;

/// <summary>
/// A query compiled against a <see cref="RegoEngine"/> (architecture.md 3.4: query, policy, store, builtins).
/// Immutable and safe to share across threads; each <see cref="EvaluateAsync(RegoValue?, EvalOptions?, CancellationToken)"/>
/// call owns its evaluator state.
/// </summary>
public sealed class PreparedQuery
{
    private readonly QueryCompileResult compiled;
    private readonly Evaluator evaluator;

    internal PreparedQuery(string query, CompileResult policy, QueryCompileResult compiled, Evaluator evaluator)
    {
        this.Query = query;
        this.Policy = policy;
        this.compiled = compiled;
        this.evaluator = evaluator;
    }

    /// <summary>Gets the original query text.</summary>
    public string Query { get; }

    /// <summary>Gets the compiled policy set the query runs against.</summary>
    public CompileResult Policy { get; }

    /// <summary>Evaluates the query with a JSON input document.</summary>
    /// <param name="input">The input document; <see langword="null"/> leaves <c>input</c> undefined.</param>
    /// <param name="options">The evaluation options; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    /// <returns>The results.</returns>
    /// <exception cref="RegoEvalException">
    /// Evaluation failed, exactly as the evaluator raised it; cancellation and <see cref="EvalOptions.Timeout"/>
    /// surface as <c>eval_cancel_error</c>, never as <see cref="OperationCanceledException"/>.
    /// </exception>
    public Task<ResultSet> EvaluateAsync(JsonDocument? input = null, EvalOptions? options = null,
                                         CancellationToken cancellationToken = default) =>
        this.EvaluateAsync(input is null ? null : RegoValue.FromJson(input.RootElement), options, cancellationToken);

    /// <summary>Evaluates the query with an input value. Emits the <c>rego.eval</c> span and <c>opanet.eval.duration</c>.</summary>
    /// <param name="input">The input document; <see langword="null"/> leaves <c>input</c> undefined.</param>
    /// <param name="options">The evaluation options; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    /// <returns>The results.</returns>
    /// <exception cref="RegoEvalException">
    /// Evaluation failed, exactly as the evaluator raised it; cancellation and <see cref="EvalOptions.Timeout"/>
    /// surface as <c>eval_cancel_error</c>, never as <see cref="OperationCanceledException"/>.
    /// </exception>
    public Task<ResultSet> EvaluateAsync(RegoValue? input, EvalOptions? options = null,
                                         CancellationToken cancellationToken = default)
    {
        using var activity = FacadeInstruments.Source.StartActivity(RegoTelemetry.EvalActivityName);
        var start = Stopwatch.GetTimestamp();
        var outcome = "error";
        Exception? failure = null;
        try
        {
            var result = this.evaluator.Evaluate(this.compiled, input, options, cancellationToken);
            outcome = result.IsUndefined ? "undefined" : "ok";
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            failure = ex;
            outcome = ex is RegoEvalException { Code: RegoEvalException.CancelErrorCode } ? "cancelled" : "error";
            return Task.FromException<ResultSet>(ex);
        }
        finally
        {
            FacadeInstruments.Complete(activity, outcome, failure);
            FacadeInstruments.EvalDuration.Record(
                Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                new KeyValuePair<string, object?>(RegoTelemetry.OutcomeTag, outcome));
        }
    }
}
