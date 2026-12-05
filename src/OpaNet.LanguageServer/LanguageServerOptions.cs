// -----------------------------------------------------------------------
// <copyright file="LanguageServerOptions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer;

using System.Diagnostics.Metrics;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer.Analysis;

/// <summary>Host settings of a <see cref="LanguageServerSession"/>.</summary>
public sealed class LanguageServerOptions
{
    /// <summary>The default compile debounce (architecture.md 2.7).</summary>
    public static readonly TimeSpan DefaultCompileDebounce = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Gets the capabilities compilations target. Hosts pass the engine's supported profile (the Runtime registry's
    /// <c>Capabilities.CreateSupported</c>); this assembly cannot reference Runtime (architecture.md 2.9), so the
    /// default is the pinned OPA 1.23.0 profile.
    /// </summary>
    public Capabilities Capabilities { get; init; } = Capabilities.Opa_1_23_0;

    /// <summary>Gets how long the compiler waits after the last edit before running.</summary>
    public TimeSpan CompileDebounce { get; init; } = DefaultCompileDebounce;

    /// <summary>Gets the debounce clock; the system clock when <see langword="null"/>.</summary>
    public IDebounceScheduler? Scheduler { get; init; }

    /// <summary>Gets the meter the session records on; a session-owned <c>OpaNet.Rego.LanguageServer</c> meter when <see langword="null"/>.</summary>
    public Meter? Meter { get; init; }
}
