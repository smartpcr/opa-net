// -----------------------------------------------------------------------
// <copyright file="block-edit-plannerSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.language_server;

using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;
using Reqnroll;
using StreamJsonRpc;
using LspRange = OpaNet.Rego.LanguageServer.Protocol.Range;

/// <summary>
/// Step definitions for <c>block-edit-planner.feature</c> (Stage 6.4). Session scenarios send
/// <c>rego/applyBlockEdit</c> to a <see cref="LanguageServerSession"/> over two in-memory <see cref="Pipe"/>s (no socket)
/// with a <see cref="ManualDebounceScheduler"/> (no real clock) and assert on the wire JSON; block ids are taken from the
/// <c>rego/blockModel</c> reply by path and bound to the spec's aliases. The corpus and seed scenarios drive
/// <see cref="BlockEditPlanner"/> in-process over the embedded v2 corpus and the committed seeds.
/// </summary>
[Binding]
public sealed class BlockEditPlannerSteps : IAsyncDisposable
{
    // The modules of BlockRoundTripProperties. Each has a target for setOperator, setOperand and insert; an op without a
    // valid target in the drawn module (delete, move, setGroupKind) is redrawn.
    private static readonly string[] SeedModules =
    [
        "package roles\n\nimport rego.v2\n\nallow if {\n    input.user.role == \"admin\"\n    input.method == \"GET\" or input.method == \"HEAD\"\n}\n\naudit if not { input.user.internal == true }\n",
        "package p\n\nallow if input.a == 1 or input.b == 2\n\ndeny if input.c != 3\n",
        "package p\n\ndeny contains msg if {\n    some x in input.items\n    x.size > 10 # too big\n    msg := sprintf(\"big %v\", [x.name])\n}\n",
        "package p\n\nok if {\n    every x in input.xs {\n        x.a == 1\n        x.b != 2\n    }\n    input.c < 3\n}\n",
        "package p\n\ngate if {\n    input.a == 1 and input.b == 2\n    not { input.c == 3; input.d == 4 }\n    input.e >= 5 or input.f <= 6 or input.g == 7\n}\n",
    ];

    private static readonly string[] Operators = ["==", "!=", "<", "<=", ">", ">="];

    private readonly IReqnrollOutputHelper output;
    private readonly List<JsonElement> models = [];
    private readonly Dictionary<string, string> aliases = new(StringComparer.Ordinal);

    private EditSession? session;
    private string? uri;
    private string? text;
    private int version;

    // the last rego/applyBlockEdit request and reply
    private JsonElement reply;
    private string? textAtSend;
    private string? editedBlockId;
    private JsonElement modelAtSend;

    // corpus / seed scenarios
    private List<(string Id, string Module)>? corpus;
    private readonly List<string> failures = [];
    private int exercised;
    private int[] seeds = [];
    private int editsPerSeed;
    private readonly List<string> rejectedEdits = [];
    private readonly List<string> modelMismatches = [];
    private readonly List<string> byteMismatches = [];
    private readonly HashSet<string> drawnKinds = new(StringComparer.Ordinal);

    public BlockEditPlannerSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private EditSession Current => this.session ?? throw new InvalidOperationException("No block-edit session was started.");

    private string Uri => this.uri ?? throw new InvalidOperationException("No edit document is open.");

    private string Text => this.text ?? throw new InvalidOperationException("No edit document is open.");

    private JsonElement Latest => this.models.Count > 0 ? this.models[^1] : throw new InvalidOperationException("No block model was fetched.");

    // ---------------- no-op over the corpus ----------------
    [Given(@"^every module of the embedded v2 conformance corpus for block edits$")]
    public void GivenCorpus()
    {
        this.corpus = [.. ConformanceCorpus.Cases.SelectMany(c => c.Modules.Select(m => (c.Id, m)))];
        this.corpus.Should().NotBeEmpty("the vendored OPA corpus is embedded in the conformance assembly");
    }

    [When(@"^setOperator with its current operator is planned for every compare block of every corpus module$")]
    public void WhenNoOpPlanned()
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
                var stale = model.StaleRuleIds.ToHashSet(StringComparer.Ordinal);
                var planner = new BlockEditPlanner();
                foreach (var compare in model.Rules.Where(r => !stale.Contains(r.Id)).SelectMany(r => Descendants(r.Body)).OfType<CompareBlock>())
                {
                    this.exercised++;
                    var payload = JsonSerializer.SerializeToElement(new { op = compare.Op });
                    var result = planner.Plan(document, new BlockEdit(document.Uri, 1, BlockEditOp.SetOperator, compare.Id, null, null, payload));
                    if (result is not AppliedBlockEdit applied)
                    {
                        this.failures.Add($"{id}[{i}] {compare.Id}: rejected {(result as RejectedBlockEdit)?.Code}: {(result as RejectedBlockEdit)?.Reason}");
                    }
                    else if (ApplyEdits(module, applied.Edits) != module)
                    {
                        this.failures.Add($"{id}[{i}] {compare.Id} ({compare.Op}): the no-op changed the text with {applied.Edits.Count} edit(s)");
                    }
                }
            }
            catch (Exception ex)
            {
                this.failures.Add($"{id}[{i}]: {ex.GetType().Name}: {ex.Message}");
            }
        }

        this.output.WriteLine($"no-op setOperator over {this.exercised} compares in {modules.Count} corpus modules; {this.failures.Count} failures");
    }

    [Then(@"^every no-op setOperator is applied and leaves the module text byte-identical$")]
    public void ThenNoOpByteIdentical() =>
        this.failures.Should().BeEmpty("setOperator to a compare's current operator must change no byte of any corpus module");

    [Then(@"^at least one corpus compare block was exercised$")]
    public void ThenCorpusExercised() =>
        this.exercised.Should().BePositive("the corpus has compare blocks, so the no-op check is not vacuous");

    // ---------------- random round trip ----------------
    [Given(@"^the committed block edit seeds ([\d, ]+)$")]
    public void GivenSeeds(string list)
    {
        this.seeds = [.. list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];
        this.seeds.Should().NotBeEmpty();
    }

    [When(@"^(\d+) random valid block edits per seed are planned, applied and the module re-projected$")]
    public void WhenRandomEdits(int perSeed)
    {
        this.editsPerSeed = perSeed;
        var options = new ParserOptions(RegoVersion.V2);
        foreach (var seed in this.seeds)
        {
            var random = new Random(seed);
            for (var n = 0; n < perSeed; n++)
            {
                var moduleIndex = random.Next(SeedModules.Length);
                var before = SeedModules[moduleIndex];
                var created = DocumentState.Create("file:///seed.rego", 1, before, options);
                var projection = new BlockProjector(builtins: BuiltinCatalog.Opa_1_23_0).Project(created);
                var document = created with { IdMap = projection.IdMap, LastGoodRules = projection.LastGoodRules };
                var model = projection.Model;
                var (edit, expected, scope) = RandomEdit(random, model, n);
                this.drawnKinds.Add(DrawnKind(model, edit));
                var label = $"seed {seed} edit {n} (module {moduleIndex}): {edit.Op} {edit.Target ?? edit.Parent} {edit.Payload.GetRawText()}";
                this.exercised++;
                try
                {
                    var result = new BlockEditPlanner(builtins: BuiltinCatalog.Opa_1_23_0).Plan(document, edit);
                    if (result is not AppliedBlockEdit applied)
                    {
                        this.rejectedEdits.Add($"{label}: rejected {(result as RejectedBlockEdit)?.Code}: {(result as RejectedBlockEdit)?.Reason}");
                        continue;
                    }

                    var after = ApplyEdits(before, applied.Edits);
                    var (start, end) = (OffsetOf(before, scope.Start), OffsetOf(before, scope.End));
                    var suffix = before.Length - end;
                    if (after.Length < start + suffix || after[..start] != before[..start] || after[^suffix..] != before[end..])
                    {
                        this.byteMismatches.Add($"{label}: bytes outside {scope} changed:\n{after}");
                    }

                    // Re-project the edited document the way the server does (WithChanges keeps the id map), so every
                    // block the edit did not create keeps its id and the models compare id for id.
                    // Planner edits address the original text; sent last-first, each change's range is still valid.
                    var changes = applied.Edits
                        .OrderByDescending(e => e.Range.Start.Line).ThenByDescending(e => e.Range.Start.Character)
                        .Select(e => new TextDocumentContentChangeEvent(e.Range, e.NewText));
                    var reprojected = Project(document.WithChanges(2, changes));
                    reprojected.Version.Should().Be(2);
                    var want = Canonical(model);
                    want["version"] = 2;
                    expected(want);
                    var got = Canonical(reprojected);
                    var fresh = ResolveFreshIds(want, got, model);
                    if (fresh is not null)
                    {
                        this.modelMismatches.Add($"{label}: {fresh}\ntext:\n{after}");
                    }
                    else if (!JsonNode.DeepEquals(want, got))
                    {
                        this.modelMismatches.Add($"{label}:\nexpected {want.ToJsonString()}\nactual   {got.ToJsonString()}\ntext:\n{after}");
                    }
                }
                catch (Exception ex)
                {
                    this.rejectedEdits.Add($"{label}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        this.output.WriteLine($"{this.exercised} seeded edits over seeds [{string.Join(", ", this.seeds)}]: " +
            $"{this.rejectedEdits.Count} rejected, {this.modelMismatches.Count} model mismatches, {this.byteMismatches.Count} byte mismatches");
    }

    [Then(@"^every random edit is applied$")]
    public void ThenEveryRandomApplied()
    {
        this.exercised.Should().Be(this.seeds.Length * this.editsPerSeed).And.BePositive();
        this.rejectedEdits.Should().BeEmpty("every drawn edit is valid; a failing seed is printed so it can be replayed");
        this.drawnKinds.Should().BeEquivalentTo(
            ["SetOperator", "SetOperand", "Delete", "Insert", "Move within a group", "Move across groups", "SetGroupKind"],
            "the committed seeds draw every op the generator knows, so none of them is checked vacuously");
    }

    // The op of a drawn edit; a move is split by whether it stays in the child's own group.
    private static string DrawnKind(ModuleModel model, BlockEdit edit) => edit.Op != BlockEditOp.Move
        ? edit.Op.ToString()
        : model.Rules.SelectMany(r => Descendants(r.Body)).OfType<GroupBlock>().Single(g => g.Children.Any(c => c.Id == edit.Target)).Id == edit.Parent
            ? "Move within a group"
            : "Move across groups";

    [Then(@"^every re-projected ModuleModel differs from the original by exactly that edit$")]
    public void ThenShapesMatch() => this.modelMismatches.Should().BeEmpty();

    [Then(@"^the bytes before and after every edited range are identical$")]
    public void ThenBytesOutsideKept() => this.byteMismatches.Should().BeEmpty();

    // ---------------- session ----------------
    [Given(@"^a block-edit session over an in-memory pipe$")]
    public async Task GivenSession()
    {
        this.session = new EditSession();
        await this.session.Client.InvokeWithParameterObjectAsync<JsonElement>(
            "initialize", new InitializeParams(null, null, new InitializationOptions(null, 2)));
        await this.session.Client.NotifyWithParameterObjectAsync("initialized", new { });
    }

    [Given(@"^the edit document ""([^""]+)"" is open at version (\d+) with the text:$")]
    public async Task GivenDocumentOpen(string documentUri, int documentVersion, string documentText)
    {
        documentText = documentText.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!documentText.EndsWith('\n'))
        {
            documentText += "\n";
        }

        this.uri = documentUri;
        this.text = documentText;
        this.version = documentVersion;
        await this.Current.Client.NotifyWithParameterObjectAsync(
            "textDocument/didOpen", new DidOpenTextDocumentParams(new TextDocumentItem(documentUri, "rego", documentVersion, documentText)));
    }

    [Given(@"^the block model of the edit document is fetched$")]
    [When(@"^the block model of the edit document is fetched$")]
    public async Task FetchModel()
    {
        // The server handles a request after every notification sent before it, so the model reflects the last edit.
        var model = await this.RequestModel();
        model.GetProperty("version").GetInt32().Should().Be(this.version, "the model is computed from the server's current version");
        this.models.Add(model);
    }

    [Given(@"^the block at ""([^""]+)"" is the ""(\w+)"" (?:group|block) known as ""(\w+)""$")]
    public void GivenAlias(string path, string kind, string alias)
    {
        var block = BlockAt(this.Latest, path);
        block.GetProperty("kind").GetString().Should().Be(kind, "the block at '{0}'", path);
        this.aliases[alias] = block.GetProperty("id").GetString()!;
        this.output.WriteLine($"{alias} = {this.aliases[alias]} ({path})");
    }

    [Given(@"^the group ""(\w+)"" is not an explicit body$")]
    public void GivenNotExplicit(string alias) =>
        FindById(this.Latest, this.Id(alias)).GetProperty("explicitBody").GetBoolean().Should().BeFalse();

    [Given(@"^the text '([^']+)' is edited to '([^']*)' at version (\d+)$")]
    public async Task GivenEdited(string oldText, string newText, int newVersion)
    {
        var offset = this.Text.IndexOf(oldText, StringComparison.Ordinal);
        offset.Should().BeGreaterThanOrEqualTo(0, "'{0}' must be in the document", oldText);
        this.Text.IndexOf(oldText, offset + 1, StringComparison.Ordinal).Should().Be(-1, "'{0}' must be unique in the document", oldText);
        var change = new TextDocumentContentChangeEvent(new LspRange(PositionAt(this.Text, offset), PositionAt(this.Text, offset + oldText.Length)), newText);
        await this.SendChanges(string.Concat(this.Text.AsSpan(0, offset), newText, this.Text.AsSpan(offset + oldText.Length)), newVersion, [change]);
    }

    [Given(@"^the stale rule ids of the edit document are exactly the version 1 id of rule ""([^""]+)""$")]
    public void GivenStaleIds(string name)
    {
        this.Latest.GetProperty("staleScope").GetString().Should().Be("rules");
        var v1Id = Rule(this.models[0], name).GetProperty("id").GetString();
        this.Latest.GetProperty("staleRuleIds").EnumerateArray().Select(e => e.GetString()).Should().Equal(v1Id);
    }

    [Given(@"^the block model of the edit document has stale scope ""(none|rules|module)""$")]
    public void GivenStaleScope(string scope) => this.Latest.GetProperty("staleScope").GetString().Should().Be(scope);

    [Given(@"^the operand text ""([^""]+)"" parses on its own as a Rego v2 term$")]
    public void GivenParsesAsTerm(string term)
    {
        // The planner's own probe (BlockEditPlanner.Payload IsTerm): `__t := <text>` is exactly one body-less rule.
        var probe = Parser.ParseText($"package __probe\n__t := {term}\n", new ParserOptions(RegoVersion.V2));
        probe.ContainsErrors.Should().BeFalse("'{0}' is a valid term on its own", term);
        var rules = probe.Root.ChildNodes().Where(n => n.Kind == SyntaxKind.Rule).ToList();
        rules.Should().ContainSingle().Which.ChildNodes().Should().OnlyContain(n => n.Kind == SyntaxKind.RuleHead);
    }

    [When(@"^the block edit ""(\w+)"" is sent at version (\d+) with parent ""(\w+)"", index (\d+) and payload:$")]
    public Task WhenInsert(string op, int atVersion, string parent, int index, string payload) =>
        this.SendEdit(op, atVersion, null, this.Id(parent), index, payload);

    [When(@"^the block edit ""(\w+)"" is sent at version (\d+) with target ""(\w+)"", parent ""(\w+)"" and index (\d+)$")]
    public Task WhenMove(string op, int atVersion, string target, string parent, int index) =>
        this.SendEdit(op, atVersion, this.Id(target), this.Id(parent), index, "{}");

    [When(@"^the block edit ""(\w+)"" is sent at version (\d+) with target ""(\w+)"" and payload:$")]
    public Task WhenTargeted(string op, int atVersion, string target, string payload) =>
        this.SendEdit(op, atVersion, this.Id(target), null, null, payload);

    [When(@"^the block edit ""(\w+)"" is sent at version (\d+) with payload:$")]
    public Task WhenUntargeted(string op, int atVersion, string payload) =>
        this.SendEdit(op, atVersion, null, null, null, payload);

    [When(@"^the applied text edits are sent as didChange at version (\d+)$")]
    public async Task WhenAppliedSent(int newVersion)
    {
        var edits = this.AppliedEdits();
        this.textAtSend.Should().Be(this.Text, "the edits were planned against the current text");

        // Content changes apply in order, so the last edit in the document goes first and the earlier positions hold.
        var changes = edits.OrderByDescending(e => OffsetOf(this.Text, e.Range.Start)).Select(e => new TextDocumentContentChangeEvent(e.Range, e.NewText)).ToList();
        await this.SendChanges(ApplyEdits(this.Text, edits), newVersion, changes);
    }

    // ---------------- outcomes ----------------
    [Then(@"^the block edit is applied at version (\d+) with exactly (\d+) text edits?$")]
    public void ThenApplied(int atVersion, int count)
    {
        this.reply.GetProperty("kind").GetString().Should().Be("applied", "reply {0}", this.reply.GetRawText());
        this.reply.GetProperty("version").GetInt32().Should().Be(atVersion);
        this.AppliedEdits().Should().HaveCount(count);
    }

    [Then(@"^that text edit inserts text matching ""([^""]+)""$")]
    public void ThenInserts(string pattern)
    {
        var edit = this.AppliedEdits().Should().ContainSingle().Subject;
        edit.Range.Start.Should().Be(edit.Range.End, "an insert replaces no existing text");
        edit.NewText.Should().MatchRegex(pattern);
    }

    [Then(@"^the bytes before and after the edited range are unchanged$")]
    public void ThenConfined()
    {
        var before = this.textAtSend!;
        var block = FindById(this.modelAtSend, this.editedBlockId ?? throw new InvalidOperationException("The edit names no block."));
        var scope = JsonSerializer.Deserialize<LspRange>(block.GetProperty("range").GetRawText(), LspJson.Options)!;
        var (start, end) = (OffsetOf(before, scope.Start), OffsetOf(before, scope.End));
        var edits = this.AppliedEdits();
        edits.Should().OnlyContain(
            e => OffsetOf(before, e.Range.Start) >= start && OffsetOf(before, e.Range.End) <= end,
            "every edit stays inside the range [{0}, {1}) of block {2}", start, end, this.editedBlockId);

        var after = ApplyEdits(before, edits);
        after.Should().StartWith(before[..start], "the prefix before the edited block is unchanged");
        after.Should().EndWith(before[end..], "the suffix after the edited block is unchanged");
        after.Length.Should().BeGreaterThanOrEqualTo(start + (before.Length - end));
    }

    [Then(@"^applying the text edits turns '([^']+)' into '([^']+)' and changes nothing else$")]
    public void ThenTurns(string from, string to)
    {
        var before = this.textAtSend!;
        before.Split(from).Should().HaveCount(2, "'{0}' is unique in the document", from);
        ApplyEdits(before, this.AppliedEdits()).Should().Be(before.Replace(from, to, StringComparison.Ordinal));
    }

    [Then(@"^the block edit is rejected with code ""(\w+)"", a non-empty reason and no edits$")]
    public void ThenRejected(string code)
    {
        this.output.WriteLine("reply: " + this.reply.GetRawText());
        this.reply.GetProperty("kind").GetString().Should().Be("rejected", "reply {0}", this.reply.GetRawText());
        this.reply.GetProperty("code").GetString().Should().Be(code);
        this.reply.GetProperty("version").GetInt32().Should().Be(this.version);
        this.reply.GetProperty("reason").GetString().Should().NotBeNullOrWhiteSpace();
        if (this.reply.TryGetProperty("edits", out var edits))
        {
            edits.GetArrayLength().Should().Be(0, "a rejected edit carries no text edits");
        }
    }

    [Then(@"^the rejection reason names the block ""(\w+)""$")]
    public void ThenReasonNames(string alias) =>
        this.reply.GetProperty("reason").GetString().Should().Contain(this.Id(alias));

    [Then(@"^the server still holds the edit document at version (\d+) with its text unchanged$")]
    public async Task ThenServerUnchanged(int atVersion)
    {
        this.version.Should().Be(atVersion);
        var model = await this.RequestModel();
        model.GetProperty("version").GetInt32().Should().Be(atVersion, "rego/applyBlockEdit is pure: no didChange followed");
        JsonNode.DeepEquals(JsonNode.Parse(model.GetRawText()), JsonNode.Parse(this.modelAtSend.GetRawText())).Should().BeTrue(
            "the server's document is unchanged by the rejected edit; before {0}, after {1}", this.modelAtSend.GetRawText(), model.GetRawText());
    }

    [Then(@"^the block model of the edit document is at version (\d+) with no stale rules$")]
    public void ThenFreshModel(int atVersion)
    {
        this.Latest.GetProperty("version").GetInt32().Should().Be(atVersion);
        this.Latest.GetProperty("staleScope").GetString().Should().Be("none");
        this.Latest.GetProperty("staleRuleIds").GetArrayLength().Should().Be(0);
    }

    [Then(@"^the group ""(\w+)"" now has (\d+) children$")]
    public void ThenChildCount(string alias, int count) =>
        FindById(this.Latest, this.Id(alias)).GetProperty("children").GetArrayLength().Should().Be(count, "group ids are stable across the edit");

    [Then(@"^the block at ""([^""]+)"" is a ""compare"" whose left operand is ""([^""]+)"" and right operand kind is ""(\w+)""$")]
    public void ThenCompare(string path, string left, string rightKind)
    {
        var compare = BlockAt(this.Latest, path);
        compare.GetProperty("kind").GetString().Should().Be("compare");
        compare.GetProperty("op").GetString().Should().Be("==");
        compare.GetProperty("left").GetProperty("text").GetString().Should().Be(left);
        compare.GetProperty("right").GetProperty("kind").GetString().Should().Be(rightKind);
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
    private string Id(string alias) =>
        this.aliases.TryGetValue(alias, out var id) ? id : throw new InvalidOperationException($"No block is known as '{alias}'.");

    private async Task<JsonElement> RequestModel()
    {
        var model = await this.Current.Client.InvokeWithParameterObjectAsync<JsonElement>(
            "rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(this.Uri)));
        this.output.WriteLine($"v{this.version}: {model.GetRawText()}");
        model.GetProperty("uri").GetString().Should().Be(this.Uri);
        return model.Clone();
    }

    private async Task SendChanges(string newText, int newVersion, IReadOnlyList<TextDocumentContentChangeEvent> changes)
    {
        this.text = newText;
        this.version = newVersion;
        await this.Current.Client.NotifyWithParameterObjectAsync(
            "textDocument/didChange", new DidChangeTextDocumentParams(new VersionedTextDocumentIdentifier(this.Uri, newVersion), [.. changes]));
    }

    private async Task SendEdit(string op, int atVersion, string? target, string? parent, int? index, string payload)
    {
        atVersion.Should().Be(this.version, "the scenario sends edits at the server's current version");
        var edit = new BlockEdit(
            this.Uri, atVersion, Enum.Parse<BlockEditOp>(op, ignoreCase: true), target, parent, index, JsonDocument.Parse(payload).RootElement.Clone());
        this.textAtSend = this.Text;
        this.modelAtSend = this.Latest;
        this.editedBlockId = parent ?? target;
        this.reply = (await this.Current.Client.InvokeWithParameterObjectAsync<JsonElement>("rego/applyBlockEdit", edit)).Clone();
        this.output.WriteLine($"{op} target={target} parent={parent} index={index} -> {this.reply.GetRawText()}");
    }

    private List<TextEdit> AppliedEdits()
    {
        this.reply.GetProperty("kind").GetString().Should().Be("applied", "reply {0}", this.reply.GetRawText());
        return JsonSerializer.Deserialize<List<TextEdit>>(this.reply.GetProperty("edits").GetRawText(), LspJson.Options)!;
    }

    private static string ApplyEdits(string source, IEnumerable<TextEdit> edits)
    {
        var ordered = edits.Select(e => (Start: OffsetOf(source, e.Range.Start), End: OffsetOf(source, e.Range.End), e.NewText)).OrderByDescending(e => e.Start).ToList();
        var result = source;
        foreach (var (start, end, newText) in ordered)
        {
            result = string.Concat(result.AsSpan(0, start), newText, result.AsSpan(end));
        }

        return result;
    }

    // A path is a rule name then 1-based child indices: "allow" is the body group of rule allow, "allow/2/1" the first
    // child of its second child.
    private static JsonElement BlockAt(JsonElement model, string path)
    {
        var parts = path.Split('/');
        var block = Rule(model, parts[0]).GetProperty("body");
        foreach (var part in parts.Skip(1))
        {
            var children = block.TryGetProperty("children", out var c) ? c : block.GetProperty("body").GetProperty("children");
            block = children[int.Parse(part, System.Globalization.CultureInfo.InvariantCulture) - 1];
        }

        return block;
    }

    private static JsonElement FindById(JsonElement model, string id) =>
        Find(model, id) ?? throw new InvalidOperationException($"Block '{id}' is not in the model.");

    private static JsonElement? Find(JsonElement element, string id)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty("id", out var own) && own.ValueKind == JsonValueKind.String && own.GetString() == id)
        {
            return element;
        }

        IEnumerable<JsonElement> nested = element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().Select(p => p.Value),
            JsonValueKind.Array => element.EnumerateArray(),
            _ => [],
        };
        foreach (var child in nested)
        {
            if (Find(child, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static JsonElement Rule(JsonElement model, string name) =>
        model.GetProperty("rules").EnumerateArray().Should().ContainSingle(r => r.GetProperty("name").GetString() == name).Which;

    private static ModuleModel Project(DocumentState document) => new BlockProjector(builtins: BuiltinCatalog.Opa_1_23_0).Project(document).Model;

    private static BlockEdit Edit(BlockEditOp op, string? target = null, string? parent = null, int? index = null, string payload = "{}") =>
        new("file:///seed.rego", 1, op, target, parent, index, JsonDocument.Parse(payload).RootElement.Clone());

    // One random valid edit, its exact expected effect on the canonical model JSON, and the range no byte outside of may change.
    private static (BlockEdit Edit, Action<JsonObject> Expected, LspRange Scope) RandomEdit(Random random, ModuleModel model, int n)
    {
        var blocks = model.Rules.Where(r => r.Body is not null).SelectMany(r => Descendants(r.Body).Select(b => (Rule: r, Block: b))).ToList();
        var compares = blocks.Select(b => b.Block).OfType<CompareBlock>().ToList();
        var groups = blocks.Where(b => b.Block is GroupBlock).Select(b => (b.Rule, Group: (GroupBlock)b.Block)).ToList();
        var everyBodies = blocks.Select(b => b.Block).OfType<IterateBlock>().Where(i => i.Body is not null).Select(i => i.Body!.Id).ToHashSet(StringComparer.Ordinal);

        // Compares over `input.` refs and literals only: moving one changes no variable scope and no operand type.
        bool Movable(ConditionBlock block) => block is CompareBlock c && new[] { c.Left, c.Right }.All(o =>
            o.Kind == OperandKind.Literal || (o.Kind == OperandKind.Ref && o.Text.StartsWith("input.", StringComparison.Ordinal)));
        while (true)
        {
            switch (random.Next(6))
            {
                case 0:
                    {
                        var compare = compares[random.Next(compares.Count)];
                        var op = Operators.Where(o => o != compare.Op).ElementAt(random.Next(Operators.Length - 1));
                        return (Edit(BlockEditOp.SetOperator, target: compare.Id, payload: $$"""{ "op": "{{op}}" }"""),
                            want => NodeById(want, compare.Id)["op"] = op,
                            compare.Range);
                    }

                case 1:
                    {
                        var compare = compares[random.Next(compares.Count)];
                        var value = $"\"v{n}\"";
                        return (Edit(BlockEditOp.SetOperand, target: compare.Id, payload: $$"""{ "slot": "right", "operand": { "kind": "literal", "text": {{JsonSerializer.Serialize(value)}} } }"""),
                            want => NodeById(want, compare.Id)["right"] = OperandJson("literal", value, "string"),
                            compare.Range);
                    }

                case 2:
                    {
                        // Only groups that stay groups: a rule body with two children, any other group with three.
                        var deletable = groups.Where(g => g.Group.Children.Count >= (g.Rule.Body == g.Group ? 2 : 3)).ToList();
                        if (deletable.Count == 0)
                        {
                            continue;
                        }

                        var (rule, group) = deletable[random.Next(deletable.Count)];
                        var at = random.Next(group.Children.Count);
                        var child = group.Children[at];
                        return (Edit(BlockEditOp.Delete, target: child.Id),
                            want =>
                            {
                                var children = NodeById(want, group.Id)["children"]!.AsArray();
                                children[at]!["id"]!.GetValue<string>().Should().Be(child.Id);
                                children.RemoveAt(at);
                            },
                            rule.Body == group ? rule.Range : group.Range);
                    }

                case 3:
                    {
                        // move: the child leaves its old parent and enters the new one at `index` (counted without it),
                        // keeping its id. Within one group it is a reorder; across groups the source must stay a group.
                        var sameGroup = random.Next(2) == 0;
                        var moves = (
                            from s in groups
                            from child in s.Group.Children.Select((c, i) => (Block: c, At: i))
                            where Movable(child.Block)
                            from d in groups
                            where sameGroup
                                ? d.Group == s.Group && s.Group.Children.Count >= 2
                                : d.Group != s.Group && s.Group.Children.Count >= (s.Rule.Body == s.Group ? 2 : 3)
                            select (Source: s, Child: child, Destination: d)).ToList();
                        if (moves.Count == 0)
                        {
                            continue;
                        }

                        var (source, (block, oldAt), destination) = moves[random.Next(moves.Count)];
                        var siblings = destination.Group.Children.Count(c => c.Id != block.Id);
                        var at = sameGroup
                            ? Enumerable.Range(0, siblings + 1).Where(i => i != oldAt).ElementAt(random.Next(siblings))
                            : random.Next(siblings + 1);
                        return (Edit(BlockEditOp.Move, target: block.Id, parent: destination.Group.Id, index: at),
                            want =>
                            {
                                // Across groups the moved block has a new parent id, and a non-body group on either
                                // side has new text and may have a new position, so 3.6.2 may give those new ids.
                                var changed = sameGroup ? [] : new[] { TopOf(source), TopOf(destination) }
                                    .OfType<string>().Distinct().Select(id => NodeById(want, id)).ToList();
                                var children = NodeById(want, source.Group.Id)["children"]!.AsArray();
                                var moved = children[oldAt]!;
                                moved["id"]!.GetValue<string>().Should().Be(block.Id);
                                children.RemoveAt(oldAt);
                                var into = NodeById(want, destination.Group.Id)["children"]!.AsArray();
                                into.Insert(at, moved);
                                if (!sameGroup)
                                {
                                    // Rule (3): a child of the destination may take the id an old child had at its position.
                                    var allowed = destination.Group.Children.Select(c => c.Id).Append(block.Id).ToList();
                                    foreach (var child in into)
                                    {
                                        child!["id"] = MaybeNew(allowed.Prepend(child["id"]!.GetValue<string>()).Distinct());
                                    }
                                }

                                changed.ForEach(MarkMaybeNew);
                            },
                            Cover(source.Rule.Range, destination.Rule.Range));
                    }

                case 4:
                    {
                        // setGroupKind between `or` and `not { }` on a group of compares. An `and` result is left out:
                        // the projector flattens an `and` chain into its body, so the group would not survive as one.
                        var regroupable = groups.Where(g => g.Rule.Body != g.Group && !everyBodies.Contains(g.Group.Id) &&
                            g.Group.Kind is GroupKind.Any or GroupKind.None && g.Group.Children.Count >= 2 &&
                            g.Group.Children.All(c => c is CompareBlock)).ToList();
                        if (regroupable.Count == 0)
                        {
                            continue;
                        }

                        var (_, group) = regroupable[random.Next(regroupable.Count)];
                        var (kind, explicitBody) = group.Kind == GroupKind.Any ? ("none", true) : ("any", false);
                        return (Edit(BlockEditOp.SetGroupKind, target: group.Id, payload: $$"""{ "kind": "{{kind}}", "explicitBody": {{(explicitBody ? "true" : "false")}} }"""),
                            want =>
                            {
                                // A new kind matches no 3.6.2 rule, so the group gets a new id and its children a new parent.
                                var node = NodeById(want, group.Id);
                                node["kind"] = kind;
                                node["explicitBody"] = explicitBody;
                                MarkMaybeNew(node["children"]);
                                node["id"] = NewId;
                            },
                            group.Range);
                    }

                default:
                    {
                        var (rule, group) = groups[random.Next(groups.Count)];
                        var at = random.Next(group.Children.Count + 1);
                        var leftType = InputRefType(model);
                        return (Edit(BlockEditOp.Insert, parent: group.Id, index: at,
                                payload: $$"""{ "kind": "compare", "op": "==", "left": { "kind": "ref", "text": "input.n{{n}}" }, "right": { "kind": "literal", "text": "{{n}}" } }"""),
                            want => NodeById(want, group.Id)["children"]!.AsArray().Insert(at, Canon(new JsonObject
                            {
                                ["id"] = FreshId,
                                ["kind"] = "compare",
                                ["op"] = "==",
                                ["left"] = OperandJson("ref", $"input.n{n}", leftType),
                                ["right"] = OperandJson("literal", $"{n}", "number"),
                            })),
                            rule.Range);
                    }
            }
        }
    }

    // The child of the rule body that holds `group`, or null when `group` is the rule body itself.
    private static string? TopOf((RuleBlock Rule, GroupBlock Group) at) => at.Rule.Body == at.Group
        ? null
        : at.Rule.Body!.Children.First(c => Descendants(c).Any(d => d.Id == at.Group.Id)).Id;

    // The smallest range covering both ranges.
    private static LspRange Cover(LspRange a, LspRange b) =>
        new(Before(a.Start, b.Start) ? a.Start : b.Start, Before(a.End, b.End) ? b.End : a.End);

    private static bool Before(Position x, Position y) => x.Line < y.Line || (x.Line == y.Line && x.Character < y.Character);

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
                throw new ArgumentOutOfRangeException(nameof(position), $"Line {position.Line} is past the end of the text.");
            }

            offset = next + 1;
        }

        return offset + position.Character;
    }

    // The id a block created by the edit gets is not known up front; ResolveFreshIds checks and fills it in.
    private const string FreshId = "<fresh>";

    // Placeholders for ids architecture.md 3.6.2 does not keep (matching needs the same kind and the same parent id):
    // NewId is a block that cannot match (a group whose kind changed); MaybeNew(ids) is a block that keeps one of `ids`
    // (its own, or by rule (3) an old sibling's at its position) or, when no matching rule applies (new parent, or text
    // and position both changed), gets a new one.
    private const string NewId = "<new>";
    private const string MaybeNewPrefix = "<new?>";

    private static string MaybeNew(IEnumerable<string> ids) => MaybeNewPrefix + string.Join('|', ids);

    // Marks `node` and every block below it MaybeNew.
    private static void MarkMaybeNew(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                if (o["id"] is JsonValue v && v.GetValue<string>() is var id && !id.StartsWith('<'))
                {
                    o["id"] = MaybeNew([id]);
                }

                foreach (var (_, value) in o.ToList())
                {
                    MarkMaybeNew(value);
                }

                break;
            case JsonArray a:
                foreach (var e in a)
                {
                    MarkMaybeNew(e);
                }

                break;
        }
    }

    // The whole wire model (uri, version, regoVersion, package, stale scope/ids, every rule and block with id, kind,
    // op, operand kind/text/type/expectedType, ...), with keys sorted and null members dropped. Only `range` is removed:
    // ranges after an edit shift by the edit's length, and the prefix/suffix byte check covers where the edit landed.
    private static JsonObject Canonical(ModuleModel model) =>
        (JsonObject)Canon(JsonSerializer.SerializeToNode(model, LspJson.Options))!;

    private static JsonNode? Canon(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o
            .Where(p => p.Key != "range" && p.Value is not null)
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, Canon(p.Value)))),
        JsonArray a => new JsonArray([.. a.Select(Canon)]),
        null => null,
        _ => node.DeepClone(),
    };

    private static JsonObject OperandJson(string kind, string text, string? type)
    {
        var operand = new JsonObject { ["kind"] = kind, ["text"] = text };
        if (type is not null)
        {
            operand["type"] = type;
        }

        return (JsonObject)Canon(operand)!;
    }

    private static JsonObject NodeById(JsonNode root, string id) =>
        FindNode(root, id) ?? throw new InvalidOperationException($"Block {id} is not in the expected model.");

    private static JsonObject? FindNode(JsonNode? node, string id) => node switch
    {
        JsonObject o when o["id"] is JsonValue v && v.GetValue<string>() == id => o,
        JsonObject o => o.Select(p => FindNode(p.Value, id)).FirstOrDefault(f => f is not null),
        JsonArray a => a.Select(e => FindNode(e, id)).FirstOrDefault(f => f is not null),
        _ => null,
    };

    // The type the checker gives every `input.` ref of the module (no schema, so one shared type or none): the type
    // an inserted `input.n<k>` ref must get.
    private static string? InputRefType(ModuleModel model)
    {
        var types = model.Rules.SelectMany(r => Descendants(r.Body)).SelectMany(Operands)
            .Where(o => o.Kind == OperandKind.Ref && o.Text.StartsWith("input.", StringComparison.Ordinal))
            .Select(o => o.Type).Distinct().ToList();
        types.Should().ContainSingle("without a schema every input ref has the same checker type");
        return types[0];
    }

    private static IEnumerable<Operand> Operands(ConditionBlock block) => block switch
    {
        CompareBlock c => [c.Left, c.Right],
        CallBlock c => c.Args,
        IterateBlock i => [i.Domain],
        AssignBlock a => [a.Value],
        _ => [],
    };

    private static HashSet<string> AllIds(ModuleModel model) =>
        [.. model.Rules.Select(r => r.Id), .. model.Rules.SelectMany(r => Descendants(r.Body)).Select(b => b.Id)];

    // Checks the block ids of the re-projection and fills the id placeholders of the expected model. Every id of `got`
    // must be non-empty and unique. For an insert (FreshId): outside the insert's parent group ids must be unchanged
    // (DeepEquals then checks them); inside it, architecture.md 3.6.2 rule (3) lets a new block take the id of the old
    // sibling at the same position, so each child id must be one of that group's previous child ids or an id the
    // original model never used. NewId and MaybeNew(id) (move, setGroupKind) are resolved position by position.
    // Returns a mismatch description, or null.
    private static string? ResolveFreshIds(JsonObject want, JsonObject got, ModuleModel original)
    {
        var gotIds = IdsOf(got).ToList();
        if (gotIds.Any(string.IsNullOrEmpty) || gotIds.Distinct(StringComparer.Ordinal).Count() != gotIds.Count)
        {
            return $"block ids are empty or duplicated: [{string.Join(", ", gotIds)}]";
        }

        var oldIds = AllIds(original);
        if (FindParentOfFresh(want) is not { } parent)
        {
            return ResolvePlaceholders(want, got, oldIds);
        }

        var parentId = parent["id"]!.GetValue<string>();
        var wantChildren = parent["children"]!.AsArray();
        if (FindNode(got, parentId)?["children"] is not JsonArray gotChildren || gotChildren.Count != wantChildren.Count)
        {
            return $"group {parentId} does not have {wantChildren.Count} children after the insert";
        }

        var oldChildIds = original.Rules.SelectMany(r => Descendants(r.Body)).OfType<GroupBlock>()
            .Single(g => g.Id == parentId).Children.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < wantChildren.Count; i++)
        {
            var id = gotChildren[i]!["id"]!.GetValue<string>();
            if (oldIds.Contains(id) && !oldChildIds.Contains(id))
            {
                return $"child {i} of {parentId} took the id {id} of a block outside that group";
            }

            wantChildren[i]!["id"] = id;
        }

        return null;
    }

    // Walks `want` and `got` in step and replaces every NewId / MaybeNew placeholder with the id at the same place in
    // `got`: NewId must be an id the original model never used; MaybeNew(id) may also be that id. Where the shapes
    // differ the walk stops and DeepEquals reports the mismatch.
    private static string? ResolvePlaceholders(JsonNode? want, JsonNode? got, HashSet<string> oldIds)
    {
        switch (want, got)
        {
            case (JsonObject w, JsonObject g):
                if (w["id"] is JsonValue wid && wid.GetValue<string>() is var placeholder && placeholder.StartsWith('<') &&
                    g["id"] is JsonValue gid && gid.GetValue<string>() is var id)
                {
                    var kept = placeholder.StartsWith(MaybeNewPrefix, StringComparison.Ordinal) ? placeholder[MaybeNewPrefix.Length..].Split('|') : [];
                    if (!kept.Contains(id) && oldIds.Contains(id))
                    {
                        return $"block {(kept.Length > 0 ? kept[0] : "(new)")} got the id {id} of a block it may not take ({string.Join(", ", kept)})";
                    }

                    w["id"] = id;
                }

                foreach (var (key, value) in w.ToList())
                {
                    if (ResolvePlaceholders(value, g[key], oldIds) is { } mismatch)
                    {
                        return mismatch;
                    }
                }

                return null;
            case (JsonArray w, JsonArray g) when w.Count == g.Count:
                return w.Select((e, i) => ResolvePlaceholders(e, g[i], oldIds)).FirstOrDefault(m => m is not null);
            default:
                return null;
        }
    }

    private static JsonObject? FindParentOfFresh(JsonNode? node) => node switch
    {
        JsonObject o when o["children"] is JsonArray c && c.Any(e => e?["id"]?.GetValue<string>() == FreshId) => o,
        JsonObject o => o.Select(p => FindParentOfFresh(p.Value)).FirstOrDefault(f => f is not null),
        JsonArray a => a.Select(FindParentOfFresh).FirstOrDefault(f => f is not null),
        _ => null,
    };

    private static IEnumerable<string> IdsOf(JsonNode? node) => node switch
    {
        JsonObject o => (o["id"] is JsonValue v ? [v.GetValue<string>()] : Enumerable.Empty<string>())
            .Concat(o.Where(p => p.Key != "staleRuleIds").SelectMany(p => IdsOf(p.Value))),
        JsonArray a => a.SelectMany(IdsOf),
        _ => [],
    };
    /// <summary>One server session and its JSON-RPC client over two in-memory pipes.</summary>
    private sealed class EditSession : IAsyncDisposable
    {
        private readonly System.Diagnostics.Metrics.Meter meter = new("Forge.E2E.BlockEditPlanner." + Guid.NewGuid().ToString("N"));
        private readonly LanguageServerSession server;

        public EditSession()
        {
            var toServer = new Pipe();
            var toClient = new Pipe();
            this.server = LanguageServerSession.Start(
                new HeaderDelimitedMessageHandler(toClient.Writer, toServer.Reader, LanguageServerSession.CreateMessageFormatter()),
                new NoFilesWorkspaceLoader(),
                new LanguageServerOptions { Capabilities = Capabilities.Opa_1_23_0, Scheduler = this.Scheduler, Meter = this.meter });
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

        private sealed class ClientTarget(EditSession owner)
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
    private sealed class NoFilesWorkspaceLoader : IWorkspaceLoader
    {
        public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(WorkspaceContent.Empty);
    }
}
