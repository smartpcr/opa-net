// -----------------------------------------------------------------------
// <copyright file="LspTestHarness.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures;
using StreamJsonRpc;

/// <summary>
/// An LSP client connected to a <see cref="LanguageServerSession"/> over two in-memory <see cref="Pipe"/>s with
/// header-delimited framing, as on the wire (no socket). Published diagnostics arrive in order on a channel.
/// </summary>
internal sealed class LspTestHarness : IAsyncDisposable
{
    /// <summary>The longest a test waits for one server message.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly Channel<PublishDiagnosticsParams> diagnostics = Channel.CreateUnbounded<PublishDiagnosticsParams>();
    private readonly JsonRpc client;

    private LspTestHarness(IWorkspaceLoader loader, string meterName, Capabilities capabilities)
    {
        var toServer = new Pipe();
        var toClient = new Pipe();
        this.Scheduler = new FakeDebounceScheduler();
        this.Meter = new Meter(meterName);
        this.Session = LanguageServerSession.Start(
            new HeaderDelimitedMessageHandler(toClient.Writer, toServer.Reader, LanguageServerSession.CreateMessageFormatter()),
            loader,
            new LanguageServerOptions { Capabilities = capabilities, Scheduler = this.Scheduler, Meter = this.Meter });

        this.client = new JsonRpc(new HeaderDelimitedMessageHandler(toServer.Writer, toClient.Reader, LanguageServerSession.CreateMessageFormatter()))
        {
            SynchronizationContext = new LanguageServerSession.SerialSynchronizationContext(),
        };
        this.client.AddLocalRpcTarget(new ClientTarget(this.diagnostics.Writer, this.Logs));
        this.client.StartListening();
    }

    public LanguageServerSession Session { get; }

    public FakeDebounceScheduler Scheduler { get; }

    /// <summary>Gets the server's <c>window/logMessage</c> texts (compile failures).</summary>
    public ConcurrentQueue<string> Logs { get; } = new();

    public Meter Meter { get; }

    public JsonRpc Client => this.client;

    /// <summary>
    /// Gets the profile tests run with by default: a supported profile as a host would build it with
    /// <see cref="Capabilities.CreateSupported"/>, standing in for the Runtime registry (no <c>crypto.*</c> builtins).
    /// </summary>
    public static Capabilities SupportedProfile { get; } = Capabilities.CreateSupported(
        Capabilities.Opa_1_23_0.Builtins.Select(b => b.Name).Where(n => !n.StartsWith("crypto.", StringComparison.Ordinal)));

    /// <summary>Starts a harness; the meter name is unique so parallel tests never see each other's measurements.</summary>
    public static LspTestHarness Create(IWorkspaceLoader? loader = null, Capabilities? capabilities = null) =>
        new(loader ?? new FixtureWorkspaceLoader(), "OpaNet.LanguageServer.Tests." + Guid.NewGuid().ToString("N"), capabilities ?? SupportedProfile);

    public Task<JsonElement> InitializeAsync(string? workspaceId = null, int? defaultRegoVersion = 2) =>
        this.client.InvokeWithParameterObjectAsync<JsonElement>(
            "initialize",
            new InitializeParams(null, null, new InitializationOptions(workspaceId, defaultRegoVersion)));

    public Task OpenAsync(string uri, string text, int version = 1) =>
        this.client.NotifyWithParameterObjectAsync(
            "textDocument/didOpen", new DidOpenTextDocumentParams(new TextDocumentItem(uri, "rego", version, text)));

    public Task ChangeAsync(string uri, int version, params TextDocumentContentChangeEvent[] changes) =>
        this.client.NotifyWithParameterObjectAsync(
            "textDocument/didChange", new DidChangeTextDocumentParams(new VersionedTextDocumentIdentifier(uri, version), changes));

    /// <summary>Sends a request; the server handles it after every notification sent before it.</summary>
    public Task<T> RequestAsync<T>(string method, object request) => this.client.InvokeWithParameterObjectAsync<T>(method, request);

    /// <summary>Waits for the next published diagnostics.</summary>
    public async Task<PublishDiagnosticsParams> NextDiagnosticsAsync()
    {
        using var cts = new CancellationTokenSource(Timeout);
        return await this.diagnostics.Reader.ReadAsync(cts.Token);
    }

    /// <summary>Waits for the next published diagnostics of <paramref name="uri"/>, skipping other documents.</summary>
    public async Task<PublishDiagnosticsParams> NextForAsync(string uri)
    {
        while (true)
        {
            var published = await this.NextDiagnosticsAsync();
            if (published.Uri == uri)
            {
                return published;
            }
        }
    }

    /// <summary>Returns a publish that has already arrived, without waiting.</summary>
    public bool TryTakeDiagnostics(out PublishDiagnosticsParams? published) => this.diagnostics.Reader.TryRead(out published);

    public async ValueTask DisposeAsync()
    {
        this.client.Dispose();
        await this.Session.DisposeAsync();
        this.Meter.Dispose();
    }

    private sealed class ClientTarget(ChannelWriter<PublishDiagnosticsParams> writer, ConcurrentQueue<string> logs)
    {
        [JsonRpcMethod("textDocument/publishDiagnostics", UseSingleObjectParameterDeserialization = true)]
        public void PublishDiagnostics(PublishDiagnosticsParams published) => writer.TryWrite(published);

        [JsonRpcMethod("window/logMessage", UseSingleObjectParameterDeserialization = true)]
        public void LogMessage(LogMessageParams message) => logs.Enqueue(message.Message);
    }
}

/// <summary>A manual clock: callbacks run on the test thread inside <see cref="Advance"/>, never on a timer.</summary>
internal sealed class FakeDebounceScheduler : IDebounceScheduler
{
    private readonly object gate = new();
    private readonly List<Entry> entries = [];
    private DateTimeOffset now = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public DateTimeOffset UtcNow
    {
        get
        {
            lock (this.gate)
            {
                return this.now;
            }
        }
    }

    /// <summary>Gets the number of callbacks scheduled and not yet run or cancelled.</summary>
    public int Pending
    {
        get
        {
            lock (this.gate)
            {
                return this.entries.Count(e => !e.Cancelled);
            }
        }
    }

    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        lock (this.gate)
        {
            var entry = new Entry(this.now + delay, callback);
            this.entries.Add(entry);
            return entry;
        }
    }

    /// <summary>Moves the clock forward and runs every due, uncancelled callback in due order.</summary>
    public void Advance(TimeSpan delta)
    {
        List<Entry> due;
        lock (this.gate)
        {
            this.now += delta;
            due = [.. this.entries.Where(e => e.Due <= this.now).OrderBy(e => e.Due)];
            this.entries.RemoveAll(due.Contains);
        }

        foreach (var entry in due.Where(e => !e.Cancelled))
        {
            entry.Callback();
        }
    }

    private sealed class Entry(DateTimeOffset due, Action callback) : IDisposable
    {
        public DateTimeOffset Due => due;

        public Action Callback => callback;

        public bool Cancelled { get; private set; }

        public void Dispose() => this.Cancelled = true;
    }
}

/// <summary>A workspace of in-memory modules, whatever the id.</summary>
internal sealed class InMemoryWorkspaceLoader(params WorkspaceFile[] modules) : IWorkspaceLoader
{
    /// <summary>Gets the workspace schemas.</summary>
    public SchemaSet? Schemas { get; init; }

    public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new WorkspaceContent(modules, [], this.Schemas));
}

/// <summary>Loads a fixture workspace embedded under <c>Fixtures/&lt;workspaceId&gt;/</c>; an unknown or null id is empty.</summary>
internal sealed class FixtureWorkspaceLoader : IWorkspaceLoader
{
    public static string UriOf(string workspaceId, string file) => $"file:///workspace/{workspaceId}/{file}";

    public static IReadOnlyList<(string Uri, string Text)> Files(string workspaceId)
    {
        var assembly = typeof(FixtureWorkspaceLoader).Assembly;
        var prefix = $"Fixtures/{workspaceId}/";
        return [.. assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n => (UriOf(workspaceId, n[prefix.Length..]), Normalize(EmbeddedResources.ReadText(assembly, n))))];
    }

    public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        if (workspaceId is null)
        {
            return ValueTask.FromResult(WorkspaceContent.Empty);
        }

        var files = Files(workspaceId);
        var schemaUri = UriOf(workspaceId, "schema/input.json");
        SchemaSet? schemas = null;
        if (files.FirstOrDefault(f => f.Uri == schemaUri) is { Text: { } schemaText })
        {
            // As `opa --schema input.json`: the input schema sits at the schema root.
            schemas = new SchemaSet();
            schemas.Add("schema", schemaText);
        }

        return ValueTask.FromResult(new WorkspaceContent(
            [.. files.Where(f => f.Uri.EndsWith(".rego", StringComparison.Ordinal)).Select(f => new WorkspaceFile(f.Uri, f.Text))],
            [.. files.Where(f => f.Uri.EndsWith(".json", StringComparison.Ordinal) && f.Uri != schemaUri).Select(f => new WorkspaceFile(f.Uri, f.Text))],
            schemas));
    }

    // Checkouts may convert fixtures to CRLF; positions in snapshots assume '\n'.
    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
