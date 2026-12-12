// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using System.Collections.Frozen;
using Bdd.Suite.Actions;
using OpaNet.Acceptance.Support;

/// <summary>The handlers of the actions tests/bdd/schema/actions.catalog.yaml declares, one partial file per group.</summary>
public static partial class OpaNetActions
{
    /// <summary>
    /// Gets the actions whose handlers are implemented; every other handler is still a stub that throws
    /// <see cref="NotImplementedException"/>. The activation guard reads it to refuse an <c>active</c> case that
    /// reaches a stub.
    /// </summary>
    public static IReadOnlySet<string> Implemented { get; } = new[]
    {
        "bench.run",
        "bundle.applyDelta",
        "bundle.read",
        "bundle.sign",
        "bundle.write",
        "case.begin",
        "case.end",
        "cli.output",
        "cli.run",
        "cli.start",
        "cli.stop",
        "compile.check",
        "conformance.run",
        "engine.build",
        "engine.dispose",
        "engine.eval",
        "engine.evalMany",
        "engine.inspect",
        "fixture.certificates",
        "fixture.copy",
        "fixture.generate",
        "fixture.jwt",
        "fixture.keys",
        "fixture.patchJson",
        "fixture.workspace",
        "fixture.writeFiles",
        "fs.list",
        "fs.mutate",
        "fs.read",
        "fuzz.run",
        "golden.compare",
        "host.lsp",
        "host.request",
        "host.start",
        "host.stop",
        "httpstub.requests",
        "httpstub.start",
        "httpstub.update",
        "repo.check",
        "store.contend",
        "store.create",
        "store.transact",
        "syntax.format",
        "syntax.parse",
        "telemetry.collect",
        "telemetry.listen",
        "tool.install",
        "tool.run",
        "tool.uninstall",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Runs <paramref name="body"/> under the handler error model (<see cref="HandlerErrors.Run"/>): an unexpected
    /// exception becomes a failed step whose message names the action, and cancellation of the step's token a
    /// timed-out step, so the runtime's report says which action broke and why.
    /// </summary>
    private static object? Invoke(ActionRequest request, Func<object?> body) => HandlerErrors.Run(request, body);
}
