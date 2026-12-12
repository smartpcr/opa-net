// -----------------------------------------------------------------------
// <copyright file="intellisense-featuresSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.language_server;

using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures;
using Reqnroll;
using StreamJsonRpc;
using LspRange = OpaNet.Rego.LanguageServer.Protocol.Range;

/// <summary>
/// Step definitions for <c>intellisense-features.feature</c> (Stage 6.2). Each scenario starts a
/// <see cref="LanguageServerSession"/> and an LSP client over two in-memory <see cref="Pipe"/>s with header-delimited
/// framing (no socket); the compile debounce runs on <see cref="ManualDebounceScheduler"/>, never on a real clock.
/// The fixture workspaces and the committed A13 snapshots are the ones under <c>tests/OpaNet.LanguageServer.Tests</c>,
/// embedded here by link under the <c>lsp/</c> prefix; the gate only compares and never rewrites them.
/// </summary>
[Binding]
public sealed class IntelliSenseFeaturesSteps : IAsyncDisposable
{
    private const string ResourcePrefix = "lsp/";

    private const string CursorMarker = "{cursor}";

    private static readonly TimeSpan MessageTimeout = TimeSpan.FromSeconds(30);

    private static readonly Assembly ThisAssembly = typeof(IntelliSenseFeaturesSteps).Assembly;

    // A supported profile as a host would build it from the Runtime registry (no crypto.* builtins).
    private static readonly Capabilities SupportedProfile = Capabilities.CreateSupported(
        Capabilities.Opa_1_23_0.Builtins.Select(b => b.Name).Where(n => !n.StartsWith("crypto.", StringComparison.Ordinal)));

    // The snapshot serialization of FeatureSnapshotTests: wire JSON, one request and its response per line.
    private static readonly JsonSerializerOptions SnapshotJson = new(LspJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly IReqnrollOutputHelper output;
    private readonly List<Session> sessions = [];
    private readonly List<string> responses = [];
    private readonly List<string> openedFixtures = [];

    private Session? session;
    private string? workspaceId;
    private string? documentUri;
    private string? documentText;
    private Position? cursor;
    private CompletionList? completion;
    private string? completedPrefix;
    private PublishDiagnosticsParams? syntax;

    public IntelliSenseFeaturesSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private Session Current => this.session ?? throw new InvalidOperationException("No IntelliSense session was started.");

    private string Uri => this.documentUri ?? throw new InvalidOperationException("No IntelliSense document is open.");

    private string Text => this.documentText ?? throw new InvalidOperationException("No IntelliSense document is open.");

    private CompletionList Completion => this.completion ?? throw new InvalidOperationException("No completion was requested.");

    private string WorkspaceId => this.workspaceId ?? throw new InvalidOperationException("No fixture workspace was loaded.");

    // ---------------- session setup ----------------
    [Given(@"^an IntelliSense session over an in-memory pipe with the supported profile that has no ""crypto\."" builtins$")]
    public async Task GivenSupportedProfileSession()
    {
        SupportedProfile.Builtins.Should().NotContain(b => b.Name.StartsWith("crypto.", StringComparison.Ordinal));
        this.session = await this.StartAsync(new EmptyWorkspaceLoader(), SupportedProfile, null);
    }

    [Given(@"^an IntelliSense session initialized on the embedded fixture workspace ""([^""]+)""$")]
    public async Task GivenFixtureSession(string id)
    {
        FixtureFiles(id).Should().NotBeEmpty("the fixture workspace '{0}' must be embedded", id);
        this.workspaceId = id;
        this.session = await this.StartAsync(new FixtureWorkspaceLoader(), SupportedProfile, id);
    }

    [Given(@"^the workspace schema tree declares ""([^""]+)"" of type ""([^""]+)""$")]
    public async Task GivenSchemaDeclares(string path, string type)
    {
        var tree = await this.Current.Client.InvokeWithParameterObjectAsync<IReadOnlyList<SchemaTreeNode>>(
            "rego/schemaTree", new SchemaTreeParams(this.WorkspaceId));
        Flatten(tree).Should().Contain(n => n.Path == path && n.Type == type, "the embedded schema fixture declares {0}", path);
    }

    [Given(@"^the IntelliSense document ""([^""]+)"" is open with the text:$")]
    public async Task GivenDocumentOpen(string uri, string text)
    {
        text = Normalize(text);
        var marker = text.IndexOf(CursorMarker, StringComparison.Ordinal);
        if (marker >= 0)
        {
            this.cursor = PositionAt(text, marker);
            text = text.Remove(marker, CursorMarker.Length);
        }

        if (!text.EndsWith('\n'))
        {
            text += "\n";
        }

        this.documentUri = uri;
        this.documentText = text;
        await this.Current.OpenAsync(uri, text);
    }

    [Given(@"^its syntax diagnostics report an error inside rule 1 only$")]
    public async Task GivenSyntaxErrorInRuleOne()
    {
        this.syntax = await this.Current.NextForAsync(this.Uri);
        this.syntax.Diagnostics.Should().NotBeEmpty("rule 1 is syntactically broken");
        var lines = this.Text.Split('\n');
        var ruleTwo = Array.FindIndex(lines, l => l.StartsWith("allow if", StringComparison.Ordinal));
        ruleTwo.Should().BeGreaterThan(0);
        this.syntax.Diagnostics.Should().OnlyContain(
            d => d.Severity == 1 && d.Range.Start.Line < ruleTwo,
            "every error belongs to rule 1, before rule 2 at line {0}: {1}",
            ruleTwo,
            string.Join("; ", this.syntax.Diagnostics.Select(d => $"{d.Code} '{d.Message}' {d.Range.Start.Line}:{d.Range.Start.Character}")));
    }

    [Given(@"^the compile debounce elapses and the compile publishDiagnostics for the document has arrived$")]
    public async Task GivenCompilePublished()
    {
        // didOpen schedules the compile before its syntax publish, so one compile is pending once that publish arrived.
        this.syntax.Should().NotBeNull("the document's syntax publishDiagnostics must have arrived before the compile's");
        this.Current.Scheduler.Pending.Should().Be(1, "opening {0} schedules one debounced compile", this.Uri);
        this.Current.Scheduler.Advance(LanguageServerOptions.DefaultCompileDebounce);
        this.Current.Scheduler.Pending.Should().Be(0);

        var compiled = await this.Current.NextCompileForAsync(this.Uri);
        compiled.Uri.Should().Be(this.Uri);
        compiled.Version.Should().Be(this.syntax!.Version, "the compile publishes for the open version of {0}", this.Uri);
        this.Current.Logs.Should().BeEmpty("the compile of {0} must not fail", this.Uri);
        this.output.WriteLine(
            $"compile publishDiagnostics {compiled.Uri} v{compiled.Version}: [{string.Join("; ", compiled.Diagnostics.Select(d => $"{d.Code} '{d.Message}' {d.Range.Start.Line}:{d.Range.Start.Character}"))}]");
    }

    [Given(@"^every ""\.rego"" file of the IntelliSense fixture workspace is open$")]
    public async Task GivenEveryFixtureFileOpen()
    {
        var modules = FixtureFiles(this.WorkspaceId).Where(f => f.Uri.EndsWith(".rego", StringComparison.Ordinal)).ToList();
        modules.Should().NotBeEmpty();
        foreach (var (uri, text) in modules)
        {
            await this.Current.OpenAsync(uri, text);
            (await this.Current.NextForAsync(uri)).Uri.Should().Be(uri, "each didOpen publishes its syntax diagnostics");
            this.openedFixtures.Add(uri);
        }
    }

    // ---------------- completion ----------------
    [When(@"^completion is requested right after ""([^""]+)""$")]
    public async Task WhenCompletionAfter(string marker)
    {
        var offset = this.Text.IndexOf(marker, StringComparison.Ordinal);
        offset.Should().BeGreaterThanOrEqualTo(0, "'{0}' is in the document", marker);
        var end = offset + marker.Length;
        this.completedPrefix = TrailingWord(this.Text[..end]);
        this.completion = await this.Current.CompleteAsync(this.Uri, PositionAt(this.Text, end));
        this.LogCompletion();
    }

    [When(@"^completion is requested at the cursor inside rule 2$")]
    public async Task WhenCompletionAtCursor()
    {
        var position = this.cursor ?? throw new InvalidOperationException($"The document has no {CursorMarker} marker.");
        this.completedPrefix = string.Empty;
        this.completion = await this.Current.CompleteAsync(this.Uri, position);
        this.LogCompletion();
    }

    [Then(@"^no completion item has a label starting with ""([^""]+)""$")]
    public void ThenNoLabelStartsWith(string prefix) =>
        this.Completion.Items.Should().NotContain(i => i.Label.StartsWith(prefix, StringComparison.Ordinal));

    [Then(@"^every completion item has a label starting with ""([^""]+)""$")]
    public void ThenEveryLabelStartsWith(string prefix)
    {
        this.Completion.Items.Should().NotBeEmpty();
        this.Completion.Items.Should().OnlyContain(i => i.Label.StartsWith(prefix, StringComparison.Ordinal));
    }

    [Then(@"^the completion items include ""([^""]+)"" and ""([^""]+)""$")]
    public void ThenItemsInclude(string first, string second) =>
        this.Completion.Items.Select(i => i.Label).Should().Contain([first, second]);

    [Then(@"^no completion item is labelled ""([^""]+)""$")]
    public void ThenNoItemLabelled(string label) =>
        this.Completion.Items.Select(i => i.Label).Should().NotContain(label);

    [Then(@"^the completion item ""([^""]+)"" is a function whose edit replaces exactly the text ""([^""]*)""$")]
    public void ThenFunctionReplaces(string label, string replaced)
    {
        var item = this.Completion.Items.Should().ContainSingle(i => i.Label == label).Subject;
        item.Kind.Should().Be(CompletionItemKind.Function);
        this.TextOf(item.TextEdit.Range).Should().Be(replaced, "the edit replaces the typed prefix");
        item.TextEdit.NewText.Should().Be(label);
    }

    [Then(@"^with the full OPA 1\.23\.0 profile the same request after ""([^""]+)"" offers ""([^""]+)""$")]
    public async Task ThenFullProfileOffers(string marker, string label)
    {
        // Control: the filter is the session's profile, not the completion code.
        var full = await this.StartAsync(new EmptyWorkspaceLoader(), Capabilities.Opa_1_23_0, null);
        await full.OpenAsync(this.Uri, this.Text);
        var end = this.Text.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var result = await full.CompleteAsync(this.Uri, PositionAt(this.Text, end));
        result.Items.Select(i => i.Label).Should().Contain(label);
    }

    [Then(@"^the only field offered is ""([^""]+)"" and its edit replaces exactly the text ""([^""]*)""$")]
    public void ThenOnlyField(string label, string replaced)
    {
        var field = this.Completion.Items.Should().ContainSingle(i => i.Kind == CompletionItemKind.Field).Subject;
        field.Label.Should().Be(label);
        this.TextOf(field.TextEdit.Range).Should().Be(replaced, "only the last path segment is replaced");
    }

    [Then(@"^the field ""([^""]+)"" is offered with detail ""([^""]+)""$")]
    public void ThenFieldWithDetail(string label, string detail)
    {
        var field = this.Completion.Items.Should().ContainSingle(i => i.Label == label).Subject;
        field.Kind.Should().Be(CompletionItemKind.Field);
        field.Detail.Should().Be(detail);
    }

    [Then(@"^the fields offered are exactly ""([^""]+)""$")]
    public void ThenFieldsExactly(string labels) =>
        this.Completion.Items.Where(i => i.Kind == CompletionItemKind.Field).Select(i => i.Label)
            .Should().Equal(labels.Split(',', StringSplitOptions.TrimEntries));

    // ---------------- A13 snapshots ----------------
    [When(@"^""([^""]+)"" is requested at the fixture positions:$")]
    public async Task WhenRequestedAtPositions(string method, Table table)
    {
        foreach (var row in table.Rows)
        {
            var file = row["file"];
            var at = Unescape(row["at"]);
            at.Should().StartWith("after '").And.EndWith("'");
            var marker = at["after '".Length..^1];
            var text = this.FixtureText(file);
            var offset = text.IndexOf(marker, StringComparison.Ordinal);
            offset.Should().BeGreaterThanOrEqualTo(0, "'{0}' is in {1}", marker, file);
            var position = PositionAt(text, offset + marker.Length);
            await this.RecordAsync(file, at, method, new TextDocumentPositionParams(this.Document(file), position));
        }
    }

    [When(@"^""([^""]+)"" is requested for the fixture documents:$")]
    public async Task WhenRequestedForDocuments(string method, Table table)
    {
        foreach (var row in table.Rows)
        {
            var file = row["file"];
            object request = method switch
            {
                "textDocument/formatting" => new DocumentFormattingParams(this.Document(file)),
                "textDocument/documentSymbol" => new DocumentSymbolParams(this.Document(file)),
                _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Not a whole-document request."),
            };
            await this.RecordAsync(file, "document", method, request);
        }
    }

    [When(@"^""textDocument/rangeFormatting"" is requested for the fixture lines:$")]
    public async Task WhenRangeFormattingLines(Table table)
    {
        foreach (var row in table.Rows)
        {
            var file = row["file"];
            var line = int.Parse(row["line"], System.Globalization.CultureInfo.InvariantCulture);
            var range = new LspRange(new Position(line, 0), new Position(line + 1, 0));
            await this.RecordAsync(file, $"line {line}", "textDocument/rangeFormatting", new DocumentRangeFormattingParams(this.Document(file), range));
        }
    }

    [Then(@"^the responses equal the committed snapshot ""([^""]+)""$")]
    public void ThenResponsesEqualSnapshot(string snapshot)
    {
        this.responses.Should().NotBeEmpty();
        var actual = "[\n" + string.Join(",\n", this.responses) + "\n]\n";
        this.responses.Clear();
        this.output.WriteLine(actual);
        SnapshotAssert.MatchesEmbedded(ThisAssembly, $"{ResourcePrefix}Snapshots/{snapshot}", actual);
    }

    [Then(@"^the IntelliSense server logged no compile failure$")]
    public async Task ThenNoLogs()
    {
        // The compile (and its only failure log) runs when the debounce fires; fire it so this check is not vacuous.
        this.openedFixtures.Should().NotBeEmpty("the fixture files must be open so a compile is pending");
        this.Current.Scheduler.Pending.Should().Be(1, "opening the fixture files schedules one debounced compile");
        this.Current.Scheduler.Advance(LanguageServerOptions.DefaultCompileDebounce);
        this.Current.Scheduler.Pending.Should().Be(0);
        await this.Current.AwaitCompileAsync(this.openedFixtures);
        this.Current.Logs.Should().BeEmpty();
    }

    // ---------------- lifecycle ----------------
    [AfterScenario]
    public async Task AfterScenario() => await this.DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        foreach (var s in this.sessions)
        {
            await s.DisposeAsync();
        }

        this.sessions.Clear();
        this.openedFixtures.Clear();
        this.session = null;
    }

    private async Task<Session> StartAsync(IWorkspaceLoader loader, Capabilities capabilities, string? id)
    {
        var started = new Session(loader, capabilities);
        this.sessions.Add(started);
        var result = await started.Client.InvokeWithParameterObjectAsync<JsonElement>(
            "initialize", new InitializeParams(null, null, new InitializationOptions(id, 2)));
        var capabilitiesJson = result.GetProperty("capabilities");
        foreach (var provider in new[] { "completionProvider", "hoverProvider", "signatureHelpProvider", "documentFormattingProvider", "documentRangeFormattingProvider", "documentSymbolProvider" })
        {
            capabilitiesJson.TryGetProperty(provider, out _).Should().BeTrue("the server advertises {0}", provider);
        }

        await started.Client.NotifyWithParameterObjectAsync("initialized", new { });
        return started;
    }

    private async Task RecordAsync(string file, string at, string method, object request)
    {
        var result = await this.Current.Client.InvokeWithParameterObjectAsync<JsonElement>(method, request);
        this.responses.Add(JsonSerializer.Serialize(new { file, at, result }, SnapshotJson));
    }

    private void LogCompletion() =>
        this.output.WriteLine($"completion (prefix '{this.completedPrefix}'): [{string.Join(", ", this.Completion.Items.Select(i => $"{i.Label}/{i.Kind}"))}]");

    private string TextOf(LspRange range)
    {
        var lines = this.Text.Split('\n');
        range.Start.Line.Should().Be(range.End.Line, "a completion edit stays on one line");
        return lines[range.Start.Line][range.Start.Character..range.End.Character];
    }

    private string FixtureText(string file) =>
        FixtureFiles(this.WorkspaceId).Single(f => f.Uri == UriOf(this.WorkspaceId, file)).Text;

    private TextDocumentIdentifier Document(string file) => new(UriOf(this.WorkspaceId, file));

    private static Position PositionAt(string text, int offset)
    {
        var line = text[..offset].Count(c => c == '\n');
        var lineStart = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        return new Position(line, offset - lineStart);
    }

    private static string TrailingWord(string text)
    {
        var start = text.Length;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
        {
            start--;
        }

        return text[start..];
    }

    private static IEnumerable<SchemaTreeNode> Flatten(IEnumerable<SchemaTreeNode> nodes) =>
        nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));

    // Gherkin unescapes "\n" in table cells but leaves "\t"; accept either form for both.
    private static string Unescape(string cell) =>
        cell.Replace("\\n", "\n", StringComparison.Ordinal).Replace("\\t", "\t", StringComparison.Ordinal);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string UriOf(string id, string file) => $"file:///workspace/{id}/{file}";

    private static IReadOnlyList<(string Uri, string Text)> FixtureFiles(string id)
    {
        var prefix = $"{ResourcePrefix}Fixtures/{id}/";
        return [.. ThisAssembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n => (UriOf(id, n[prefix.Length..]), Normalize(EmbeddedResources.ReadText(ThisAssembly, n))))];
    }

    /// <summary>One server session and its LSP client over two in-memory pipes.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly Channel<PublishDiagnosticsParams> inbox = Channel.CreateUnbounded<PublishDiagnosticsParams>();
        private readonly System.Diagnostics.Metrics.Meter meter = new("Forge.E2E.IntelliSense." + Guid.NewGuid().ToString("N"));
        private readonly LanguageServerSession server;

        public Session(IWorkspaceLoader loader, Capabilities capabilities)
        {
            var toServer = new Pipe();
            var toClient = new Pipe();
            this.server = LanguageServerSession.Start(
                new HeaderDelimitedMessageHandler(toClient.Writer, toServer.Reader, LanguageServerSession.CreateMessageFormatter()),
                loader,
                new LanguageServerOptions { Capabilities = capabilities, Scheduler = this.Scheduler, Meter = this.meter });
            this.Client = new JsonRpc(new HeaderDelimitedMessageHandler(toServer.Writer, toClient.Reader, LanguageServerSession.CreateMessageFormatter()));
            this.Client.AddLocalRpcTarget(new ClientTarget(this));
            this.Client.StartListening();
        }

        public JsonRpc Client { get; }

        public ConcurrentQueue<string> Logs { get; } = new();

        public ManualDebounceScheduler Scheduler { get; } = new();

        /// <summary>
        /// Waits until the fired compile has published diagnostics for every <paramref name="uris"/> or reported a
        /// failure; the server sends notifications in order, so a failed compile's log arrives instead of publishes.
        /// </summary>
        public async Task AwaitCompileAsync(IEnumerable<string> uris)
        {
            var waiting = new HashSet<string>(uris, StringComparer.Ordinal);
            using var overall = new CancellationTokenSource(MessageTimeout);
            while (waiting.Count > 0 && this.Logs.IsEmpty)
            {
                using var tick = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
                tick.CancelAfter(TimeSpan.FromMilliseconds(50));
                try
                {
                    waiting.Remove((await this.inbox.Reader.ReadAsync(tick.Token)).Uri);
                }
                catch (OperationCanceledException) when (!overall.IsCancellationRequested)
                {
                    // Poll again so a compile-failure log ends the wait without the full timeout.
                }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException($"The compile did not publish diagnostics for [{string.Join(", ", waiting)}] within {MessageTimeout}.");
                }
            }
        }

        /// <summary>
        /// Waits for the fired compile's publish for <paramref name="uri"/>, failing as soon as the server logs a
        /// compile failure, which it sends instead of publishing.
        /// </summary>
        public async Task<PublishDiagnosticsParams> NextCompileForAsync(string uri)
        {
            using var overall = new CancellationTokenSource(MessageTimeout);
            while (this.Logs.IsEmpty)
            {
                using var tick = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
                tick.CancelAfter(TimeSpan.FromMilliseconds(50));
                try
                {
                    var published = await this.inbox.Reader.ReadAsync(tick.Token);
                    if (published.Uri == uri)
                    {
                        return published;
                    }
                }
                catch (OperationCanceledException) when (!overall.IsCancellationRequested)
                {
                    // Poll again so a compile-failure log ends the wait without the full timeout.
                }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException(
                        $"No compile textDocument/publishDiagnostics for {uri} arrived within {MessageTimeout}; server logs: [{string.Join(" | ", this.Logs)}]");
                }
            }

            throw new InvalidOperationException(
                $"The compile of {uri} failed before publishing diagnostics; server logs: [{string.Join(" | ", this.Logs)}]");
        }

        public Task OpenAsync(string uri, string text) =>
            this.Client.NotifyWithParameterObjectAsync(
                "textDocument/didOpen", new DidOpenTextDocumentParams(new TextDocumentItem(uri, "rego", 1, text)));

        public Task<CompletionList> CompleteAsync(string uri, Position position) =>
            this.Client.InvokeWithParameterObjectAsync<CompletionList>(
                "textDocument/completion", new TextDocumentPositionParams(new TextDocumentIdentifier(uri), position));

        public async Task<PublishDiagnosticsParams> NextForAsync(string uri)
        {
            using var cts = new CancellationTokenSource(MessageTimeout);
            try
            {
                while (true)
                {
                    var published = await this.inbox.Reader.ReadAsync(cts.Token);
                    if (published.Uri == uri)
                    {
                        return published;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"No publishDiagnostics for {uri} within {MessageTimeout}; server logs: [{string.Join(" | ", this.Logs)}]");
            }
        }

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this.server.DisposeAsync();
            this.meter.Dispose();
        }

        private sealed class ClientTarget(Session owner)
        {
            [JsonRpcMethod("textDocument/publishDiagnostics", UseSingleObjectParameterDeserialization = true)]
            public void PublishDiagnostics(PublishDiagnosticsParams published) => owner.inbox.Writer.TryWrite(published);

            [JsonRpcMethod("window/logMessage", UseSingleObjectParameterDeserialization = true)]
            public void LogMessage(LogMessageParams message) => owner.Logs.Enqueue(message.Message);
        }
    }

    /// <summary>A workspace with no files; documents arrive through <c>didOpen</c>.</summary>
    private sealed class EmptyWorkspaceLoader : IWorkspaceLoader
    {
        public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(WorkspaceContent.Empty);
    }

    /// <summary>
    /// Loads the embedded <c>lsp/Fixtures/&lt;id&gt;/</c> workspace: <c>.rego</c> modules, <c>.json</c> data, and
    /// <c>schema/input.json</c> as the input schema at the schema root (as <c>opa --schema input.json</c>).
    /// </summary>
    private sealed class FixtureWorkspaceLoader : IWorkspaceLoader
    {
        public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(workspaceId);
            var files = FixtureFiles(workspaceId);
            var schemaUri = UriOf(workspaceId, "schema/input.json");
            SchemaSet? schemas = null;
            if (files.FirstOrDefault(f => f.Uri == schemaUri) is { Text: { } schemaText })
            {
                schemas = new SchemaSet();
                schemas.Add("schema", schemaText);
            }

            return ValueTask.FromResult(new WorkspaceContent(
                [.. files.Where(f => f.Uri.EndsWith(".rego", StringComparison.Ordinal)).Select(f => new WorkspaceFile(f.Uri, f.Text))],
                [.. files.Where(f => f.Uri.EndsWith(".json", StringComparison.Ordinal) && f.Uri != schemaUri).Select(f => new WorkspaceFile(f.Uri, f.Text))],
                schemas));
        }
    }
}
