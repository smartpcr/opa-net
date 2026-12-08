// -----------------------------------------------------------------------
// <copyright file="OpaNetExtension.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using Bdd.Suite.Extensions;

/// <summary>
/// OpaNet's extension of the suite runtime (Smartpcr.BddSuite, namespace Bdd.Suite): every action
/// tests/bdd/schema/actions.catalog.yaml declares, by name. The runtime supplies core.* and wait.
/// One line per action, <c>["name"] = Handler,</c>: the shape the Suite Authoring extension reads for
/// navigation, hover and the binding table. Every handler is a stub that throws
/// <see cref="NotImplementedException"/> until its action is implemented.
/// </summary>
public sealed class OpaNetExtension : IExtension
{
    private static readonly Dictionary<string, Func<ActionRequest, object?>> Handlers = new(StringComparer.Ordinal)
    {
        ["fixture.workspace"] = OpaNetActions.FixtureWorkspace,
        ["fixture.writeFiles"] = OpaNetActions.FixtureWriteFiles,
        ["fixture.copy"] = OpaNetActions.FixtureCopy,
        ["fixture.keys"] = OpaNetActions.FixtureKeys,
        ["fixture.certificates"] = OpaNetActions.FixtureCertificates,
        ["fixture.generate"] = OpaNetActions.FixtureGenerate,
        ["fixture.jwt"] = OpaNetActions.FixtureJwt,
        ["fixture.patchJson"] = OpaNetActions.FixturePatchJson,

        ["fs.read"] = OpaNetActions.FileSystemRead,
        ["fs.list"] = OpaNetActions.FileSystemList,
        ["fs.mutate"] = OpaNetActions.FileSystemMutate,

        ["engine.build"] = OpaNetActions.EngineBuild,
        ["engine.eval"] = OpaNetActions.EngineEval,
        ["engine.evalMany"] = OpaNetActions.EngineEvalMany,
        ["engine.inspect"] = OpaNetActions.EngineInspect,
        ["engine.dispose"] = OpaNetActions.EngineDispose,

        ["compile.check"] = OpaNetActions.CompileCheck,

        ["syntax.parse"] = OpaNetActions.SyntaxParse,
        ["syntax.format"] = OpaNetActions.SyntaxFormat,

        ["conformance.run"] = OpaNetActions.ConformanceRun,

        ["golden.compare"] = OpaNetActions.GoldenCompare,

        ["cli.run"] = OpaNetActions.CliRun,
        ["cli.start"] = OpaNetActions.CliStart,
        ["cli.output"] = OpaNetActions.CliOutput,
        ["cli.stop"] = OpaNetActions.CliStop,

        ["tool.install"] = OpaNetActions.ToolInstall,
        ["tool.run"] = OpaNetActions.ToolRun,
        ["tool.uninstall"] = OpaNetActions.ToolUninstall,

        ["store.create"] = OpaNetActions.StoreCreate,
        ["store.transact"] = OpaNetActions.StoreTransact,
        ["store.contend"] = OpaNetActions.StoreContend,

        ["bundle.write"] = OpaNetActions.BundleWrite,
        ["bundle.read"] = OpaNetActions.BundleRead,
        ["bundle.sign"] = OpaNetActions.BundleSign,
        ["bundle.applyDelta"] = OpaNetActions.BundleApplyDelta,

        ["httpstub.start"] = OpaNetActions.HttpStubStart,
        ["httpstub.requests"] = OpaNetActions.HttpStubRequests,
        ["httpstub.update"] = OpaNetActions.HttpStubUpdate,

        ["host.start"] = OpaNetActions.HostStart,
        ["host.request"] = OpaNetActions.HostRequest,
        ["host.lsp"] = OpaNetActions.HostLsp,
        ["host.stop"] = OpaNetActions.HostStop,

        ["telemetry.listen"] = OpaNetActions.TelemetryListen,
        ["telemetry.collect"] = OpaNetActions.TelemetryCollect,

        ["server.start"] = OpaNetActions.ServerStart,
        ["server.request"] = OpaNetActions.ServerRequest,
        ["server.signal"] = OpaNetActions.ServerSignal,
        ["server.logs"] = OpaNetActions.ServerLogs,

        ["container.start"] = OpaNetActions.ContainerStart,
        ["container.exec"] = OpaNetActions.ContainerExec,

        ["load.run"] = OpaNetActions.LoadRun,

        ["bench.run"] = OpaNetActions.BenchRun,

        ["fuzz.run"] = OpaNetActions.FuzzRun,

        ["repo.check"] = OpaNetActions.RepositoryCheck,
    };

    /// <inheritdoc/>
    public string Name => "opanet";

    /// <summary>Gets every action this extension implements, sorted by name.</summary>
    public IReadOnlyList<ActionRegistration> Actions { get; } = Handlers
        .OrderBy(entry => entry.Key, StringComparer.Ordinal)
        .Select(entry => new ActionRegistration(entry.Key, entry.Value))
        .ToList();
}
