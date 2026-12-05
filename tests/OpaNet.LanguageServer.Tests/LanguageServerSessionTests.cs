// -----------------------------------------------------------------------
// <copyright file="LanguageServerSessionTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Diagnostics.Metrics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;
using StreamJsonRpc;
using StreamJsonRpc.Protocol;
using LspRange = OpaNet.Rego.LanguageServer.Protocol.Range;

/// <summary>Stage 6.1: session lifecycle, immediate syntax diagnostics and debounced compile diagnostics (P6-01..P6-04).</summary>
[TestClass]
public sealed class LanguageServerSessionTests
{
    private const string Uri = "file:///workspace/test/policy.rego";
    private static readonly TimeSpan Debounce = LanguageServerOptions.DefaultCompileDebounce;

    [TestMethod]
    public async Task Initialize_AdvertisesOnlyTheCommittedCapabilities()
    {
        await using var harness = LspTestHarness.Create();

        var result = await harness.InitializeAsync("broken-and-valid");

        var capabilities = result.GetProperty("capabilities");
        capabilities.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "textDocumentSync", "completionProvider", "hoverProvider", "signatureHelpProvider",
            "documentFormattingProvider", "documentRangeFormattingProvider", "documentSymbolProvider", "experimental");
        capabilities.GetProperty("experimental").EnumerateObject().Select(p => p.Name).Should().Equal("canvasEnabled");
        capabilities.GetProperty("experimental").GetProperty("canvasEnabled").GetBoolean().Should().BeTrue("the canvas is on unless the host turns it off");
        capabilities.GetProperty("textDocumentSync").GetProperty("change").GetInt32().Should().Be(2, "sync is incremental");
        harness.Session.Analyzer!.Workspace.DefaultRegoVersion.Should().Be(RegoVersion.V2);
        harness.Session.Analyzer.Workspace.Modules.Should().HaveCount(3);
        harness.Session.Analyzer.Workspace.DataFiles.Should().ContainSingle();
    }

    [TestMethod]
    public async Task Initialize_RejectsAnUnsupportedRegoVersion()
    {
        await using var harness = LspTestHarness.Create();

        var act = () => harness.InitializeAsync(defaultRegoVersion: 0);

        // StreamJsonRpc surfaces -32602 as RemoteMethodNotFoundException; the wire error code is what matters.
        (await act.Should().ThrowAsync<RemoteRpcException>()).Which.ErrorCode.Should().Be((JsonRpcErrorCode)LspErrorCodes.InvalidParams);
    }

    [TestMethod]
    public async Task DidChange_PublishesSyntaxDiagnosticsBeforeAnyDebounceTick()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package p\n\nallow := true\n");
        (await harness.NextDiagnosticsAsync()).Diagnostics.Should().BeEmpty();

        await harness.ChangeAsync(Uri, 2, new TextDocumentContentChangeEvent(Range(2, 0, 2, 13), "allow if {"));

        var published = await harness.NextDiagnosticsAsync();
        published.Uri.Should().Be(Uri);
        published.Version.Should().Be(2);
        published.Diagnostics.Should().ContainSingle().Which.Code.Should().Be(DiagnosticCodes.ParseError);
        harness.Session.Analyzer!.CompileCount.Should().Be(0, "the scheduler was never advanced");
        harness.Session.Documents!.TryGet(Uri, out var state).Should().BeTrue();
        state.SourceText.Text.Should().Be("package p\n\nallow if {\n");
    }

    [TestMethod]
    public async Task Debounce_CoalescesChangesAndCompilesOnlyTheLatestVersion()
    {
        await using var harness = LspTestHarness.Create();
        var lags = new List<double>();
        using var listener = Listen(harness.Meter, LanguageServerMetrics.DiagnosticsLag, lags);
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package p\n\nallow if input.x == 1\n");
        await harness.NextDiagnosticsAsync();

        await harness.ChangeAsync(Uri, 2, new TextDocumentContentChangeEvent(Range(2, 20, 2, 21), "2"));
        harness.Scheduler.Advance(TimeSpan.FromMilliseconds(100));
        await harness.ChangeAsync(Uri, 3, new TextDocumentContentChangeEvent(Range(2, 20, 2, 21), "y"));
        (await harness.NextDiagnosticsAsync()).Version.Should().Be(2);
        (await harness.NextDiagnosticsAsync()).Version.Should().Be(3);

        harness.Scheduler.Advance(Debounce);

        var analyzer = harness.Session.Analyzer!;
        analyzer.CompileCount.Should().Be(1);
        analyzer.LastCompiledVersions.Should().Equal(new Dictionary<string, int> { [Uri] = 3 });
        var compiled = await harness.NextDiagnosticsAsync();
        compiled.Version.Should().Be(3);
        compiled.Diagnostics.Should().ContainSingle().Which.Code.Should().Be(DiagnosticCodes.UnsafeVarError);
        harness.TryTakeDiagnostics(out _).Should().BeFalse("versions 1 and 2 were never compiled");
        lags.Should().Equal(350d);
        harness.Logs.Should().BeEmpty();
    }

    [TestMethod]
    public async Task CompileDiagnostics_RelabelAnUnsafeEmptySlot()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package p\n\nallow if input.user.role == __slot_3__\n");
        await harness.NextDiagnosticsAsync();

        harness.Scheduler.Advance(Debounce);

        var diagnostic = (await harness.NextDiagnosticsAsync()).Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Code.Should().Be(DiagnosticCodes.UnsafeVarError);
        diagnostic.Message.Should().Be(DiagnosticMapper.EmptySlotMessage);
        diagnostic.Range.Should().Be(Range(2, 28, 2, 38), "the range covers exactly __slot_3__");
    }

    [TestMethod]
    public async Task DidClose_ClearsDiagnostics()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package p\n\nallow if {\n");
        (await harness.NextDiagnosticsAsync()).Diagnostics.Should().NotBeEmpty();

        await harness.Client.NotifyWithParameterObjectAsync(
            "textDocument/didClose", new DidCloseTextDocumentParams(new TextDocumentIdentifier(Uri)));

        var cleared = await harness.NextDiagnosticsAsync();
        cleared.Diagnostics.Should().BeEmpty();
        cleared.Version.Should().BeNull();
        harness.Session.Documents!.Count.Should().Be(0);
    }

    [TestMethod]
    [DataRow(true, DisplayName = "didSave with text")]
    [DataRow(false, DisplayName = "didSave without text")]
    public async Task DidClose_KeepsTheSavedContentInTheWorkspace(bool includeText)
    {
        const string a = "file:///ws/a.rego";
        const string b = "file:///ws/b.rego";
        const string bText = "package b\n\nimport data.a\n\nv := a.f(1)\n";
        var loader = new InMemoryWorkspaceLoader(new WorkspaceFile(a, "package a\n\nf(x) := x\n"), new WorkspaceFile(b, bText));
        await using var harness = LspTestHarness.Create(loader);
        await harness.InitializeAsync("ws");
        await harness.OpenAsync(a, "package a\n\nf(x) := x\n");
        await harness.OpenAsync(b, bText);
        await harness.NextForAsync(b);
        harness.Scheduler.Advance(Debounce);
        (await harness.NextForAsync(b)).Diagnostics.Should().BeEmpty();

        const string arity2 = "package a\n\nf(x, y) := x\n";
        await harness.ChangeAsync(a, 2, new TextDocumentContentChangeEvent(null, arity2));
        await harness.Client.NotifyWithParameterObjectAsync(
            "textDocument/didSave", new DidSaveTextDocumentParams(new TextDocumentIdentifier(a), includeText ? arity2 : null));
        await harness.NextForAsync(a);
        await harness.NextForAsync(a);
        harness.Scheduler.Advance(Debounce);
        (await harness.NextForAsync(b)).Diagnostics.Should().ContainSingle().Which.Code.Should().Be(DiagnosticCodes.TypeError);

        await harness.Client.NotifyWithParameterObjectAsync(
            "textDocument/didClose", new DidCloseTextDocumentParams(new TextDocumentIdentifier(a)));
        (await harness.NextForAsync(a)).Diagnostics.Should().BeEmpty();
        harness.Scheduler.Advance(Debounce);

        (await harness.NextForAsync(b)).Diagnostics.Should().ContainSingle("the saved two-argument f stays in the workspace")
            .Which.Code.Should().Be(DiagnosticCodes.TypeError);
    }

    [TestMethod]
    public async Task CompileDiagnostics_UseTheSuppliedCapabilitiesProfile()
    {
        const string text = "package p\n\nh := crypto.sha256(\"x\")\n";

        await using var supported = LspTestHarness.Create();
        await supported.InitializeAsync();
        await supported.OpenAsync(Uri, text);
        await supported.NextDiagnosticsAsync();
        supported.Scheduler.Advance(Debounce);
        var diagnostic = (await supported.NextDiagnosticsAsync()).Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Code.Should().Be(DiagnosticCodes.TypeError);
        diagnostic.Message.Should().Contain("undefined function crypto.sha256");

        await using var full = LspTestHarness.Create(capabilities: Rego.Compiler.Capabilities.Opa_1_23_0);
        await full.InitializeAsync();
        await full.OpenAsync(Uri, text);
        await full.NextDiagnosticsAsync();
        full.Scheduler.Advance(Debounce);
        (await full.NextDiagnosticsAsync()).Diagnostics.Should().BeEmpty("the opted-in OPA profile declares crypto.sha256");
    }

    private static LspRange Range(int startLine, int startCharacter, int endLine, int endCharacter) =>
        new(new Position(startLine, startCharacter), new Position(endLine, endCharacter));

    private static MeterListener Listen(Meter meter, string instrument, List<double> into)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (i, l) =>
            {
                if (ReferenceEquals(i.Meter, meter) && i.Name == instrument)
                {
                    l.EnableMeasurementEvents(i);
                }
            },
        };
        listener.SetMeasurementEventCallback<double>((_, value, _, _) =>
        {
            lock (into)
            {
                into.Add(value);
            }
        });
        listener.Start();
        return listener;
    }
}
