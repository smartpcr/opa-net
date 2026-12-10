// -----------------------------------------------------------------------
// <copyright file="TelemetryEntry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.TestFixtures;

/// <summary>
/// A <c>telemetry.listen</c> listener of a case (architecture 3.4 <c>TelemetryEntry</c>), kept in
/// <see cref="AcceptanceCase.Items"/> under <c><see cref="TelemetryDriver.ItemPrefix"/>&lt;name&gt;</c> and pushed on the
/// case's resource stack. In-process, it owns an <see cref="ActivityListener"/> and a <see cref="MeterListener"/> on the
/// named sources that keep only what belongs to a trace the case owns (AD-12): a span whose <c>TraceId</c> is one of
/// <see cref="AcceptanceCase.TraceIds"/>, and a measurement recorded while such a trace is <see cref="Activity.Current"/>.
/// The case owns the traces it started (<see cref="AcceptanceCase.StartTrace"/>) and the caller-supplied
/// <c>traceparent</c> traces it adopted (<see cref="AcceptanceCase.AdoptTrace"/>, <see cref="AcceptanceCase.TraceRequest"/>).
/// With <c>otlp: http</c> it owns the collector instead, a <see cref="LoopbackHttpFixture"/> on <c>127.0.0.1:0</c> whose
/// journal is the telemetry; its port is the case's own, so nothing else exports to it.
/// </summary>
public sealed class TelemetryEntry : IAsyncDisposable
{
    private readonly ConcurrentQueue<OrderedMap> spans = new();
    private readonly ConcurrentQueue<OrderedMap> measurements = new();
    private readonly ActivityListener? activities;
    private readonly MeterListener? meters;
    private int disposed;

    private TelemetryEntry(string name, LoopbackHttpFixture? otlp, ActivityListener? activities, MeterListener? meters)
    {
        this.Name = name;
        this.Otlp = otlp;
        this.activities = activities;
        this.meters = meters;
    }

    /// <summary>Gets the listener name.</summary>
    public string Name { get; }

    /// <summary>Gets the OTLP collector, or <see langword="null"/> for an in-process listener.</summary>
    public LoopbackHttpFixture? Otlp { get; }

    /// <summary>Gets a value indicating whether the entry has been disposed.</summary>
    public bool IsDisposed => Volatile.Read(ref this.disposed) != 0;

    /// <summary>Gets a value indicating whether the collector is still receiving a request.</summary>
    public bool StillRunning => this.Otlp?.ActiveRequests > 0;

    /// <summary>Gets the spans received so far, in arrival order.</summary>
    public IReadOnlyList<OrderedMap> Spans => this.Otlp is { } otlp
        ? Bodies(otlp, TelemetryDriver.TracesPath).SelectMany(OtlpDecoder.Spans).ToList()
        : this.spans.ToList();

    /// <summary>Gets the measurements received so far, in arrival order.</summary>
    public IReadOnlyList<OrderedMap> Measurements => this.Otlp is { } otlp
        ? Bodies(otlp, TelemetryDriver.MetricsPath).SelectMany(OtlpDecoder.Measurements).ToList()
        : this.measurements.ToList();

    /// <summary>Starts an in-process listener on <paramref name="sources"/> filtered to <paramref name="owner"/>'s traces.</summary>
    public static TelemetryEntry InProcess(string name, AcceptanceCase owner, IReadOnlyCollection<string> sources)
    {
        ArgumentNullException.ThrowIfNull(owner);
        TelemetryEntry? entry = null;
        var activities = new ActivityListener
        {
            ShouldListenTo = source => sources.Contains(source.Name),

            // Only the case's own traces (started or adopted) are sampled; another case's activities are not even created for this listener.
            Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
                owner.StartedTrace(options.TraceId) ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (owner.StartedTrace(activity.TraceId))
                {
                    entry!.spans.Enqueue(SpanOf(activity));
                }
            },
        };
        var meters = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (sources.Contains(instrument.Meter.Name))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        entry = new TelemetryEntry(name, null, activities, meters);
        meters.SetMeasurementEventCallback<double>((i, v, t, _) => entry.Measured(owner, i, v, t));
        meters.SetMeasurementEventCallback<float>((i, v, t, _) => entry.Measured(owner, i, v, t));
        meters.SetMeasurementEventCallback<long>((i, v, t, _) => entry.Measured(owner, i, v, t));
        meters.SetMeasurementEventCallback<int>((i, v, t, _) => entry.Measured(owner, i, v, t));
        ActivitySource.AddActivityListener(activities);
        meters.Start();
        return entry;
    }

    /// <summary>Wraps a started collector; the entry disposes it.</summary>
    public static TelemetryEntry Collector(string name, LoopbackHttpFixture otlp) => new(name, otlp, null, null);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0)
        {
            return;
        }

        this.activities?.Dispose();
        this.meters?.Dispose();
        if (this.Otlp is { } otlp)
        {
            await otlp.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static IEnumerable<byte[]> Bodies(LoopbackHttpFixture otlp, string path) =>
        otlp.Requests.Where(r => r.Matched && r.Method == "POST" && r.Path == path && r.Body.Length > 0).Select(r => r.Body);

    private static OrderedMap SpanOf(Activity activity)
    {
        var tags = new OrderedMap();
        foreach (var (key, value) in activity.TagObjects)
        {
            tags.Set(key, value is string or bool or long or double ? value : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
        }

        var map = new OrderedMap();
        map.Set("name", activity.OperationName);
        map.Set("source", activity.Source.Name);
        map.Set("traceId", activity.TraceId.ToHexString());
        map.Set("spanId", activity.SpanId.ToHexString());
        map.Set("parentSpanId", activity.ParentSpanId == default ? null : activity.ParentSpanId.ToHexString());
        map.Set("status", activity.Status.ToString());
        map.Set("statusDescription", activity.StatusDescription);
        map.Set("durationMs", activity.Duration.TotalMilliseconds);
        map.Set("tags", tags);
        return map;
    }

    private void Measured<T>(AcceptanceCase owner, Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        where T : struct
    {
        if (Activity.Current is not { } current || !owner.StartedTrace(current.TraceId))
        {
            return;
        }

        var attributes = new OrderedMap();
        foreach (var (key, tag) in tags)
        {
            attributes.Set(key, tag is string or bool or long or double ? tag : Convert.ToString(tag, System.Globalization.CultureInfo.InvariantCulture));
        }

        var map = new OrderedMap();
        map.Set("instrument", instrument.Name);
        map.Set("meter", instrument.Meter.Name);
        map.Set("value", Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture));
        map.Set("unit", instrument.Unit);
        map.Set("traceId", current.TraceId.ToHexString());
        map.Set("tags", attributes);
        this.measurements.Enqueue(map);
    }
}
