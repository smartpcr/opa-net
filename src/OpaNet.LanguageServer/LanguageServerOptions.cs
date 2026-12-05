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
    /// Gets the capabilities compilations target: the engine's supported profile (C-12), built by the host with
    /// <c>Capabilities.CreateSupported</c> from the Runtime builtin registry. This assembly cannot reference Runtime
    /// (architecture.md 2.9), and the full OPA profile is opt-in only (architecture.md 2.3.1), so there is no default.
    /// </summary>
    public required Capabilities Capabilities { get; init; }

    /// <summary>Gets how long the compiler waits after the last edit before running.</summary>
    public TimeSpan CompileDebounce { get; init; } = DefaultCompileDebounce;

    /// <summary>Gets the debounce clock; the system clock when <see langword="null"/>.</summary>
    public IDebounceScheduler? Scheduler { get; init; }

    /// <summary>Gets the meter the session records on; a session-owned <c>OpaNet.Rego.LanguageServer</c> meter when <see langword="null"/>.</summary>
    public Meter? Meter { get; init; }

    /// <summary>
    /// Gets extra JSON-RPC targets the session registers next to its own methods, before it starts listening. A host
    /// uses them for host-specific methods; their exceptions become JSON-RPC errors for that request only
    /// (architecture.md 1.1.1), except <see cref="SessionFaultException"/>, which also faults the session.
    /// </summary>
    public IReadOnlyList<object> AdditionalTargets { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the block canvas methods (<c>rego/blockModel</c>, <c>rego/applyBlockEdit</c>)
    /// are served (default <see langword="true"/>). The value is advertised as <c>experimental.canvasEnabled</c> in the
    /// <c>initialize</c> result so a designer falls back to text-only; when <see langword="false"/> both methods fail
    /// with <see cref="Protocol.LspErrorCodes.RequestFailed"/> (kill switch, architecture.md 6.2).
    /// </summary>
    public bool CanvasEnabled { get; init; } = true;
}
