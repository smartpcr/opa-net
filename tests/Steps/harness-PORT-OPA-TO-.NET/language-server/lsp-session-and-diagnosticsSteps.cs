// -----------------------------------------------------------------------
// <copyright file="lsp-session-and-diagnosticsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.language_server;

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures;
using Reqnroll;
using StreamJsonRpc;
using LspRange = OpaNet.Rego.LanguageServer.Protocol.Range;

/// <summary>
/// Step definitions for <c>lsp-session-and-diagnostics.feature</c> (Stage 6.1). Each scenario starts a
/// <see cref="LanguageServerSession"/> and an LSP client over two in-memory <see cref="Pipe"/>s with header-delimited
/// framing (no socket); the 250 ms compile debounce runs on <see cref="ManualDebounceScheduler"/>, so the real clock
/// is never involved. Compiles are counted from the session's <c>opanet.lsp.diagnostics.lag</c> histogram (one
/// measurement per published compile). The A13 fixture workspace and its committed snapshot are the ones under
/// <c>tests/OpaNet.LanguageServer.Tests</c>, embedded here by link under the <c>lsp/</c> prefix.
/// </summary>
[Binding]
public sealed class LspSessionAndDiagnosticsSteps : IAsyncDisposable
{
    private const string ResourcePrefix = "lsp/";

    private static readonly TimeSpan MessageTimeout = TimeSpan.FromSeconds(30);

    private static readonly Assembly ThisAssembly = typeof(LspSessionAndDiagnosticsSteps).Assembly;

    // A supported profile as a host would build it from the Runtime registry (no crypto.* builtins), as the impl tests do.
    private static readonly Capabilities SupportedProfile = Capabilities.CreateSupported(
        Capabilities.Opa_1_23_0.Builtins.Select(b => b.Name).Where(n => !n.StartsWith("crypto.", StringComparison.Ordinal)));

    private readonly IReqnrollOutputHelper output;
    private readonly Channel<PublishDiagnosticsParams> inbox = Channel.CreateUnbounded<PublishDiagnosticsParams>();
    private readonly ConcurrentQueue<PublishDiagnosticsParams> received = new();
    private readonly ConcurrentQueue<string> logs = new();
    private readonly ManualDebounceScheduler scheduler = new();
    private readonly Dictionary<string, string> texts = new(StringComparer.Ordinal);

    private Meter? meter;
    private MeterListener? listener;
    private LanguageServerSession? session;
    private JsonRpc? client;
    private int compiles;
    private string? workspaceId;
    private PublishDiagnosticsParams? last;
    private IReadOnlyList<(string Uri, string Text)> fixtureModules = [];
    private SortedDictionary<string, PublishDiagnosticsParams>? latest;

    public LspSessionAndDiagnosticsSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private JsonRpc Client => this.client ?? throw new InvalidOperationException("No session was started.");

    private PublishDiagnosticsParams Last => this.last ?? throw new InvalidOperationException("No publishDiagnostics was taken.");

    // ---------------- session setup ----------------
    [Given(@"^an initialized language server session over an in-memory pipe with a fake debounce scheduler$")]
    public async Task GivenInitializedSession()
    {
        this.Start(new InMemoryWorkspaceLoader());
        await this.InitializeAsync(null);
    }

    [Given(@"^a language server session initialized on the embedded fixture workspace ""([^""]+)""$")]
    public async Task GivenFixtureSession(string id)
    {
        this.workspaceId = id;
        this.fixtureModules = [.. FixtureFiles(id).Where(f => f.Uri.EndsWith(".rego", StringComparison.Ordinal))];
        this.fixtureModules.Should().NotBeEmpty("the fixture workspace '{0}' must be embedded", id);
        this.Start(new FixtureWorkspaceLoader());
        await this.InitializeAsync(id);
    }

    [Given(@"^the document ""([^""]+)"" is open at version (\d+) with the text:$")]
    public async Task GivenOpenDocument(string uri, int version, string text)
    {
        await this.OpenAsync(uri, version, Normalize(text));
        var syntax = await this.NextForAsync(uri);
        syntax.Version.Should().Be(version, "didOpen publishes the syntax diagnostics of the opened version");
    }

    // ---------------- editing ----------------
    [When(@"^a didChange for version (\d+) replaces line (\d+) with ""([^""]*)""$")]
    public async Task WhenChangeLine(int version, int line, string replacement)
    {
        var uri = this.texts.Keys.Single();
        var lines = this.texts[uri].Split('\n');
        lines.Length.Should().BeGreaterThanOrEqualTo(line, "line {0} must exist", line);
        var range = new LspRange(new Position(line - 1, 0), new Position(line - 1, lines[line - 1].Length));
        lines[line - 1] = replacement;
        this.texts[uri] = string.Join('\n', lines);
        await this.ChangeAsync(uri, version, new TextDocumentContentChangeEvent(range, replacement));
    }

    [When(@"^a didChange for version (\d+) replaces the whole text with:$")]
    public async Task WhenChangeWhole(int version, string text)
    {
        var uri = this.texts.Keys.Single();
        this.texts[uri] = Normalize(text);
        await this.ChangeAsync(uri, version, new TextDocumentContentChangeEvent(null, this.texts[uri]));
    }

    [When(@"^the syntax diagnostics for versions (\d+) and (\d+) have been published$")]
    public async Task WhenSyntaxPublished(int first, int second)
    {
        var uri = this.texts.Keys.Single();
        foreach (var version in new[] { first, second })
        {
            var published = await this.NextForAsync(uri);
            published.Version.Should().Be(version, "every didChange publishes its syntax diagnostics in order");
            published.Diagnostics.Should().BeEmpty("version {0} parses cleanly and no compile has run yet", version);
        }
    }

    [When(@"^every ""\.rego"" file of the fixture workspace is opened$")]
    public async Task WhenEveryFixtureFileOpened()
    {
        foreach (var (uri, text) in this.fixtureModules)
        {
            await this.OpenAsync(uri, 1, text);
            var syntax = await this.NextDiagnosticsAsync();
            syntax.Uri.Should().Be(uri, "each didOpen publishes its own syntax diagnostics before the next open");
        }
    }

    // ---------------- debounce clock ----------------
    [When(@"^the fake debounce scheduler is advanced by (\d+) ms$")]
    public void WhenAdvanced(int milliseconds) => this.scheduler.Advance(TimeSpan.FromMilliseconds(milliseconds));

    [When(@"^the fake debounce scheduler is drained$")]
    public async Task WhenDrained()
    {
        this.scheduler.Pending.Should().BeGreaterThan(0, "opening the files schedules a compile");
        while (this.scheduler.Pending > 0)
        {
            this.scheduler.Advance(LanguageServerOptions.DefaultCompileDebounce);
        }

        this.latest = new SortedDictionary<string, PublishDiagnosticsParams>(StringComparer.Ordinal);
        for (var i = 0; i < this.fixtureModules.Count; i++)
        {
            var published = await this.NextDiagnosticsAsync();
            this.latest[published.Uri] = published;
        }

        this.latest.Keys.Should().BeEquivalentTo(this.fixtureModules.Select(m => m.Uri), "the compile publishes once per open document");
    }

    // ---------------- assertions ----------------
    [Then(@"^a publishDiagnostics for ""([^""]+)"" version (\d+) arrives before the debounce clock is advanced$")]
    public async Task ThenImmediatePublish(string uri, int version)
    {
        this.last = await this.NextForAsync(uri);
        this.last.Version.Should().Be(version);
        this.scheduler.AdvanceCount.Should().Be(0, "the syntax publish must not wait for any debounce tick");
        this.scheduler.UtcNow.Should().Be(ManualDebounceScheduler.Epoch);
    }

    [Then(@"^that publish holds exactly (\d+) diagnostics? with code ""([^""]+)""$")]
    public void ThenPublishHoldsCode(int count, string code)
    {
        this.Last.Diagnostics.Should().HaveCount(count, Describe(this.Last));
        this.Last.Diagnostics.Should().OnlyContain(d => d.Code == code && d.Severity == 1 && d.Source == DiagnosticMapper.Source);
    }

    [Then(@"^that publish holds exactly (\d+) diagnostics? with code ""([^""]+)"" and message ""([^""]+)""$")]
    public void ThenPublishHoldsCodeAndMessage(int count, string code, string message)
    {
        this.ThenPublishHoldsCode(count, code);
        this.Last.Diagnostics.Should().OnlyContain(d => d.Message == message, Describe(this.Last));
    }

    [Then(@"^the compiler has run (\d+) times? and (\d+) compiles? (?:is|are) pending on the debounce scheduler$")]
    public void ThenCompilesAndPending(int runs, int pending)
    {
        this.ThenCompiles(runs);
        this.scheduler.Pending.Should().Be(pending);
    }

    [Then(@"^the compiler has run (\d+) times?$")]
    public void ThenCompiles(int runs) =>
        Volatile.Read(ref this.compiles).Should().Be(runs, "one opanet.lsp.diagnostics.lag measurement is recorded per compile");

    [Then(@"^the next publishDiagnostics for ""([^""]+)"" is for version (\d+)$")]
    public async Task ThenNextIsVersion(string uri, int version)
    {
        this.last = await this.NextForAsync(uri);
        this.last.Version.Should().Be(version, Describe(this.last));
    }

    [Then(@"^no publish mentions ""([^""]+)""$")]
    public void ThenNoPublishMentions(string text) =>
        this.received.SelectMany(p => p.Diagnostics).Should().NotContain(d => d.Message.Contains(text, StringComparison.Ordinal));

    [Then(@"^no further publishDiagnostics arrives and nothing is pending on the debounce scheduler$")]
    public async Task ThenNothingFurther()
    {
        this.scheduler.Pending.Should().Be(0);

        // The session sends notifications in order on one queue, so a sentinel open's publish being next proves no
        // other publish (for instance a late compile of version 2) was queued before it.
        const string sentinel = "file:///workspace/e2e/sentinel.rego";
        await this.OpenAsync(sentinel, 1, "package sentinel\n");
        var next = await this.NextDiagnosticsAsync();
        next.Uri.Should().Be(sentinel, "no publish may be queued after the coalesced compile, but got {0}", Describe(next));
        this.ThenCompiles(1);
    }

    [Then(@"^that diagnostic's range covers exactly the text ""([^""]+)""$")]
    public void ThenRangeCovers(string expected)
    {
        var diagnostic = this.Last.Diagnostics.Single();
        var lines = this.texts[this.Last.Uri].Split('\n');
        var range = diagnostic.Range;
        range.Start.Line.Should().Be(range.End.Line, "the slot sits on one line");
        lines[range.Start.Line][range.Start.Character..range.End.Character].Should().Be(expected);
    }

    [Then(@"^the latest publishDiagnostics per document equal the committed snapshot ""([^""]+)""$")]
    public void ThenSnapshot(string snapshot)
    {
        var latest = this.latest ?? throw new InvalidOperationException("The scheduler was not drained.");
        var actual = JsonSerializer.Serialize(latest.Values, LspJson.Create(writeIndented: true)) + "\n";
        this.output.WriteLine(actual);
        SnapshotAssert.MatchesEmbedded(ThisAssembly, $"{ResourcePrefix}Snapshots/{snapshot}", actual);
    }

    [Then(@"^the server logged no compile failure$")]
    public void ThenNoLogs() => this.logs.Should().BeEmpty();

    // ---------------- lifecycle ----------------
    [AfterScenario]
    public async Task AfterScenario() => await this.DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        this.client?.Dispose();
        this.client = null;
        if (this.session is { } session)
        {
            this.session = null;
            await session.DisposeAsync();
        }

        this.listener?.Dispose();
        this.listener = null;
        this.meter?.Dispose();
        this.meter = null;
    }

    private void Start(IWorkspaceLoader loader)
    {
        // A unique meter per scenario so parallel scenarios never count each other's compiles.
        var meter = this.meter = new Meter("Forge.E2E.LanguageServer." + Guid.NewGuid().ToString("N"));
        this.listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (ReferenceEquals(instrument.Meter, meter) && instrument.Name == LanguageServerMetrics.DiagnosticsLag)
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        this.listener.SetMeasurementEventCallback<double>((_, _, _, _) => Interlocked.Increment(ref this.compiles));
        this.listener.Start();

        var toServer = new Pipe();
        var toClient = new Pipe();
        this.session = LanguageServerSession.Start(
            new HeaderDelimitedMessageHandler(toClient.Writer, toServer.Reader, LanguageServerSession.CreateMessageFormatter()),
            loader,
            new LanguageServerOptions { Capabilities = SupportedProfile, Scheduler = this.scheduler, Meter = meter });

        this.client = new JsonRpc(new HeaderDelimitedMessageHandler(toServer.Writer, toClient.Reader, LanguageServerSession.CreateMessageFormatter()))
        {
            // Notifications are handed to the client target one at a time in arrival order.
            SynchronizationContext = new SerialSynchronizationContext(),
        };
        this.client.AddLocalRpcTarget(new ClientTarget(this));
        this.client.StartListening();
    }

    private async Task InitializeAsync(string? id)
    {
        var result = await this.Client.InvokeWithParameterObjectAsync<JsonElement>(
            "initialize", new InitializeParams(null, null, new InitializationOptions(id, 2)));
        result.GetProperty("capabilities").GetProperty("textDocumentSync").GetProperty("change").GetInt32()
            .Should().Be(2, "the server advertises incremental sync");
        await this.Client.NotifyWithParameterObjectAsync("initialized", new { });
    }

    private Task OpenAsync(string uri, int version, string text)
    {
        this.texts[uri] = text;
        return this.Client.NotifyWithParameterObjectAsync(
            "textDocument/didOpen", new DidOpenTextDocumentParams(new TextDocumentItem(uri, "rego", version, text)));
    }

    private Task ChangeAsync(string uri, int version, TextDocumentContentChangeEvent change) =>
        this.Client.NotifyWithParameterObjectAsync(
            "textDocument/didChange", new DidChangeTextDocumentParams(new VersionedTextDocumentIdentifier(uri, version), [change]));

    private async Task<PublishDiagnosticsParams> NextDiagnosticsAsync()
    {
        using var cts = new CancellationTokenSource(MessageTimeout);
        try
        {
            var published = await this.inbox.Reader.ReadAsync(cts.Token);
            this.output.WriteLine($"publish {Describe(published)}");
            return published;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"No publishDiagnostics within {MessageTimeout}; server logs: [{string.Join(" | ", this.logs)}]");
        }
    }

    private async Task<PublishDiagnosticsParams> NextForAsync(string uri)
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

    private static string Describe(PublishDiagnosticsParams p) =>
        $"{p.Uri} v{p.Version}: [{string.Join("; ", p.Diagnostics.Select(d => $"{d.Code} '{d.Message}' {d.Range.Start.Line}:{d.Range.Start.Character}-{d.Range.End.Line}:{d.Range.End.Character}"))}]";

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static IReadOnlyList<(string Uri, string Text)> FixtureFiles(string id)
    {
        var prefix = $"{ResourcePrefix}Fixtures/{id}/";
        return [.. ThisAssembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n => ($"file:///workspace/{id}/{n[prefix.Length..]}", Normalize(EmbeddedResources.ReadText(ThisAssembly, n))))];
    }

    private sealed class ClientTarget(LspSessionAndDiagnosticsSteps owner)
    {
        [JsonRpcMethod("textDocument/publishDiagnostics", UseSingleObjectParameterDeserialization = true)]
        public void PublishDiagnostics(PublishDiagnosticsParams published)
        {
            owner.received.Enqueue(published);
            owner.inbox.Writer.TryWrite(published);
        }

        [JsonRpcMethod("window/logMessage", UseSingleObjectParameterDeserialization = true)]
        public void LogMessage(LogMessageParams message) => owner.logs.Enqueue(message.Message);
    }

    /// <summary>A workspace with no files; documents arrive through <c>didOpen</c>.</summary>
    private sealed class InMemoryWorkspaceLoader : IWorkspaceLoader
    {
        public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(WorkspaceContent.Empty);
    }

    /// <summary>Loads the embedded <c>lsp/Fixtures/&lt;id&gt;/</c> workspace: <c>.rego</c> modules and <c>.json</c> data.</summary>
    private sealed class FixtureWorkspaceLoader : IWorkspaceLoader
    {
        public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(workspaceId);
            var files = FixtureFiles(workspaceId);
            return ValueTask.FromResult(new WorkspaceContent(
                [.. files.Where(f => f.Uri.EndsWith(".rego", StringComparison.Ordinal)).Select(f => new WorkspaceFile(f.Uri, f.Text))],
                [.. files.Where(f => f.Uri.EndsWith(".json", StringComparison.Ordinal)).Select(f => new WorkspaceFile(f.Uri, f.Text))],
                null));
        }
    }

    /// <summary>Runs posted callbacks one at a time in post order, so notifications reach the client in wire order.</summary>
    private sealed class SerialSynchronizationContext : SynchronizationContext
    {
        private readonly object queueGate = new();
        private readonly Queue<(SendOrPostCallback Callback, object? State)> queue = new();
        private bool running;

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (this.queueGate)
            {
                this.queue.Enqueue((d, state));
                if (this.running)
                {
                    return;
                }

                this.running = true;
            }

            ThreadPool.UnsafeQueueUserWorkItem(_ => this.Drain(), null);
        }

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public override SynchronizationContext CreateCopy() => this;

        private void Drain()
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (true)
                {
                    (SendOrPostCallback Callback, object? State) item;
                    lock (this.queueGate)
                    {
                        if (!this.queue.TryDequeue(out item))
                        {
                            this.running = false;
                            return;
                        }
                    }

                    item.Callback(item.State);
                }
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }
    }
}

/// <summary>A manual debounce clock: due callbacks run on the calling thread inside <see cref="Advance"/>, never on a timer.</summary>
internal sealed class ManualDebounceScheduler : IDebounceScheduler
{
    public static readonly DateTimeOffset Epoch = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly object gate = new();
    private readonly List<Entry> entries = [];
    private DateTimeOffset now = Epoch;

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

    /// <summary>Gets how many times the clock was advanced.</summary>
    public int AdvanceCount { get; private set; }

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

    public void Advance(TimeSpan delta)
    {
        List<Entry> due;
        lock (this.gate)
        {
            this.AdvanceCount++;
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
