// -----------------------------------------------------------------------
// <copyright file="AcceptanceCase.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

using System.Collections.Concurrent;
using System.Diagnostics;

/// <summary>
/// The state one expanded test owns between <c>case.begin</c> and <c>case.end</c> (architecture 3.4): the resources
/// its actions start, disposed last-in first-out when it ends. Named <c>AcceptanceCase</c> because
/// <c>Bdd.Suite.Execution.CaseContext</c> is the runtime's own type (AD-3).
/// </summary>
public sealed class AcceptanceCase
{
    private readonly TimeProvider time;
    private readonly ConcurrentDictionary<ActivityTraceId, byte> traceIds = new();

    /// <summary>Initializes a new instance of the <see cref="AcceptanceCase"/> class.</summary>
    /// <param name="key">The expanded test.</param>
    /// <param name="time">The run's clock, for stop budgets and retry waits.</param>
    public AcceptanceCase(CaseKey key, TimeProvider time)
    {
        this.Key = key;
        this.time = time ?? throw new ArgumentNullException(nameof(time));
        this.Resources = new ResourceStack(time);
    }

    /// <summary>Gets the expanded test this context belongs to.</summary>
    public CaseKey Key { get; }

    /// <summary>Gets the resources the case's actions started, disposed by <c>case.end</c>.</summary>
    public ResourceStack Resources { get; }

    /// <summary>Gets named values the case's actions share (an engine by name, a server handle).</summary>
    public ConcurrentDictionary<string, object> Items { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers <paramref name="path"/> as a workspace of this case: <c>case.end</c> deletes it, retrying while a
    /// file in it is locked.
    /// </summary>
    /// <param name="path">The workspace directory.</param>
    /// <param name="delete">Replaces the recursive delete (tests).</param>
    /// <returns>The registered resource.</returns>
    public WorkspaceResource AddWorkspace(string path, Action<string>? delete = null)
    {
        var workspace = new WorkspaceResource(path, this.time, delete: delete);
        this.Resources.Push($"workspace {path}", workspace);
        this.Workspace = path;
        return workspace;
    }

    /// <summary>
    /// Gets the most recently added workspace, the base of the relative paths steps give (architecture 2.7), or
    /// <see langword="null"/> when the case has none.
    /// </summary>
    public string? Workspace { get; private set; }

    /// <summary>
    /// Gets the trace ids the case started (<see cref="StartTrace"/>) or adopted (<see cref="AdoptTrace"/>), the filter
    /// of its telemetry listeners (AD-12).
    /// </summary>
    public IReadOnlyCollection<ActivityTraceId> TraceIds => this.traceIds.Keys.ToArray();

    /// <summary>Returns whether <paramref name="traceId"/> is one the case started or adopted.</summary>
    public bool StartedTrace(ActivityTraceId traceId) => this.traceIds.ContainsKey(traceId);

    /// <summary>
    /// Records <paramref name="traceId"/>, a trace the case did not start but sends as a caller-supplied W3C
    /// <c>traceparent</c>, as one of its own, so its telemetry listeners keep the spans and measurements the product
    /// records in that trace. Adopt before sending the request: a listener samples an activity when it is created.
    /// </summary>
    /// <param name="traceId">The trace id of the caller-supplied <c>traceparent</c>.</param>
    public void AdoptTrace(ActivityTraceId traceId)
    {
        if (traceId == default)
        {
            throw new ArgumentException("An all-zero trace id is invalid (W3C Trace Context).", nameof(traceId));
        }

        this.traceIds.TryAdd(traceId, 0);
    }

    /// <summary>
    /// Starts a new root W3C activity <paramref name="name"/> as <see cref="Activity.Current"/>, ignoring any ambient
    /// one so no two cases share a trace, and records its trace id. Product activities started under it are children
    /// in that trace; disposing it stops the activity and restores the previous <see cref="Activity.Current"/>.
    /// </summary>
    /// <param name="name">The operation name.</param>
    /// <returns>The scope that ends the trace.</returns>
    public IDisposable StartTrace(string name)
    {
        var previous = Activity.Current;
        Activity.Current = null;
        // Recorded: the case's own trace is sampled, so a ParentBased sampler (an OpenTelemetry SDK's default) records its children.
        var activity = new Activity(name).SetIdFormat(ActivityIdFormat.W3C);
        activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        activity.Start();
        this.traceIds.TryAdd(activity.TraceId, 0);
        return new TraceScope(activity, previous);
    }

    /// <summary>
    /// Scopes one request the case sends, such as <c>host.request</c>, to a trace the case owns. With a valid
    /// caller-supplied <paramref name="traceparent"/> the case adopts its trace id (<see cref="AdoptTrace"/>) and
    /// <see cref="Activity.Current"/> is cleared, so the product's activities join the caller's trace; without one, or
    /// with one that does not parse, the request runs under <see cref="StartTrace"/>.
    /// </summary>
    /// <param name="name">The operation name of a started trace.</param>
    /// <param name="traceparent">The request's <c>traceparent</c> header, or <see langword="null"/>.</param>
    /// <returns>The scope that ends the request's trace.</returns>
    public IDisposable TraceRequest(string name, string? traceparent)
    {
        if (!ActivityContext.TryParse(traceparent, null, out var caller) || caller.TraceId == default)
        {
            return this.StartTrace(name);
        }

        this.AdoptTrace(caller.TraceId);
        var previous = Activity.Current;
        Activity.Current = null;
        return new TraceScope(null, previous);
    }

    /// <summary>Disposes every resource of the case, newest first.</summary>
    public Task<ResourceDisposal> EndAsync() => this.Resources.DisposeAllAsync();

    private sealed class TraceScope(Activity? activity, Activity? previous) : IDisposable
    {
        public void Dispose()
        {
            activity?.Stop();
            Activity.Current = previous;
        }
    }
}
