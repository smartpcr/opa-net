// -----------------------------------------------------------------------
// <copyright file="IDebounceScheduler.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Analysis;

/// <summary>
/// The clock and timer behind the compile debounce (architecture.md 2.7). Injected so tests drive the 250 ms window
/// with a fake and never touch the real clock (architecture.md 9.2 rule 5).
/// </summary>
public interface IDebounceScheduler
{
    /// <summary>Gets the current time, used for the <c>opanet.lsp.diagnostics.lag</c> measurement.</summary>
    DateTimeOffset UtcNow { get; }

    /// <summary>Runs <paramref name="callback"/> once after <paramref name="delay"/>.</summary>
    /// <param name="delay">The delay.</param>
    /// <param name="callback">The work; it may run on any thread.</param>
    /// <returns>A handle whose disposal cancels the callback if it has not started.</returns>
    IDisposable Schedule(TimeSpan delay, Action callback);
}

/// <summary>The production scheduler over a <see cref="TimeProvider"/> (the system clock by default).</summary>
public sealed class TimeProviderDebounceScheduler : IDebounceScheduler
{
    private readonly TimeProvider timeProvider;

    /// <summary>Initializes a new instance of the <see cref="TimeProviderDebounceScheduler"/> class.</summary>
    /// <param name="timeProvider">The time source; <see cref="TimeProvider.System"/> when null.</param>
    public TimeProviderDebounceScheduler(TimeProvider? timeProvider = null)
    {
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public DateTimeOffset UtcNow => this.timeProvider.GetUtcNow();

    /// <inheritdoc/>
    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.timeProvider.CreateTimer(_ => callback(), null, delay, Timeout.InfiniteTimeSpan);
    }
}
