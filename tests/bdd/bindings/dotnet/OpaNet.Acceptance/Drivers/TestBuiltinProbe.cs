// -----------------------------------------------------------------------
// <copyright file="TestBuiltinProbe.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

/// <summary>
/// Counts the entries into an engine's test builtins (D-17 (b)) and lets a step await one. The bridge calls
/// <see cref="Enter"/> first thing in every test builtin call; <c>engine.eval</c> <c>cancelWhenBuiltinEntered</c>
/// awaits <see cref="WhenEntered"/>, and <c>engine.evalMany</c> <c>cancelRatio</c> uses <see cref="WatchFlow"/>. A
/// harness type, so it crosses the product load context unchanged.
/// </summary>
public sealed class TestBuiltinProbe : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<string, long> entries;
    private readonly HashSet<string> blocking;
    private readonly List<Waiter> waiters = [];

    // The product runs each evaluation, and so each builtin call, under its caller's ExecutionContext.
    private readonly AsyncLocal<Action?> flowWatch = new();
    private bool closed;

    /// <summary>Initializes a probe for the test builtins <paramref name="names"/>.</summary>
    /// <param name="names">The test builtin names registered on the engine.</param>
    /// <param name="blocking">The names among <paramref name="names"/> whose behavior is <c>block</c>.</param>
    /// <exception cref="ArgumentException">A <paramref name="blocking"/> name is not in <paramref name="names"/>.</exception>
    public TestBuiltinProbe(IEnumerable<string> names, IEnumerable<string>? blocking = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        this.entries = names.ToDictionary(n => n, _ => 0L, StringComparer.Ordinal);
        this.blocking = new HashSet<string>(blocking ?? [], StringComparer.Ordinal);
        if (this.blocking.FirstOrDefault(b => !this.entries.ContainsKey(b)) is { } unknown)
        {
            throw new ArgumentException($"blocking builtin '{unknown}' is not a test builtin of this engine", nameof(blocking));
        }
    }

    /// <summary>Gets the test builtin names, in registration order.</summary>
    public IReadOnlyCollection<string> Names => this.entries.Keys;

    /// <summary>Gets the test builtins that wait until their evaluation is cancelled (<c>behavior: block</c>).</summary>
    public IReadOnlyCollection<string> Blocking => this.blocking;

    /// <summary>
    /// Calls <paramref name="onBlockingEntry"/> on every entry into a <see cref="Blocking"/> builtin made by an
    /// evaluation the calling async flow starts after this call, and by no other evaluation. The call is made on the
    /// evaluation's thread, before the builtin waits on its token.
    /// </summary>
    /// <param name="onBlockingEntry">The callback; must not throw.</param>
    public void WatchFlow(Action onBlockingEntry)
    {
        ArgumentNullException.ThrowIfNull(onBlockingEntry);
        this.flowWatch.Value = onBlockingEntry;
    }

    /// <summary>Returns whether <paramref name="name"/> is a test builtin of this engine.</summary>
    /// <param name="name">The builtin name.</param>
    public bool Contains(string name) => this.entries.ContainsKey(name);

    /// <summary>Records one entry into <paramref name="name"/> and releases the waiters it satisfies.</summary>
    /// <param name="name">The builtin name.</param>
    public void Enter(string name)
    {
        List<Waiter> released;
        lock (this.gate)
        {
            if (!this.entries.TryGetValue(name, out var count))
            {
                return;
            }

            this.entries[name] = ++count;
            released = this.waiters.FindAll(w => w.Name == name && count > w.After);
            this.waiters.RemoveAll(released.Contains);
        }

        released.ForEach(w => w.Signal.TrySetResult());
        if (this.blocking.Contains(name) && this.flowWatch.Value is { } watch)
        {
            watch();
        }
    }

    /// <summary>Returns how many times <paramref name="name"/> was entered; 0 for a name the probe does not know.</summary>
    /// <param name="name">The builtin name.</param>
    public long Entries(string name)
    {
        lock (this.gate)
        {
            return this.entries.GetValueOrDefault(name);
        }
    }

    /// <summary>
    /// Completes once <paramref name="name"/> has been entered more than <paramref name="after"/> times: with the
    /// default 0, on its first entry. Cancelled when <paramref name="cancellation"/> fires or the probe is disposed.
    /// </summary>
    /// <param name="name">A test builtin name of this engine.</param>
    /// <param name="after">The entry count to wait past.</param>
    /// <param name="cancellation">Stops the wait.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a test builtin of this engine.</exception>
    public Task WhenEntered(string name, long after = 0, CancellationToken cancellation = default)
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (this.gate)
        {
            if (!this.entries.TryGetValue(name, out var count))
            {
                throw new ArgumentException($"'{name}' is not a test builtin of this engine", nameof(name));
            }

            if (count > after)
            {
                return Task.CompletedTask;
            }

            if (this.closed)
            {
                return Task.FromCanceled(new CancellationToken(canceled: true));
            }

            this.waiters.Add(new Waiter(name, after, signal));
        }

        if (cancellation.CanBeCanceled)
        {
            var registration = cancellation.Register(() => this.Abandon(signal, cancellation));
            _ = signal.Task.ContinueWith(_ => registration.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        return signal.Task;
    }

    /// <summary>Closes the probe: every pending <see cref="WhenEntered"/> is cancelled and no new wait is accepted.</summary>
    public void Dispose()
    {
        List<Waiter> pending;
        lock (this.gate)
        {
            this.closed = true;
            pending = [.. this.waiters];
            this.waiters.Clear();
        }

        pending.ForEach(w => w.Signal.TrySetCanceled());
    }

    private void Abandon(TaskCompletionSource signal, CancellationToken cancellation)
    {
        lock (this.gate)
        {
            this.waiters.RemoveAll(w => w.Signal == signal);
        }

        signal.TrySetCanceled(cancellation);
    }

    private sealed record Waiter(string Name, long After, TaskCompletionSource Signal);
}
