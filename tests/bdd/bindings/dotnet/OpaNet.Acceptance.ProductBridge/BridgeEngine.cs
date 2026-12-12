// -----------------------------------------------------------------------
// <copyright file="BridgeEngine.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;
using TraceLevel = OpaNet.Rego.TraceLevel;

/// <summary><see cref="IProductEngine"/> over a <see cref="RegoEngine"/>: <c>engine.eval</c> and <c>engine.inspect</c>.</summary>
/// <remarks>
/// <para>
/// Limit: <see cref="EvaluateAsync"/> runs one evaluation of an engine at a time, so <c>builtinCalls</c> counts only
/// that evaluation's calls. The gate exists because <see cref="BuiltinCallCounters"/> holds a single counting window
/// per engine: two overlapping evaluations would both add to whichever window is open.
/// </para>
/// <para>
/// The product does not force that limit. It runs every evaluation's builtins on a pooled large-stack worker thread
/// (<c>Evaluator.StackWorker</c>). That worker no longer keeps the context it was created with: each work item runs
/// under the caller's captured <see cref="ExecutionContext"/>, so a caller's <see cref="AsyncLocal{T}"/> value reaches
/// that evaluation's builtins. A <see cref="ThreadStaticAttribute"/> window still does not.
/// Follow-up: make <see cref="BuiltinCallCounters"/> keep its window in an <see cref="AsyncLocal{T}"/> and drop the gate.
/// </para>
/// <para>
/// <c>engine.eval</c> is one blocking step, so it never observes the gate. Concurrent evaluation of one engine is
/// product behaviour under test (19-concurrency, 20-reliability): <c>engine.evalMany</c> must not be built on
/// <see cref="EvaluateAsync"/> and must call <c>PreparedQuery.EvaluateAsync</c> concurrently itself.
/// </para>
/// <para>
/// A caller cancelled while waiting at the gate still reaches the product, with its token already cancelled: the
/// <c>eval_cancel_error</c>, the <c>rego.eval</c> span and the <c>opanet.eval.duration</c> record are the product's,
/// never the harness's.
/// </para>
/// </remarks>
internal sealed class BridgeEngine : IProductEngine
{
    // Input is read as deep as the product's own JSON reader accepts it (EVA-012 nests 500 levels).
    internal static readonly JsonDocumentOptions InputOptions = new() { MaxDepth = RegoJson.DefaultMaxDepth };

    private readonly WeakReference<RegoEngine> weak;
    private readonly BuiltinCallCounters counters;
    private readonly SemaphoreSlim gate = new(1, 1);
    private RegoEngine? engine;
    private int running;

    public BridgeEngine(RegoEngine engine, BuiltinCallCounters counters, NodaTime.IClock servicesClock, HttpMessageHandler? servicesHttp)
    {
        this.engine = engine;
        this.weak = new WeakReference<RegoEngine>(engine);
        this.counters = counters;
        this.ServicesClock = servicesClock;
        this.ServicesHttp = servicesHttp;
        this.DefaultRegoVersion = engine.DefaultRegoVersion.ToString();
        this.Profile = [.. engine.Capabilities.Builtins.Select(b => b.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        this.RequiredBuiltins = [.. (engine.Policy.RequiredCapabilities?.Builtins ?? []).Order(StringComparer.Ordinal)];
        this.Stages = [.. engine.Policy.ExecutedStages];
    }

    public string DefaultRegoVersion { get; }

    public IReadOnlyList<string> Profile { get; }

    public IReadOnlyList<string> RequiredBuiltins { get; }

    public IReadOnlyList<string> Stages { get; }

    public int RunningEvaluations => Volatile.Read(ref this.running);

    public NodaTime.IClock ServicesClock { get; }

    public HttpMessageHandler? ServicesHttp { get; }

    public bool EngineAlive => this.weak.TryGetTarget(out _);

    public async Task<EvalOutcome> EvaluateAsync(EvalSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var engine = this.engine ?? throw new ObjectDisposedException(nameof(BridgeEngine));
        PreparedQuery query;
        try
        {
            query = engine.Prepare(spec.Query);
        }
        catch (RegoCompileException e)
        {
            var first = e.Errors[0];
            return Failed(new ProductError(first.Code, first.Message, first.Location?.File, first.Location?.Row, first.Location?.Col));
        }

        RegoValue? input = null;
        if (spec.InputJson is { } json)
        {
            try
            {
                using var document = JsonDocument.Parse(json, InputOptions);
                input = RegoValue.FromJson(document.RootElement);
            }
            catch (JsonException e)
            {
                return Failed(new ProductError("opanet_invalid_json", e.Message));
            }
        }

        var options = new EvalOptions
        {
            Trace = spec.Trace switch { "full" => TraceLevel.Full, "notes" => TraceLevel.Notes, _ => TraceLevel.Off },
            Timeout = spec.Timeout,
            Now = spec.Now,
            Seed = spec.Seed,
            StrictBuiltinErrors = spec.StrictBuiltinErrors,
            Metrics = spec.Metrics,
        };

        EvalOutcome? outcome = null;
        for (var i = 0; i < Math.Max(1, spec.Repeat); i++)
        {
            outcome = await this.EvaluateOnceAsync(query, input, options, cancellationToken).ConfigureAwait(false);
        }

        return outcome! with { Query = query.Query };
    }

    public void Dispose() => this.engine = null;

    public IProductQuery? Prepare(string query, out ProductError? error)
    {
        ArgumentNullException.ThrowIfNull(query);
        var engine = this.engine ?? throw new ObjectDisposedException(nameof(BridgeEngine));
        try
        {
            error = null;
            return new BridgeQuery(engine.Prepare(query), this);
        }
        catch (RegoCompileException e)
        {
            var first = e.Errors[0];
            error = new ProductError(first.Code, first.Message, first.Location?.File, first.Location?.Row, first.Location?.Col);
            return null;
        }
    }

    internal static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    internal void Entered() => Interlocked.Increment(ref this.running);

    internal void Exited() => Interlocked.Decrement(ref this.running);

    private static EvalOutcome Failed(ProductError error, double durationMs = 0, IReadOnlyDictionary<string, long>? calls = null) =>
        new([], error, null, null, calls is null ? new Dictionary<string, long>() : new Dictionary<string, long>(calls, StringComparer.Ordinal), durationMs);

    private static string ResultJson(Result result) => Json(w =>
    {
        w.WriteStartObject();
        w.WriteStartArray("expressions");
        foreach (var expression in result.Expressions)
        {
            expression.Value.WriteJson(w);
        }

        w.WriteEndArray();
        w.WriteStartObject("bindings");
        foreach (var (name, value) in result.Bindings.OrderBy(b => b.Key, StringComparer.Ordinal))
        {
            w.WritePropertyName(name);
            value.WriteJson(w);
        }

        w.WriteEndObject();
        w.WriteEndObject();
    });

    private static string TraceJson(IReadOnlyList<TraceEvent> trace) => Json(w =>
    {
        w.WriteStartArray();
        foreach (var e in trace)
        {
            w.WriteStartObject();
            w.WriteString("op", e.Op.ToString());
            w.WriteNumber("queryId", e.QueryId);
            w.WriteNumber("parentId", e.ParentId);
            w.WriteString("node", e.Node);
            w.WriteString("message", e.Message);
            if (e.Location is { } location)
            {
                w.WriteStartObject("location");
                w.WriteString("file", location.File);
                w.WriteNumber("row", location.Row);
                w.WriteNumber("col", location.Col);
                w.WriteEndObject();
            }
            else
            {
                w.WriteNull("location");
            }

            // Local names only: a frame holding a large collection (EVA-027's 100,000-element range) would otherwise be
            // written again in every one of up to 50,000 events, past the 2 GB a buffer can hold.
            w.WriteStartArray("locals");
            foreach (var name in e.Locals.Keys.Order(StringComparer.Ordinal))
            {
                w.WriteStringValue(name);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        w.WriteEndArray();
    });

    private static string MetricsJson(EvalMetrics metrics) => Json(w =>
    {
        w.WriteStartObject();
        w.WriteNumber("durationMs", metrics.Duration.TotalMilliseconds);
        w.WriteNumber("ruleEvaluations", metrics.RuleEvaluations);
        w.WriteNumber("builtinCalls", metrics.BuiltinCalls);
        w.WriteNumber("cacheHits", metrics.CacheHits);
        w.WriteEndObject();
    });

    private async Task<EvalOutcome> EvaluateOnceAsync(PreparedQuery query, RegoValue? input, EvalOptions options, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var entered = false;
        try
        {
            // One evaluation of this engine at a time, so builtinCalls counts only its own calls (see the remarks).
            await this.gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            entered = true;
        }
        catch (OperationCanceledException)
        {
            // Cancelled while waiting: the product still gets the call and raises its own eval_cancel_error. With the
            // token already cancelled it raises before any builtin runs, so the window held by the evaluation that
            // owns the gate is untouched and this one made no calls.
        }

        IReadOnlyDictionary<string, long> calls = entered ? this.counters.Begin() : new Dictionary<string, long>();
        Interlocked.Increment(ref this.running);
        try
        {
            var results = await query.EvaluateAsync(input, options, cancellationToken).ConfigureAwait(false);
            return new EvalOutcome(
                [.. results.Results.Select(ResultJson)],
                null,
                results.Trace is { } trace ? TraceJson(trace) : null,
                results.Metrics is { } metrics ? MetricsJson(metrics) : null,
                new Dictionary<string, long>(calls, StringComparer.Ordinal),
                Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        catch (RegoEvalException e)
        {
            // The calls made before a runtime error or cancellation still happened; keep them (catalog: builtinCalls).
            // Only RegoEvalException is caught, so error.type tells a case no other exception reached the caller.
            return Failed(
                new ProductError(e.Code, e.Message, e.Location?.File, e.Location?.Row, e.Location?.Col, Type: e.GetType().Name),
                Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                calls);
        }
        finally
        {
            Interlocked.Decrement(ref this.running);
            if (entered)
            {
                this.counters.End();
                this.gate.Release();
            }
        }
    }
}
