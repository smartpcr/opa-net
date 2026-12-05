// -----------------------------------------------------------------------
// <copyright file="Evaluator.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/eval.go and query.go at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

using System.Diagnostics;
using System.Runtime.ExceptionServices;
using NodaTime;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>
/// The top-down evaluator (OPA <c>topdown.Query</c> over <c>topdown/eval.go</c>): evaluates a compiled query against a
/// compiled policy, the base documents in an <see cref="IStore"/> and an optional input document. Instances are
/// immutable and thread-safe; each <see cref="Evaluate"/> call owns its bindings, caches and store read transaction.
/// </summary>
public sealed class Evaluator
{
    /// <summary>Default value of <see cref="MaxDepth"/>.</summary>
    public const int DefaultMaxDepth = 1_000;

    /// <summary>Code raised when <see cref="MaxDepth"/> is exceeded.</summary>
    public const string InternalErrorCode = "eval_internal_error";

    /// <summary>OPA's message for a cancelled query (<c>topdown/cancel.go</c>).</summary>
    internal const string CancelMessage = "caller cancelled query execution";

    // Continuation-passing evaluation recurses per expression and nested rule; a dedicated thread with a large stack
    // lets MaxDepth, not the default 1 MiB stack, bound how deeply policies may nest.
    private const int EvaluationStackBytes = 256 * 1024 * 1024;

    /// <summary>Initializes a new instance of the <see cref="Evaluator"/> class.</summary>
    /// <param name="policy">The compiled policy; must have compiled without errors.</param>
    /// <param name="builtins">The builtin implementations.</param>
    /// <param name="store">The base documents.</param>
    /// <param name="services">The clock, random and network seams; <see cref="BuiltinServices.Default"/> when null.</param>
    public Evaluator(CompileResult policy, BuiltinRegistry builtins, IStore store, BuiltinServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(builtins);
        ArgumentNullException.ThrowIfNull(store);
        if (!policy.Success)
        {
            throw new ArgumentException("The policy did not compile.", nameof(policy));
        }

        this.Policy = policy;
        this.Builtins = builtins;
        this.Store = store;
        this.Services = services ?? BuiltinServices.Default;
    }

    /// <summary>Gets the compiled policy.</summary>
    public CompileResult Policy { get; }

    /// <summary>Gets the builtin implementations.</summary>
    public BuiltinRegistry Builtins { get; }

    /// <summary>Gets the base-document store.</summary>
    public IStore Store { get; }

    /// <summary>Gets the engine services.</summary>
    public BuiltinServices Services { get; }

    /// <summary>
    /// Gets the maximum nesting of rule, function and comprehension evaluations; exceeding it raises
    /// <see cref="InternalErrorCode"/>.
    /// </summary>
    public int MaxDepth { get; init; } = DefaultMaxDepth;

    /// <summary>Evaluates <paramref name="query"/>.</summary>
    /// <param name="query">The query, compiled against <see cref="Policy"/> by <see cref="QueryCompiler"/>.</param>
    /// <param name="input">The input document; <see langword="null"/> leaves <c>input</c> undefined.</param>
    /// <param name="options">The evaluation options.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    /// <returns>The query solutions.</returns>
    /// <exception cref="RegoEvalException">Evaluation failed; <c>eval_cancel_error</c> on cancellation or timeout.</exception>
    public ResultSet Evaluate(QueryCompileResult query, RegoValue? input = null, EvalOptions? options = null,
                              CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!query.Success || query.Query is null)
        {
            throw new ArgumentException("The query did not compile.", nameof(query));
        }

        options ??= EvalOptions.Default;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (options.Timeout is { } timeout)
        {
            linked.CancelAfter(timeout);
        }

        ResultSet? result = null;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = this.Run(query, input, options, linked.Token);
                }
                catch (Exception ex)
                {
                    failure = ExceptionDispatchInfo.Capture(ex);
                }
            },
            EvaluationStackBytes)
        {
            IsBackground = true,
            Name = "OpaNet.Rego evaluation",
        };
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result!;
    }

    internal static RegoEvalException Cancelled(Exception? inner = null) =>
        new(RegoEvalException.CancelErrorCode, CancelMessage, null, inner);

    private ResultSet Run(QueryCompileResult query, RegoValue? input, EvalOptions options, CancellationToken token)
    {
        var stopwatch = Stopwatch.StartNew();
        if (token.IsCancellationRequested)
        {
            throw Cancelled();
        }

        var now = options.Now is { } fixedNow ? Instant.FromDateTimeOffset(fixedNow) : this.Services.Clock.GetCurrentInstant();
        IRandom random = options.Seed is { } seed ? new SeededRandom(seed) : this.Services.Random;
        var builtinContext = new BuiltinContext(this.Services, token, now, random);
        using var transaction = this.Store.BeginRead();
        var context = new EvalContext(this, transaction, input, options, builtinContext);
        try
        {
            var results = context.EvalQuery(query.Query!, query.RewrittenVars);
            if (token.IsCancellationRequested)
            {
                throw Cancelled();
            }

            stopwatch.Stop();
            var metrics = options.Metrics
                ? new EvalMetrics(stopwatch.Elapsed, context.RuleEvaluations, context.BuiltinCalls, context.CacheHits)
                : null;
            return new ResultSet(results, options.Trace == OpaNet.Rego.TraceLevel.Off ? null : [], metrics);
        }
        catch (OperationCanceledException ex)
        {
            throw Cancelled(ex);
        }
    }
}
