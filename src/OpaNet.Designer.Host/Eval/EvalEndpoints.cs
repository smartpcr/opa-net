// -----------------------------------------------------------------------
// <copyright file="EvalEndpoints.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Eval;

using System.Buffers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpaNet.Rego.Runtime;

/// <summary>
/// <c>POST /api/v1/eval</c> for the run panel (architecture.md 4.5, sequence S6): compiles the workspace's saved
/// <c>.rego</c> files plus the request's unsaved <c>modules</c> through the facade with the designer capabilities
/// profile, prepares <c>query</c> and evaluates it under a <see cref="TimeProvider"/> deadline.
/// </summary>
/// <remarks>
/// Outcomes (tech-spec 7.1): <c>200 { results, bindings?, trace?, traceTruncated?, metrics, durationMs }</c>;
/// <c>200 { results: [], error, durationMs }</c> for evaluation-time policy errors; <c>422 { errors }</c> for parse and
/// compile errors, including designer slots (<c>__slot_n__</c> is an unsafe variable); <c>408 eval_cancel_error</c> on
/// timeout; <c>400 opanet_invalid_request</c> / <c>opanet_invalid_rego_version</c> / <c>opanet_invalid_path</c>;
/// <c>404 opanet_workspace_not_found</c> when <c>workspaceId</c> names no existing workspace;
/// <c>413 opanet_body_too_large</c>; <c>503 opanet_eval_disabled</c> while <see cref="DesignerOptions.EvalEnabled"/> is off. <c>results[i]</c> is the value of solution <c>i</c>'s expression, or the array of
/// its expression values when the query has several; <c>bindings[i]</c> holds the query variables of solution
/// <c>i</c> and is present only when the query binds variables.
/// </remarks>
internal static class EvalEndpoints
{
    /// <summary>The error code of <c>/api/v1/eval</c> while the <see cref="DesignerOptions.EvalEnabled"/> kill switch is off (tech-spec 7.1).</summary>
    public const string EvalDisabledCode = "opanet_eval_disabled";

    /// <summary>The builtins the designer profile removes unless <see cref="DesignerOptions.AllowNetworkBuiltins"/> (C-61).</summary>
    public static readonly IReadOnlyList<string> NetworkBuiltins = ["http.send", "net.lookup_ip_addr", "opa.runtime"];

    /// <summary>Registers the <see cref="DesignerOptions"/> binding and the default <see cref="TimeProvider"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddEvalApi(this IServiceCollection services)
    {
        services.AddOptions<DesignerOptions>().BindConfiguration(DesignerOptions.SectionName);
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    /// <summary>Maps <c>POST /api/v1/eval</c>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint convention builder.</returns>
    public static IEndpointConventionBuilder MapEvalApi(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/v1/eval", HandleAsync);

    /// <summary>
    /// Applies the designer capabilities profile (architecture.md 2.8, 6.3): removes <see cref="NetworkBuiltins"/>
    /// unless <see cref="DesignerOptions.AllowNetworkBuiltins"/>. Call it after every other
    /// <see cref="RegoEngineBuilder.ConfigureBuiltins"/> callback so none of them can re-add a network builtin.
    /// </summary>
    /// <param name="builder">The builder.</param>
    /// <param name="options">The designer options.</param>
    /// <returns>The <paramref name="builder"/>.</returns>
    internal static RegoEngineBuilder ApplyDesignerProfile(RegoEngineBuilder builder, DesignerOptions options)
    {
        if (!options.AllowNetworkBuiltins)
        {
            // Removing the implementations also drops them from the resolved Supported profile, so a call is a
            // compile-time "undefined function" rather than a run-time failure.
            builder.ConfigureBuiltins(registry =>
            {
                foreach (var name in NetworkBuiltins)
                {
                    registry.Remove(name);
                }
            });
        }

        return builder;
    }

    private static async Task<IResult> HandleAsync(
        HttpContext context,
        IWorkspaceStore store,
        IOptionsMonitor<DesignerOptions> options,
        TimeProvider time,
        IEnumerable<EvalEngineCustomization> customizations)
    {
        // Read per request so the kill switches follow a configuration reload (architecture.md 6.2).
        var settings = options.CurrentValue;
        if (!settings.EvalEnabled)
        {
            return ApiResults.Error(
                StatusCodes.Status503ServiceUnavailable,
                EvalDisabledCode,
                "Evaluation is disabled on this host (Designer:EvalEnabled=false).");
        }

        var aborted = context.RequestAborted;
        var body = await ApiResults.ReadBodyAsync(context.Request, settings.MaxRequestBodyBytes, aborted);
        if (body is null)
        {
            return ApiResults.BodyTooLarge(settings.MaxRequestBodyBytes);
        }

        EvalRequest request;
        try
        {
            request = EvalRequest.Parse(body);
        }
        catch (EvalRequestException ex)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }

        using (request)
        {
            var start = time.GetTimestamp();
            Dictionary<string, string>? modules;
            try
            {
                modules = await CollectModulesAsync(request, store, aborted);
            }
            catch (WorkspacePathException ex)
            {
                return ApiResults.Error(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
            }

            if (modules is null)
            {
                return ApiResults.Error(
                    StatusCodes.Status404NotFound,
                    ApiResults.WorkspaceNotFoundCode,
                    $"The workspace '{request.WorkspaceId}' does not exist.");
            }

            // Reserved `__slot_<n>__` placeholders block evaluation even when bound (architecture.md 3.6.3, C-53).
            var slots = SlotGuard.Find(modules, request.Query, request.RegoVersion);
            PreparedQuery prepared;
            try
            {
                var builder = new RegoEngineBuilder().WithRegoVersion(request.RegoVersion);
                foreach (var customization in customizations)
                {
                    customization.Configure(builder);
                }

                ApplyDesignerProfile(builder, settings);
                foreach (var (path, text) in modules)
                {
                    builder.AddModule(path, text);
                }

                if (request.Data is not null)
                {
                    try
                    {
                        builder.AddData(request.Data);
                    }
                    catch (JsonException ex)
                    {
                        // A lone-surrogate escape ("\ud800") passes JsonDocument but not the Rego value conversion.
                        return ApiResults.Error(
                            StatusCodes.Status400BadRequest,
                            ApiResults.InvalidRequestCode,
                            $"'data' is not valid JSON: {ex.Message}");
                    }
                }

                prepared = builder.Build().Prepare(request.Query);
            }
            catch (RegoCompileException ex)
            {
                return CompileErrors(SlotGuard.Merge(ex.Errors, slots));
            }

            if (slots.Count > 0)
            {
                return CompileErrors(slots);
            }

            var timeout = TimeSpan.FromMilliseconds(Math.Min(request.TimeoutMs ?? settings.DefaultEvalTimeoutMs, settings.MaxEvalTimeoutMs));
            using var deadline = new CancellationTokenSource(timeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, aborted);
            ResultSet resultSet;
            try
            {
                resultSet = await prepared.EvaluateAsync(
                    request.Input,
                    new EvalOptions { Trace = request.Trace, Metrics = true },
                    linked.Token);
            }
            catch (RegoEvalException ex) when (ex.Code == RegoEvalException.CancelErrorCode)
            {
                return ApiResults.Error(
                    StatusCodes.Status408RequestTimeout,
                    ex.Code,
                    $"Evaluation was cancelled after {timeout.TotalMilliseconds} ms.");
            }
            catch (RegoEvalException ex)
            {
                // Evaluation-time errors are policy outcomes, shown next to the trace (tech-spec 7.1).
                return new JsonBody(StatusCodes.Status200OK, w =>
                {
                    w.WriteStartArray("results");
                    w.WriteEndArray();
                    w.WritePropertyName("error");
                    WriteDiagnostic(w, ex.ToDiagnostic());
                    w.WriteNumber("durationMs", time.GetElapsedTime(start).TotalMilliseconds);
                });
            }

            var duration = time.GetElapsedTime(start);
            return new JsonBody(StatusCodes.Status200OK, w => WriteResultSet(w, resultSet, duration));
        }
    }

    // Returns null when the request names a workspace that does not exist.
    private static async Task<Dictionary<string, string>?> CollectModulesAsync(EvalRequest request, IWorkspaceStore store, CancellationToken cancellationToken)
    {
        var modules = new Dictionary<string, string>(StringComparer.Ordinal);
        if (request.WorkspaceId is { } workspaceId)
        {
            var saved = await store.ReadFilesAsync(workspaceId, ".rego", cancellationToken);
            if (saved is null)
            {
                return null;
            }

            foreach (var file in saved)
            {
                modules[file.Path] = file.Content;
            }
        }

        // Unsaved buffers (already canonical) win over the saved file of the same path (S6 note).
        foreach (var (path, text) in request.Modules)
        {
            modules[path] = text;
        }

        return modules;
    }

    private static void WriteResultSet(Utf8JsonWriter w, ResultSet resultSet, TimeSpan duration)
    {
        w.WriteStartArray("results");
        foreach (var result in resultSet.Results)
        {
            if (result.Expressions.Count == 1)
            {
                result.Expressions[0].Value.WriteJson(w);
                continue;
            }

            w.WriteStartArray();
            foreach (var expression in result.Expressions)
            {
                expression.Value.WriteJson(w);
            }

            w.WriteEndArray();
        }

        w.WriteEndArray();

        if (resultSet.Results.Any(r => r.Bindings.Count > 0))
        {
            w.WriteStartArray("bindings");
            foreach (var result in resultSet.Results)
            {
                WriteValues(w, result.Bindings);
            }

            w.WriteEndArray();
        }

        if (resultSet.Trace is { } trace)
        {
            w.WriteStartArray("trace");
            foreach (var e in trace)
            {
                w.WriteStartObject();
                w.WriteString("op", e.Op.ToString().ToLowerInvariant());
                w.WriteNumber("queryId", e.QueryId);
                w.WriteNumber("parentId", e.ParentId);
                w.WriteString("node", e.Node);
                if (e.Location is { } location)
                {
                    w.WritePropertyName("location");
                    WriteLocation(w, location);
                }

                w.WritePropertyName("locals");
                WriteValues(w, e.Locals);
                if (e.Message is not null)
                {
                    w.WriteString("message", e.Message);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteBoolean("traceTruncated", resultSet.TraceTruncated);
        }

        w.WriteStartObject("metrics");
        if (resultSet.Metrics is { } metrics)
        {
            w.WriteNumber("evalMs", metrics.Duration.TotalMilliseconds);
            w.WriteNumber("ruleEvaluations", metrics.RuleEvaluations);
            w.WriteNumber("builtinCalls", metrics.BuiltinCalls);
            w.WriteNumber("cacheHits", metrics.CacheHits);
        }

        w.WriteEndObject();
        w.WriteNumber("durationMs", duration.TotalMilliseconds);
    }

    private static void WriteValues(Utf8JsonWriter w, IReadOnlyDictionary<string, RegoValue> values)
    {
        w.WriteStartObject();
        foreach (var (name, value) in values.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            w.WritePropertyName(name);
            value.WriteJson(w);
        }

        w.WriteEndObject();
    }

    private static JsonBody CompileErrors(IEnumerable<Diagnostic> errors) =>
        new(StatusCodes.Status422UnprocessableEntity, w =>
        {
            w.WriteStartArray("errors");
            foreach (var error in errors)
            {
                WriteDiagnostic(w, error);
            }

            w.WriteEndArray();
        });

    private static void WriteDiagnostic(Utf8JsonWriter w, Diagnostic diagnostic)
    {
        w.WriteStartObject();
        w.WriteString("code", diagnostic.Code);
        w.WriteString("message", diagnostic.Message);
        w.WriteString("severity", diagnostic.Severity.ToString().ToLowerInvariant());
        if (diagnostic.Location is { } location)
        {
            w.WritePropertyName("location");
            WriteLocation(w, location);
        }

        w.WriteEndObject();
    }

    private static void WriteLocation(Utf8JsonWriter w, Location location)
    {
        w.WriteStartObject();
        w.WriteString("file", location.File);
        w.WriteNumber("row", location.Row);
        w.WriteNumber("col", location.Col);
        w.WriteString("text", location.Text);
        w.WriteEndObject();
    }

    /// <summary>A JSON response written with <see cref="Utf8JsonWriter"/> so <see cref="RegoValue"/>s serialize as OPA JSON.</summary>
    private sealed class JsonBody(int status, Action<Utf8JsonWriter> writeProperties) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writeProperties(writer);
                writer.WriteEndObject();
            }

            httpContext.Response.StatusCode = status;
            httpContext.Response.ContentType = "application/json; charset=utf-8";
            httpContext.Response.ContentLength = buffer.WrittenCount;
            return httpContext.Response.Body.WriteAsync(buffer.WrittenMemory).AsTask();
        }
    }
}
