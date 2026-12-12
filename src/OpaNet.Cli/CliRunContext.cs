// -----------------------------------------------------------------------
// <copyright file="CliRunContext.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using System.Collections.ObjectModel;
using NodaTime;
using OpaNet.Rego.Runtime;

/// <summary>
/// Everything one <see cref="CliApp.Run(string[], CliRunContext)"/> may read from its surroundings (AD-10): the
/// console, the file system, standard input, the environment, the builtin services and registry edits, the clock and
/// cancellation. A run reads nothing else: it never reads the process environment or the real clock unless the
/// context carries them, as the three-argument <see cref="CliApp.Run(string[], IConsole, IFileSystemView)"/> does.
/// </summary>
/// <param name="Console">Receives standard output and error.</param>
/// <param name="Files">The file system every path resolves against.</param>
public sealed record CliRunContext(IConsole Console, IFileSystemView Files)
{
    /// <summary>Gets the environment an empty <see cref="Environment"/> starts from: no variables.</summary>
    public static IReadOnlyDictionary<string, string> EmptyEnvironment { get; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>Gets standard output and error.</summary>
    public IConsole Console { get; init; } = Console ?? throw new ArgumentNullException(nameof(Console));

    /// <summary>Gets the file system every path resolves against.</summary>
    public IFileSystemView Files { get; init; } = Files ?? throw new ArgumentNullException(nameof(Files));

    /// <summary>Gets standard input, or <see langword="null"/> when the run has none.</summary>
    public TextReader? Stdin { get; init; }

    /// <summary>
    /// Gets the environment variables the run sees (default <see cref="EmptyEnvironment"/>). Every environment read of
    /// a run goes through this map, never through the process environment.
    /// </summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = EmptyEnvironment;

    /// <summary>
    /// Gets the builtin services (clock, random source, network and print seams) of every engine the run builds;
    /// <see langword="null"/> means <see cref="BuiltinServices.Default"/> with its clock read from
    /// <see cref="TimeProvider"/>. When set, these services win over <see cref="TimeProvider"/> for builtins.
    /// </summary>
    public BuiltinServices? Services { get; init; }

    /// <summary>Gets a callback that edits the builtin registry of every engine the run builds (add, replace or remove implementations).</summary>
    public Action<IBuiltinRegistryBuilder>? ConfigureBuiltins { get; init; }

    /// <summary>Gets the clock of the run (default <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Gets the token that cancels the run. A command observes it before it starts, between the files it reads or
    /// writes and during evaluation; a cancelled run writes <c>error: cancelled</c> to standard error and exits with
    /// <see cref="ExitCodes.Cancelled"/>. Output written before the cancellation is kept.
    /// </summary>
    public CancellationToken Cancellation { get; init; }

    /// <summary>Returns the builtin services of the run's engines: <see cref="Services"/>, else the defaults on <see cref="TimeProvider"/>.</summary>
    internal BuiltinServices ResolveBuiltinServices()
    {
        if (this.Services is { } services)
        {
            return services;
        }

        return ReferenceEquals(this.TimeProvider, TimeProvider.System)
            ? BuiltinServices.Default
            : BuiltinServices.Default with { Clock = new TimeProviderClock(this.TimeProvider) };
    }

    /// <summary>A NodaTime clock over a <see cref="System.TimeProvider"/>.</summary>
    private sealed class TimeProviderClock(TimeProvider provider) : IClock
    {
        public Instant GetCurrentInstant() => Instant.FromDateTimeOffset(provider.GetUtcNow());
    }
}
