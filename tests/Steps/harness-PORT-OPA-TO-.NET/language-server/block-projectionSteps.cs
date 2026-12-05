// -----------------------------------------------------------------------
// <copyright file="block-projectionSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.language_server;

using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;
using OpaNet.Tools.ProtocolGen;
using Reqnroll;
using StreamJsonRpc;
using LspRange = OpaNet.Rego.LanguageServer.Protocol.Range;

/// <summary>
/// Step definitions for <c>block-projection.feature</c> (Stage 6.3). Session scenarios start a
/// <see cref="LanguageServerSession"/> and a JSON-RPC client over two in-memory <see cref="Pipe"/>s (no socket) with a
/// <see cref="ManualDebounceScheduler"/> (no real clock) and assert on the <c>rego/blockModel</c> wire JSON; the corpus
/// scenario projects the embedded conformance corpus in-process; the protocol scenario compares an in-memory
/// <see cref="ProtocolGenerator"/> run with the committed <c>protocol.ts</c> embedded as <c>lsp/Generated/protocol.ts</c>.
/// </summary>
[Binding]
public sealed class BlockProjectionSteps : IAsyncDisposable
{
    private const string ProtocolResource = "lsp/Generated/protocol.ts";

    private static readonly Assembly ThisAssembly = typeof(BlockProjectionSteps).Assembly;

    private readonly IReqnrollOutputHelper output;
    private readonly List<JsonElement> models = [];

    private BlockSession? session;
    private string? uri;
    private string? text;
    private int version;
    private JsonElement focus;
    private JsonElement focusAll;

    // corpus scenario
    private List<(string Id, string Module)>? corpus;
    private readonly List<string> corpusFailures = [];
    private readonly List<(string Id, string Source, string Text, LspRange Range)> codeSlices = [];

    // protocol scenario
    private string? generated;

    public BlockProjectionSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private BlockSession Current => this.session ?? throw new InvalidOperationException("No block-model session was started.");

    private string Uri => this.uri ?? throw new InvalidOperationException("No block document is open.");

    private string Text => this.text ?? throw new InvalidOperationException("No block document is open.");

    private JsonElement Latest => this.models.Count > 0 ? this.models[^1] : throw new InvalidOperationException("No block model was requested.");

    // ---------------- corpus ----------------
    [Given(@"^every module of the embedded v2 conformance corpus$")]
    public void GivenCorpus()
    {
        this.corpus = [.. ConformanceCorpus.Cases.SelectMany(c => c.Modules.Select(m => (c.Id, m)))];
        this.corpus.Should().NotBeEmpty("the vendored OPA corpus is embedded in the conformance assembly");
    }

    [When(@"^each corpus module is projected onto blocks as Rego v2$")]
    public void WhenCorpusProjected()
    {
        var modules = this.corpus ?? throw new InvalidOperationException("The corpus was not loaded.");
        var options = new ParserOptions(RegoVersion.V2);
        for (var i = 0; i < modules.Count; i++)
        {
            var (id, module) = modules[i];
            try
            {
                var document = DocumentState.Create($"file:///corpus/{id}/{i}.rego", 1, module, options);
                var model = new BlockProjector().Project(document).Model;
                var source = document.SourceText.ToString();
                foreach (var rule in model.Rules)
                {
                    if (rule.Text is { } ruleText)
                    {
                        this.codeSlices.Add((id, source, ruleText, rule.Range));
                    }

                    foreach (var code in Descendants(rule.Body).OfType<CodeBlock>())
                    {
                        this.codeSlices.Add((id, source, code.Text, code.Range));
                    }
                }
            }
            catch (Exception ex)
            {
                this.corpusFailures.Add($"{id}[{i}]: {ex.GetType().Name}: {ex.Message}");
            }
        }

        this.output.WriteLine($"projected {modules.Count} corpus modules; {this.codeSlices.Count} code texts; {this.corpusFailures.Count} exceptions");
    }

    [Then(@"^no corpus module projection throws$")]
    public void ThenNoCorpusThrows() =>
        this.corpusFailures.Should().BeEmpty("every v2 corpus module must project without an exception");

    [Then(@"^every code block and code rule text equals the source slice at its range$")]
    public void ThenCodeSlices()
    {
        this.codeSlices.Should().NotBeEmpty("the corpus exercises the code fallback, so this check is not vacuous");
        var mismatches = new List<string>();
        foreach (var (id, source, codeText, range) in this.codeSlices)
        {
            var start = OffsetOf(source, range.Start);
            var end = OffsetOf(source, range.End);
            var slice = start >= 0 && end >= start && end <= source.Length ? source[start..end] : null;
            if (slice != codeText)
            {
                mismatches.Add($"{id}: code '{codeText}' != source '{slice}' at {range}");
            }
        }

        mismatches.Should().BeEmpty();
    }

    // ---------------- session ----------------
    [Given(@"^a block-model session over an in-memory pipe$")]
    public async Task GivenSession()
    {
        this.session = new BlockSession();
        await this.session.Client.InvokeWithParameterObjectAsync<JsonElement>(
            "initialize", new InitializeParams(null, null, new InitializationOptions(null, 2)));
        await this.session.Client.NotifyWithParameterObjectAsync("initialized", new { });
    }

    [Given(@"^the block document ""([^""]+)"" is open with the text:$")]
    public async Task GivenDocumentOpen(string documentUri, string documentText)
    {
        documentText = documentText.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!documentText.EndsWith('\n'))
        {
            documentText += "\n";
        }

        this.uri = documentUri;
        this.text = documentText;
        this.version = 1;
        await this.Current.Client.NotifyWithParameterObjectAsync(
            "textDocument/didOpen", new DidOpenTextDocumentParams(new TextDocumentItem(documentUri, "rego", 1, documentText)));
    }

    [Given(@"^the block model is requested$")]
    [When(@"^the block model is requested$")]
    public async Task WhenBlockModelRequested()
    {
        // The server handles a request after every notification sent before it, so the model reflects the last edit.
        var model = await this.Current.Client.InvokeWithParameterObjectAsync<JsonElement>(
            "rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(this.Uri)));
        this.output.WriteLine($"v{this.version}: {model.GetRawText()}");
        model.GetProperty("uri").GetString().Should().Be(this.Uri);
        model.GetProperty("version").GetInt32().Should().Be(this.version, "the model is computed from the server's current version");
        this.models.Add(model.Clone());
    }

    [When(@"^""([^""]+)"" is edited to ""([^""]*)"" at version (\d+)$")]
    public async Task WhenEdited(string oldText, string newText, int newVersion)
    {
        var offset = this.Text.IndexOf(oldText, StringComparison.Ordinal);
        offset.Should().BeGreaterThanOrEqualTo(0, "'{0}' must be in the document", oldText);
        this.Text.IndexOf(oldText, offset + 1, StringComparison.Ordinal).Should().Be(-1, "'{0}' must be unique in the document", oldText);
        var range = new LspRange(PositionAt(this.Text, offset), PositionAt(this.Text, offset + oldText.Length));

        this.text = string.Concat(this.Text.AsSpan(0, offset), newText, this.Text.AsSpan(offset + oldText.Length));
        this.version = newVersion;
        await this.Current.Client.NotifyWithParameterObjectAsync(
            "textDocument/didChange",
            new DidChangeTextDocumentParams(new VersionedTextDocumentIdentifier(this.Uri, newVersion), [new TextDocumentContentChangeEvent(range, newText)]));
    }

    // ---------------- condition tree ----------------
    [Then(@"^the body of rule ""([^""]+)"" is an ""(all|any|none)"" group with explicitBody (true|false) and exactly (\d+) child(?:ren)?$")]
    public void ThenRuleBody(string name, string kind, bool explicitBody, int count)
    {
        var body = Rule(this.Latest, name).GetProperty("body");
        body.ValueKind.Should().Be(JsonValueKind.Object, "rule '{0}' has a body", name);
        AssertGroup(body, kind, explicitBody);
        body.GetProperty("children").GetArrayLength().Should().Be(count);
        this.focus = body.GetProperty("children")[0];
    }

    [Then(@"^that child is an? ""(all|any|none)"" group whose children are a ""(\w+)"" with op ""([^""]+)"" and an? ""(all|any|none)"" group$")]
    public void ThenChildGroup(string kind, string leafKind, string op, string innerKind)
    {
        AssertGroup(this.focus, kind, explicitBody: null);
        var children = this.focus.GetProperty("children");
        children.GetArrayLength().Should().Be(2);
        children[0].GetProperty("kind").GetString().Should().Be(leafKind);
        children[0].GetProperty("op").GetString().Should().Be(op);
        AssertGroup(children[1], innerKind, explicitBody: null);
        this.focusAll = children[1];
    }

    [Then(@"^that ""(all|any|none)"" group's children are a ""(\w+)"" and an? ""(all|any|none)"" group with explicitBody (true|false)$")]
    public void ThenInnerGroup(string kind, string leafKind, string innerKind, bool explicitBody)
    {
        this.focusAll.GetProperty("kind").GetString().Should().Be(kind);
        var children = this.focusAll.GetProperty("children");
        children.GetArrayLength().Should().Be(2);
        children[0].GetProperty("kind").GetString().Should().Be(leafKind);
        AssertGroup(children[1], innerKind, explicitBody);
        this.focus = children[1];
    }

    // Reqnroll drops an unmatched optional group from the arguments, so the with-op form is its own binding.
    [Then(@"^that ""(all|any|none)"" group has exactly one child, an? ""(\w+)""$")]
    public void ThenSingleChild(string kind, string leafKind) => this.ThenSingleChild(kind, leafKind, op: null);

    [Then(@"^that ""(all|any|none)"" group has exactly one child, an? ""(\w+)"" with op ""([^""]+)""$")]
    public void ThenSingleChild(string kind, string leafKind, string? op)
    {
        this.focus.GetProperty("kind").GetString().Should().Be(kind);
        var children = this.focus.GetProperty("children");
        children.GetArrayLength().Should().Be(1);
        children[0].GetProperty("kind").GetString().Should().Be(leafKind);
        if (!string.IsNullOrEmpty(op))
        {
            children[0].GetProperty("op").GetString().Should().Be(op);
        }
    }

    [Then(@"^that child is a ""code"" block whose text is ""([^""]+)""$")]
    public void ThenCodeChild(string expected)
    {
        this.focus.GetProperty("kind").GetString().Should().Be("code", "bare references have no ConditionBlock variant");
        this.focus.GetProperty("text").GetString().Should().Be(expected);
        var range = JsonSerializer.Deserialize<LspRange>(this.focus.GetProperty("range").GetRawText(), LspJson.Options)!;
        this.Text[OffsetOf(this.Text, range.Start)..OffsetOf(this.Text, range.End)].Should().Be(expected, "a code block is the source slice at its range");
    }

    // ---------------- stale ----------------
    [Given(@"^the block model has stale scope ""(none|rules|module)""$")]
    [Then(@"^the block model has stale scope ""(none|rules|module)""$")]
    public void ThenStaleScope(string scope)
    {
        this.Latest.GetProperty("staleScope").GetString().Should().Be(scope);
        this.Latest.GetProperty("stale").GetBoolean().Should().Be(scope != "none");
        if (scope == "none")
        {
            this.Latest.GetProperty("staleRuleIds").GetArrayLength().Should().Be(0);
        }
    }

    [Then(@"^the stale rule ids are exactly the version 1 id of rule ""([^""]+)""$")]
    public void ThenStaleIds(string name)
    {
        var v1Id = Rule(this.models[0], name).GetProperty("id").GetString();
        StaleIds(this.Latest).Should().Equal(v1Id);
    }

    [Then(@"^rule ""([^""]+)"" is read-only and equals its version 1 projection apart from readOnly$")]
    public void ThenServedFromLastGood(string name)
    {
        var before = Rule(this.models[0], name);
        before.GetProperty("readOnly").GetBoolean().Should().BeFalse();
        var expected = JsonNode.Parse(before.GetRawText())!;
        expected["readOnly"] = true;

        var after = Rule(this.Latest, name);
        after.GetProperty("readOnly").GetBoolean().Should().BeTrue();
        JsonNode.DeepEquals(JsonNode.Parse(after.GetRawText()), expected).Should().BeTrue(
            "a stale rule is served from its last good projection; expected {0} but got {1}", expected.ToJsonString(), after.GetRawText());
    }

    [Then(@"^rule ""([^""]+)"" is fresh: not read-only, not stale, with one ""(\w+)"" condition$")]
    public void ThenFresh(string name, string leafKind)
    {
        var rule = Rule(this.Latest, name);
        rule.GetProperty("readOnly").GetBoolean().Should().BeFalse();
        StaleIds(this.Latest).Should().NotContain(rule.GetProperty("id").GetString());
        rule.GetProperty("kind").GetString().Should().NotBe("code");
        var children = rule.GetProperty("body").GetProperty("children");
        children.GetArrayLength().Should().Be(1);
        children[0].GetProperty("kind").GetString().Should().Be(leafKind);
    }

    [Then(@"^the block model has at least one rule and every rule id is in the stale rule ids$")]
    public void ThenEveryRuleStale()
    {
        var ids = this.Latest.GetProperty("rules").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        ids.Should().NotBeEmpty();
        StaleIds(this.Latest).Should().BeEquivalentTo(ids);
        this.Latest.GetProperty("package").ValueKind.Should().Be(JsonValueKind.Null, "the package declaration is broken");
    }

    [Then(@"^every rule in the block model is read-only$")]
    public void ThenEveryRuleReadOnly() =>
        this.Latest.GetProperty("rules").EnumerateArray().Should().OnlyContain(r => r.GetProperty("readOnly").GetBoolean());

    // ---------------- id stability ----------------
    [Then(@"^rule ""([^""]+)"" now contains ""([^""]+)""$")]
    public void ThenRuleContains(string name, string fragment)
    {
        this.Text.Should().Contain(fragment);
        Rule(this.Latest, name).GetRawText().Should().Contain(fragment, "the edited rule was re-projected from the new text");
    }

    [Then(@"^every block id of rule ""([^""]+)"" is unchanged since version 1$")]
    public void ThenIdsUnchanged(string name)
    {
        var before = IdsOf(Rule(this.models[0], name));
        var after = IdsOf(Rule(this.Latest, name));
        before.Count.Should().BeGreaterThan(2, "the untouched rule has a rule, body and condition ids");
        after.Should().Equal(before);
    }

    // ---------------- protocol ----------------
    [Given(@"^the C# wire records of the language server$")]
    public void GivenWireRecords() =>
        typeof(ModuleModel).Assembly.Should().BeSameAs(typeof(LanguageServerSession).Assembly);

    [When(@"^ProtocolGen generates protocol\.ts in memory$")]
    public void WhenProtocolGenerated()
    {
        this.generated = ProtocolGenerator.Generate();
        this.generated.Should().NotBeNullOrWhiteSpace();
    }

    [Then(@"^the output equals the committed ""([^""]+)"" embedded as ""([^""]+)""$")]
    public void ThenProtocolCurrent(string committedPath, string resource)
    {
        resource.Should().Be(ProtocolResource);
        ThisAssembly.GetManifestResourceNames().Should().Contain(resource, "{0} is embedded into the test assembly", committedPath);
        SnapshotAssert.MatchesEmbedded(ThisAssembly, resource, this.generated ?? throw new InvalidOperationException("ProtocolGen did not run."));
    }

    // ---------------- lifecycle ----------------
    [AfterScenario]
    public async Task AfterScenario() => await this.DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        if (this.session is { } s)
        {
            this.session = null;
            if (!s.Logs.IsEmpty)
            {
                this.output.WriteLine("server logs: " + string.Join(" | ", s.Logs));
            }

            await s.DisposeAsync();
        }
    }

    // ---------------- helpers ----------------
    private static void AssertGroup(JsonElement block, string kind, bool? explicitBody)
    {
        block.GetProperty("kind").GetString().Should().Be(kind);
        block.TryGetProperty("children", out _).Should().BeTrue("a {0} group has children", kind);
        if (explicitBody is { } expected)
        {
            block.GetProperty("explicitBody").GetBoolean().Should().Be(expected);
        }
    }

    private static JsonElement Rule(JsonElement model, string name) =>
        model.GetProperty("rules").EnumerateArray().Should().ContainSingle(r => r.GetProperty("name").GetString() == name).Which;

    private static List<string?> StaleIds(JsonElement model) =>
        [.. model.GetProperty("staleRuleIds").EnumerateArray().Select(e => e.GetString())];

    // Every block id in document order: the rule, its body and every nested condition.
    private static List<string> IdsOf(JsonElement element)
    {
        var ids = new List<string>();
        Collect(element);
        return ids;

        void Collect(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                    {
                        if (p.Name == "id" && p.Value.ValueKind == JsonValueKind.String)
                        {
                            ids.Add(p.Value.GetString()!);
                        }
                        else
                        {
                            Collect(p.Value);
                        }
                    }

                    break;
                case JsonValueKind.Array:
                    foreach (var item in e.EnumerateArray())
                    {
                        Collect(item);
                    }

                    break;
            }
        }
    }

    private static IEnumerable<ConditionBlock> Descendants(ConditionBlock? block)
    {
        if (block is null)
        {
            yield break;
        }

        yield return block;
        IEnumerable<ConditionBlock> children = block switch
        {
            GroupBlock group => group.Children,
            IterateBlock { Body: { } body } => [body],
            _ => [],
        };
        foreach (var child in children.SelectMany(Descendants))
        {
            yield return child;
        }
    }

    private static Position PositionAt(string source, int offset)
    {
        var line = source.AsSpan(0, offset).Count('\n');
        var lineStart = offset == 0 ? 0 : source.LastIndexOf('\n', offset - 1) + 1;
        return new Position(line, offset - lineStart);
    }

    // LSP positions are UTF-16 code units per line; the C# string is UTF-16, so the column is a char offset.
    private static int OffsetOf(string source, Position position)
    {
        var offset = 0;
        for (var line = 0; line < position.Line; line++)
        {
            var next = source.IndexOf('\n', offset);
            if (next < 0)
            {
                return -1;
            }

            offset = next + 1;
        }

        return offset + position.Character;
    }

    /// <summary>One server session and its JSON-RPC client over two in-memory pipes.</summary>
    private sealed class BlockSession : IAsyncDisposable
    {
        private readonly System.Diagnostics.Metrics.Meter meter = new("Forge.E2E.BlockProjection." + Guid.NewGuid().ToString("N"));
        private readonly LanguageServerSession server;

        public BlockSession()
        {
            var toServer = new Pipe();
            var toClient = new Pipe();
            this.server = LanguageServerSession.Start(
                new HeaderDelimitedMessageHandler(toClient.Writer, toServer.Reader, LanguageServerSession.CreateMessageFormatter()),
                new EmptyWorkspaceLoader(),
                new LanguageServerOptions { Capabilities = OpaNet.Rego.Compiler.Capabilities.Opa_1_23_0, Scheduler = this.Scheduler, Meter = this.meter });
            this.Client = new JsonRpc(new HeaderDelimitedMessageHandler(toServer.Writer, toClient.Reader, LanguageServerSession.CreateMessageFormatter()));
            this.Client.AddLocalRpcTarget(new ClientTarget(this));
            this.Client.StartListening();
        }

        public JsonRpc Client { get; }

        public ManualDebounceScheduler Scheduler { get; } = new();

        public ConcurrentQueue<string> Logs { get; } = new();

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this.server.DisposeAsync();
            this.meter.Dispose();
        }

        private sealed class ClientTarget(BlockSession owner)
        {
            [JsonRpcMethod("textDocument/publishDiagnostics", UseSingleObjectParameterDeserialization = true)]
            public void PublishDiagnostics(PublishDiagnosticsParams published)
            {
            }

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
}
