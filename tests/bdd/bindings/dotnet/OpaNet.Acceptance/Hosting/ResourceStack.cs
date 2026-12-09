// -----------------------------------------------------------------------
// <copyright file="ResourceStack.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

using System.Globalization;

/// <summary>A resource <see cref="ResourceStack.DisposeAllAsync"/> could not release cleanly.</summary>
/// <param name="Name">The name the resource was pushed under.</param>
/// <param name="Reason">Why it leaked: the disposal exception, a missed stop budget, or still running afterwards.</param>
public sealed record ResourceLeak(string Name, string Reason);

/// <summary>What <see cref="ResourceStack.DisposeAllAsync"/> did.</summary>
/// <param name="Disposed">The number of resources released cleanly.</param>
/// <param name="Leaks">Every resource that was not, in disposal order.</param>
public sealed record ResourceDisposal(int Disposed, IReadOnlyList<ResourceLeak> Leaks);

/// <summary>
/// The resources one <see cref="AcceptanceCase"/> owns (architecture 2.5, 2.7), disposed last-in first-out by
/// <c>case.end</c>. Each entry has a stop budget; a resource whose disposal throws or overruns its budget, or that
/// still reports itself running after disposal, is a leak. A leak never stops the resources pushed before it from
/// being disposed.
/// </summary>
/// <remarks>
/// The stack closes the moment <see cref="DisposeAllAsync"/> starts. A later <see cref="Push"/> (a handler thread the
/// runtime abandoned after a timeout, or a resource that registers another while it is being disposed) is refused:
/// it throws, the stack never takes the resource, and the caller still owns it. A refusal that happens before
/// cleanup finishes is also reported as a leak in that cleanup's result, so cleanup cannot report success while a
/// late resource had no owner.
/// <para>
/// Last-in first-out order holds only for resources that stop within their budget. A resource that overruns its
/// budget is reported as a leak and abandoned: its disposal keeps running in the background while older resources
/// are disposed, and any fault it raises later is observed and discarded rather than reported.
/// </para>
/// </remarks>
public sealed class ResourceStack
{
    /// <summary>The stop budget of a resource pushed without one.</summary>
    public static readonly TimeSpan DefaultStopBudget = TimeSpan.FromSeconds(30);

    /// <summary>The <see cref="ResourceLeak.Reason"/> of a resource pushed after cleanup began.</summary>
    public const string RegisteredAfterCleanupReason = "registered after cleanup began; refused, never disposed by the case";

    private readonly object gate = new();
    private readonly List<Entry> entries = [];
    private readonly List<ResourceLeak> refused = [];
    private readonly TimeProvider time;
    private bool closed;
    private bool finished;

    /// <summary>Initializes a new instance of the <see cref="ResourceStack"/> class.</summary>
    /// <param name="time">Measures stop budgets; the run's <see cref="TimeProvider"/>.</param>
    public ResourceStack(TimeProvider time)
    {
        this.time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Gets the number of resources not disposed yet.</summary>
    public int Count
    {
        get
        {
            lock (this.gate)
            {
                return this.entries.Count;
            }
        }
    }

    /// <summary>Gets the names of the resources not disposed yet, oldest first.</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            lock (this.gate)
            {
                return this.entries.Select(entry => entry.Name).ToList();
            }
        }
    }

    /// <summary>Gets a value indicating whether cleanup has begun, after which <see cref="Push"/> refuses resources.</summary>
    public bool IsClosed
    {
        get
        {
            lock (this.gate)
            {
                return this.closed;
            }
        }
    }

    /// <summary>Adds a resource; it is disposed before every resource pushed earlier.</summary>
    /// <param name="name">The name reported when it leaks, such as <c>engine default</c>.</param>
    /// <param name="resource">The resource.</param>
    /// <param name="stillRunning">
    /// Asked after disposal: <see langword="true"/> means the resource (a background run, a process) outlived it.
    /// </param>
    /// <param name="stopBudget">How long disposal may take; <see cref="DefaultStopBudget"/> by default.</param>
    /// <exception cref="InvalidOperationException">
    /// Cleanup has begun; the stack did not take <paramref name="resource"/> and the caller must release it.
    /// </exception>
    public void Push(string name, IAsyncDisposable resource, Func<bool>? stillRunning = null, TimeSpan? stopBudget = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(resource);
        var budget = stopBudget ?? DefaultStopBudget;
        if (budget <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(stopBudget), budget, "A stop budget is positive.");
        }

        lock (this.gate)
        {
            if (!this.closed)
            {
                this.entries.Add(new Entry(name, resource, stillRunning, budget));
                return;
            }

            if (!this.finished)
            {
                this.refused.Add(new ResourceLeak(name, RegisteredAfterCleanupReason));
            }
        }

        throw new InvalidOperationException(
            $"resource '{name}' was registered after the case's cleanup began; it was not taken, so the caller still owns it");
    }

    /// <summary>
    /// Takes back a resource the case releases itself before <c>case.end</c> (<c>engine.dispose</c>, a rebuild under
    /// the same name); the stack no longer disposes or reports it, and the caller owns it again.
    /// </summary>
    /// <param name="resource">The resource, as pushed.</param>
    /// <returns><see langword="false"/> when the stack does not hold it, or cleanup has begun.</returns>
    public bool Remove(IAsyncDisposable resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        lock (this.gate)
        {
            var index = this.closed ? -1 : this.entries.FindLastIndex(entry => ReferenceEquals(entry.Resource, resource));
            if (index < 0)
            {
                return false;
            }

            this.entries.RemoveAt(index);
            return true;
        }
    }

    /// <summary>
    /// Closes the stack, disposes every resource newest first, and reports the ones that leaked, including every
    /// resource refused while cleanup ran. Only the first call disposes; later calls return an empty result.
    /// </summary>
    public async Task<ResourceDisposal> DisposeAllAsync()
    {
        lock (this.gate)
        {
            if (this.closed)
            {
                return new ResourceDisposal(0, []);
            }

            this.closed = true;
        }

        var disposed = 0;
        var leaks = new List<ResourceLeak>();
        while (this.Pop() is { } entry)
        {
            var leak = await this.DisposeAsync(entry).ConfigureAwait(false);
            if (leak is null)
            {
                disposed++;
            }
            else
            {
                leaks.Add(leak);
            }
        }

        lock (this.gate)
        {
            this.finished = true;
            leaks.AddRange(this.refused);
            this.refused.Clear();
        }

        return new ResourceDisposal(disposed, leaks);
    }

    private static ResourceLeak Threw(Entry entry, Exception exception) =>
        new(entry.Name, $"{exception.GetType().Name}: {exception.Message}");

    private Entry? Pop()
    {
        lock (this.gate)
        {
            if (this.entries.Count == 0)
            {
                return null;
            }

            var last = this.entries[^1];
            this.entries.RemoveAt(this.entries.Count - 1);
            return last;
        }
    }

    private async Task<ResourceLeak?> DisposeAsync(Entry entry)
    {
        Task disposal;
        try
        {
            disposal = entry.Resource.DisposeAsync().AsTask();
        }
        catch (Exception exception)
        {
            return Threw(entry, exception);
        }

        // Race against a budget timer instead of WaitAsync, so a TimeoutException the resource throws itself is
        // reported with its own message rather than mistaken for a missed budget.
        using (var budget = new CancellationTokenSource())
        {
            var timer = Task.Delay(entry.StopBudget, this.time, budget.Token);
            if (await Task.WhenAny(disposal, timer).ConfigureAwait(false) != disposal)
            {
                // The abandoned disposal keeps running; observe a later fault so it never goes unobserved.
                _ = disposal.ContinueWith(
                    static task => _ = task.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                return new ResourceLeak(
                    entry.Name,
                    string.Create(CultureInfo.InvariantCulture, $"did not stop within its {entry.StopBudget.TotalSeconds:0.###}s budget"));
            }

            budget.Cancel();
        }

        try
        {
            await disposal.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return Threw(entry, exception);
        }

        try
        {
            if (entry.StillRunning?.Invoke() == true)
            {
                return new ResourceLeak(entry.Name, "still running after disposal");
            }
        }
        catch (Exception exception)
        {
            return new ResourceLeak(entry.Name, $"its running check threw {exception.GetType().Name}: {exception.Message}");
        }

        return null;
    }

    private sealed record Entry(string Name, IAsyncDisposable Resource, Func<bool>? StillRunning, TimeSpan StopBudget);
}
