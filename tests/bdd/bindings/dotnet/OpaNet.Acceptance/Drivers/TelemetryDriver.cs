// -----------------------------------------------------------------------
// <copyright file="TelemetryDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// The driver behind <c>telemetry.listen</c> and <c>telemetry.collect</c> (architecture 3.6, AD-12, R-13). An
/// in-process listener sees only the case's own traces: the engine driver runs each <c>engine.build</c>,
/// <c>engine.eval</c> and <c>engine.evalMany</c> under a root activity from <see cref="AcceptanceCase.StartTrace"/>,
/// so the product's <c>rego.compile</c> and <c>rego.eval</c> spans and the measurements recorded under them carry a
/// trace id the case started, and another case's never do. <c>otlp: http</c> starts the OTLP/HTTP receiver instead: a
/// <see cref="LoopbackHttpFixture"/> on <c>127.0.0.1:0</c> answering <c>POST /v1/traces</c> and <c>POST /v1/metrics</c>
/// with 200, whose journaled protobuf bodies <see cref="OtlpDecoder"/> reads back on <c>telemetry.collect</c>.
/// </summary>
public sealed class TelemetryDriver : AcceptanceDriver
{
    /// <summary>The <see cref="AcceptanceCase.Items"/> key prefix of a listener.</summary>
    public const string ItemPrefix = "telemetry:";

    /// <summary>The OTLP/HTTP traces path.</summary>
    public const string TracesPath = "/v1/traces";

    /// <summary>The OTLP/HTTP metrics path.</summary>
    public const string MetricsPath = "/v1/metrics";

    /// <summary>Initializes a new instance of the <see cref="TelemetryDriver"/> class.</summary>
    /// <param name="context">The case whose listeners the driver uses.</param>
    /// <param name="seams">The deterministic services.</param>
    public TelemetryDriver(AcceptanceCase context, ServiceSeams seams)
        : base(context, seams)
    {
    }

    /// <summary>Returns the driver for the case <paramref name="request"/>'s step belongs to.</summary>
    /// <exception cref="ActionException">The case has not begun.</exception>
    public static TelemetryDriver For(ActionRequest request)
    {
        var run = AcceptanceRun.Of(request);
        return new TelemetryDriver(run.For(request), ServiceSeams.Default());
    }

    /// <summary>Returns the listener <paramref name="name"/> of <paramref name="context"/>, or <see langword="null"/>.</summary>
    public static TelemetryEntry? EntryOf(AcceptanceCase context, string name)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(ItemPrefix + name, out var item) ? item as TelemetryEntry : null;
    }

    /// <summary><c>telemetry.listen</c>: starts a listener and captures <c>{ name, endpoint }</c> (the collector's base URL, or null in-process).</summary>
    public OrderedMap Start(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var name = step.Text("name") ?? "telemetry";
        var key = ItemPrefix + name;
        if (this.Case.Items.ContainsKey(key))
        {
            throw step.Fail($"a telemetry listener named '{name}' is already running in this case");
        }

        var otlp = step.Text("otlp") ?? "none";
        var sources = step.TextList("sources") ?? [LeftBehindProbe.ActivitySourceName];
        if (sources.Count == 0 || sources.Any(string.IsNullOrWhiteSpace))
        {
            throw step.Fail("parameter 'sources' must list at least one ActivitySource / Meter name");
        }

        TelemetryEntry? entry = null;
        var added = false;
        try
        {
            entry = otlp switch
            {
                "none" => TelemetryEntry.InProcess(name, this.Case, sources.ToHashSet(StringComparer.Ordinal)),
                "http" => TelemetryEntry.Collector(name, StartCollector(step)),
                "grpc" => throw step.Fail("parameter 'otlp': grpc is not supported; the receiver is OTLP/HTTP on a LoopbackHttpFixture (use otlp: http)"),
                _ => throw step.Fail($"parameter 'otlp': unknown value '{otlp}'; expected one of none, grpc, http"),
            };
            if (!this.Case.Items.TryAdd(key, entry))
            {
                throw step.Fail($"a telemetry listener named '{name}' is already running in this case");
            }

            added = true;
            this.Case.Resources.Push($"telemetry {name}", entry, () => entry.StillRunning);
        }
        catch
        {
            if (added)
            {
                this.Case.Items.TryRemove(new KeyValuePair<string, object>(key, entry!));
            }

            entry?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }

        return CaptureBuilder.For(step.Spec)
            .Set("name", name)
            .Set("endpoint", entry.Otlp?.BaseAddress.GetLeftPart(UriPartial.Authority))
            .Build();
    }

    /// <summary>
    /// <c>telemetry.collect</c>: captures <c>{ spans, spanCount, measurements, measurementCount }</c> received so far,
    /// optionally only spans named <c>span</c> and measurements of <c>instrument</c>; a collector adds
    /// <c>requests</c>, the <c>POST /v1/traces</c> requests with a body it received.
    /// </summary>
    public OrderedMap Collect(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var name = step.Text("name") ?? "telemetry";
        var entry = EntryOf(this.Case, name) ?? throw step.Fail($"no telemetry listener named '{name}' is running in this case; start it with telemetry.listen");
        var spanName = step.Text("span");
        var instrument = step.Text("instrument");
        List<object?> spans, measurements;
        try
        {
            spans = entry.Spans.Where(s => spanName is null || (string?)s.Value("name") == spanName).Cast<object?>().ToList();
            measurements = entry.Measurements.Where(m => instrument is null || (string?)m.Value("instrument") == instrument).Cast<object?>().ToList();
        }
        catch (FormatException e)
        {
            throw step.Fail($"telemetry listener '{name}': {e.Message}");
        }

        var capture = CaptureBuilder.For(step.Spec)
            .Set("spans", spans)
            .Set("spanCount", (long)spans.Count)
            .Set("measurements", measurements)
            .Set("measurementCount", (long)measurements.Count);
        if (entry.Otlp is { } otlp)
        {
            capture.Set("requests", (long)otlp.Requests.Count(r => r.Method == "POST" && r.Path == TracesPath && r.Body.Length > 0));
        }

        return capture.Build();
    }

    private static LoopbackHttpFixture StartCollector(StepReader step)
    {
        // OTLP/HTTP answers an accepted export with 200 and an (empty) protobuf Export*ServiceResponse.
        var accepted = new StubResponse(200, new Dictionary<string, string> { ["Content-Type"] = "application/x-protobuf" }, []);
        var routes = new[] { new StubRoute("POST", TracesPath, [accepted]), new StubRoute("POST", MetricsPath, [accepted]) };
        return LoopbackHttpFixture.StartAsync(new LoopbackHttpOptions { Routes = routes }, step.Request.Cancellation).GetAwaiter().GetResult();
    }
}
