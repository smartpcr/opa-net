// -----------------------------------------------------------------------
// <copyright file="LeftBehindProbe.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// What an engine leaves behind, for <c>engine.dispose</c>: the product's <c>OpaNet.Rego</c> activities started since
/// <c>engine.build</c> that have not stopped, and the threads in use against their count at <c>engine.build</c>.
/// </summary>
/// <remarks>
/// One process-wide <see cref="ActivityListener"/>, attached by the first <see cref="Start"/>, records every
/// <c>OpaNet.Rego</c> activity from start to stop; <c>System.Diagnostics.DiagnosticSource</c> is a framework
/// assembly, so the product load context raises its activities through the same listener list. Each probe keeps the
/// listener's sequence number at its start and counts only the live activities started after it.
/// <para>
/// <see cref="ParkedEvaluationWorkers"/> reads a private product counter (<see cref="EvaluatorTypeName"/>
/// <c>+</c><see cref="WorkerTypeName"/><c>.</c><see cref="CounterFieldName"/>) by name: the product exposes no
/// diagnostic for it. <c>EngineDriverTests.ParkedWorkerCounter_ResolvesInTheProductEvaluator</c> guards that
/// coupling, so a rename, retype or move in the product fails that test by name rather than CON-014, SDK-017 or
/// REL-024.
/// </para>
/// </remarks>
public sealed class LeftBehindProbe
{
    /// <summary>The product's <c>ActivitySource</c> (<c>RegoTelemetry.ActivitySourceName</c>).</summary>
    public const string ActivitySourceName = "OpaNet.Rego";

    /// <summary>The product assembly holding the evaluator.</summary>
    public const string EvaluatorAssemblyName = "OpaNet.Runtime";

    /// <summary>The product's evaluator, whose <c>StackWorker</c> parks idle evaluation threads.</summary>
    public const string EvaluatorTypeName = "OpaNet.Rego.Runtime.Evaluator";

    /// <summary>The evaluator's private nested type that parks idle evaluation threads.</summary>
    public const string WorkerTypeName = "StackWorker";

    /// <summary>The <see cref="WorkerTypeName"/> private static <see cref="int"/> counting its parked threads.</summary>
    public const string CounterFieldName = "idleCount";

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

    /// <summary>Gets the threads in use now minus their count at <see cref="Start"/> (<see cref="ThreadCount"/>).</summary>
    public int ThreadDelta => ThreadCount() - this.threadBaseline;

    /// <summary>Attaches the listener if needed and records the activity mark and the thread baseline.</summary>
    public static LeftBehindProbe Start() => new(Tracker.Value.Mark(), ThreadCount());

    /// <summary>
    /// Gets the product's parked evaluation workers: the dedicated large-stack threads its evaluator
    /// (<see cref="EvaluatorTypeName"/>) keeps idle for reuse, summed over every load context that loaded it.
    /// </summary>
    /// <returns>The parked workers; 0 when no context loaded the evaluator.</returns>
    /// <exception cref="InvalidOperationException">The evaluator no longer has the parked-worker counter.</exception>
    public static int ParkedEvaluationWorkers()
    {
        var parked = 0;
        foreach (var context in AssemblyLoadContext.All)
        {
            foreach (var assembly in context.Assemblies.Where(a => a.GetName().Name == EvaluatorAssemblyName))
            {
                parked += (int)ParkedWorkerCounter(assembly).GetValue(null)!;
            }
        }

        return parked;
    }

    /// <summary>Resolves the parked-worker counter (<see cref="CounterFieldName"/>) in an evaluator assembly.</summary>
    /// <param name="evaluator">A loaded <see cref="EvaluatorAssemblyName"/> assembly.</param>
    /// <returns>The private static <see cref="int"/> field.</returns>
    /// <exception cref="InvalidOperationException">The type or field is gone, or the field is no longer an <see cref="int"/>.</exception>
    public static FieldInfo ParkedWorkerCounter(Assembly evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        const string Worker = EvaluatorTypeName + "+" + WorkerTypeName;
        var type = evaluator.GetType(Worker)
            ?? throw Moved($"type {Worker}", evaluator);
        var counter = type.GetField(CounterFieldName, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw Moved($"private static field {Worker}.{CounterFieldName}", evaluator);
        return counter.FieldType == typeof(int)
            ? counter
            : throw Moved($"{Worker}.{CounterFieldName} as an int (it is now {counter.FieldType})", evaluator);
    }

    private static InvalidOperationException Moved(string what, Assembly evaluator) =>
        new($"{nameof(LeftBehindProbe)} cannot find the product's {what} in {evaluator.FullName}; the evaluator's " +
            $"parked-worker pool changed, so update {nameof(LeftBehindProbe)} to read its new counter");

    /// <summary>
    /// The process's threads that run something: every thread outside the pool plus the pool threads running work,
    /// less the product's <see cref="ParkedEvaluationWorkers"/>. Both caches outlive a burst of blocking evaluations
    /// (CON-014's 200) by longer than any settle budget although nothing runs: the pool keeps an idle worker for
    /// about 20 s, and the evaluator parks up to one worker per processor until the process ends.
    /// </summary>
    private static int ThreadCount()
    {
        using var process = Process.GetCurrentProcess();
        ThreadPool.GetMaxThreads(out var maxWorkers, out var maxIo);
        ThreadPool.GetAvailableThreads(out var freeWorkers, out var freeIo);
        return process.Threads.Count - ThreadPool.ThreadCount + (maxWorkers - freeWorkers) + (maxIo - freeIo)
            - ParkedEvaluationWorkers();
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
