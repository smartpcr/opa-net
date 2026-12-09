// -----------------------------------------------------------------------
// <copyright file="LeftBehindProbe.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections.Concurrent;
using System.Diagnostics;

/// <summary>
/// What an engine leaves behind, for <c>engine.dispose</c>: the product's <c>OpaNet.Rego</c> activities started since
/// <c>engine.build</c> that have not stopped, and the process thread count against its count at <c>engine.build</c>.
/// </summary>
/// <remarks>
/// One process-wide <see cref="ActivityListener"/>, attached by the first <see cref="Start"/>, records every
/// <c>OpaNet.Rego</c> activity from start to stop; <c>System.Diagnostics.DiagnosticSource</c> is a framework
/// assembly, so the product load context raises its activities through the same listener list. Each probe keeps the
/// listener's sequence number at its start and counts only the live activities started after it.
/// </remarks>
public sealed class LeftBehindProbe
{
    /// <summary>The product's <c>ActivitySource</c> (<c>RegoTelemetry.ActivitySourceName</c>).</summary>
    public const string ActivitySourceName = "OpaNet.Rego";

    private static readonly Lazy<ActivityTracker> Tracker = new(() => new ActivityTracker());

    private readonly long mark;
    private readonly int threadBaseline;

    private LeftBehindProbe(long mark, int threadBaseline)
    {
        this.mark = mark;
        this.threadBaseline = threadBaseline;
    }

    /// <summary>Gets the <c>OpaNet.Rego</c> activities started since <see cref="Start"/> that have not stopped.</summary>
    public int LiveActivities => Tracker.Value.LiveSince(this.mark);

    /// <summary>Gets the process thread count now minus the count at <see cref="Start"/>.</summary>
    public int ThreadDelta => ThreadCount() - this.threadBaseline;

    /// <summary>Attaches the listener if needed and records the activity mark and the thread baseline.</summary>
    public static LeftBehindProbe Start() => new(Tracker.Value.Mark(), ThreadCount());

    private static int ThreadCount()
    {
        using var process = Process.GetCurrentProcess();
        return process.Threads.Count;
    }

    private sealed class ActivityTracker
    {
        private readonly ConcurrentDictionary<Activity, long> live = new(ReferenceEqualityComparer.Instance);
        private long sequence;

        public ActivityTracker()
        {
            // Never disposed: the listener lives as long as the product load context does.
            ActivitySource.AddActivityListener(new ActivityListener
            {
                ShouldListenTo = source => source.Name == ActivitySourceName,

                // PropagationData creates the activity, so Start and Stop are observed, without asking for its data.
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.PropagationData,
                ActivityStarted = activity => this.live[activity] = Interlocked.Increment(ref this.sequence),
                ActivityStopped = activity => this.live.TryRemove(activity, out _),
            });
        }

        public long Mark() => Interlocked.Read(ref this.sequence);

        public int LiveSince(long mark) => this.live.Values.Count(started => started > mark);
    }
}
