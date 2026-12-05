// -----------------------------------------------------------------------
// <copyright file="read-only-canvasSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;

using System.Text.Json.Nodes;
using FluentAssertions;
using Reqnroll;

/// <summary>
/// Step definitions for <c>read-only-canvas.feature</c> (Stage 8.2). Each scenario runs a QA-owned Vitest spec over the
/// QA roles.rego <c>ModuleModel</c> fixture with the real <c>BlockCanvas</c>, <c>useCanvasSelection</c> and
/// <c>EditorBridge</c> in jsdom (<see cref="DesignerVitest"/>), then asserts the DOM census or selection trace the spec
/// recorded. "the designer node_modules restored by npm ci" is bound by <see cref="DesignerShellAndMonacoEditorSteps"/>.
/// </summary>
[Binding]
public sealed class ReadOnlyCanvasSteps
{
    private const string Fixture = "roles-fixture.ts";

    private const string Wiring = "designer-wiring.tsx";

    private readonly IReqnrollOutputHelper output;

    // E2E-P8-08: the When steps queue the actions; the selection spec plays them all, in order, before the first Then.
    private readonly JsonArray selectionActions = [];

    private string? staleScope;
    private List<string> staleRuleIds = [];
    private bool editorMocked;
    private JsonObject? observation;

    public ReadOnlyCanvasSteps(IReqnrollOutputHelper output) => this.output = output;

    private JsonObject Observation => this.observation ?? throw new InvalidOperationException("No Vitest spec has run yet.");

    // ---------------- fixture ----------------
    [Given(@"^the roles\.rego fixture model with staleScope ""(none|rules|module)"" and no stale rules$")]
    public void GivenFixtureFresh(string scope) => this.staleScope = scope;

    [Given(@"^the roles\.rego fixture model with staleScope ""(none|rules|module)"" and the stale rule ""([^""]+)""$")]
    public void GivenFixtureWithStaleRule(string scope, string ruleId)
    {
        this.staleScope = scope;
        this.staleRuleIds = [ruleId];
    }

    // ---------------- E2E-P8-05 / -06 / -07 rendering ----------------
    [When(@"^the canvas is rendered in jsdom$")]
    public Task WhenRendered() => this.RenderAsync(clickEditInText: false);

    [When(@"^the canvas is rendered in jsdom and ""Edit in text editor"" is clicked on each code card in turn$")]
    public Task WhenRenderedAndEditInTextClicked()
    {
        this.editorMocked.Should().BeTrue("the code cards reveal their text through the mocked Monaco editor");
        return this.RenderAsync(clickEditInText: true);
    }

    private async Task RenderAsync(bool clickEditInText)
    {
        this.staleScope.Should().NotBeNull("a fixture staleness is set first");
        var input = new JsonObject
        {
            ["staleScope"] = this.staleScope,
            ["staleRuleIds"] = new JsonArray([.. this.staleRuleIds.Select(id => (JsonNode)id)]),
            ["editInText"] = clickEditInText,
        };
        this.observation = await DesignerVitest.RunSpecAsync("canvas-render.e2e.test.tsx", "canvas render", input, this.output, Fixture, Wiring);

        var canvas = this.Observation["canvas"]!;
        ((bool)canvas["present"]!).Should().BeTrue("the canvas renders for a model");
        ((string?)canvas["staleScope"]).Should().Be(this.staleScope);
        if (this.staleRuleIds.Count > 0)
        {
            this.Block(this.staleRuleIds[0])["isRule"]!.GetValue<bool>().Should().BeTrue("the stale id names a fixture rule");
        }
    }

    [Then(@"^the fixture holds the rule kinds ""([^""]+)""$")]
    public void ThenRuleKinds(string kinds) => Strings(this.Observation["ruleKinds"]).Should().BeEquivalentTo(List(kinds));

    [Then(@"^the fixture holds the condition kinds ""([^""]+)""$")]
    public void ThenConditionKinds(string kinds) => Strings(this.Observation["conditionKinds"]).Should().BeEquivalentTo(List(kinds));

    [Then(@"^the fixture holds the operand kinds ""([^""]+)""$")]
    public void ThenOperandKinds(string kinds) => Strings(this.Observation["operandKinds"]).Should().BeEquivalentTo(List(kinds));

    [Then(@"^every rule and condition block has exactly one DOM node with its data-block-id and data-block-kind$")]
    public void ThenEveryBlockHasNode()
    {
        var blocks = this.Blocks();
        blocks.Should().HaveCountGreaterThan(20, "the fixture is the full every-kind module");
        foreach (var block in blocks)
        {
            var id = (string)block["id"]!;
            ((int)block["nodes"]!).Should().Be(1, "block {0} has exactly one node", id);
            ((string?)block["domKind"]).Should().Be((string?)block["kind"], "block {0} carries its kind", id);
        }
    }

    [Then(@"^every block still has its DOM node$")]
    public void ThenEveryBlockStillRendered() =>
        this.Blocks().Should().OnlyContain(b => (int)b["nodes"]! == 1, "a stale module still shows its last projection");

    [Then(@"^every operand kind of the fixture is rendered$")]
    public void ThenOperandKindsRendered() =>
        Strings(this.Observation["renderedOperandKinds"]).Should().BeEquivalentTo(Strings(this.Observation["operandKinds"]));

    [Then(@"^the empty slot is rendered as ""([^""]+)""$")]
    public void ThenEmptySlot(string text) => Strings(this.Observation["emptySlots"]).Should().Equal(text);

    [Then(@"^the code rule ""([^""]+)"" card shows exactly the text:$")]
    public void ThenCodeRuleText(string id, string text)
    {
        var block = this.Block(id);
        ((string?)block["kind"]).Should().Be("code");
        block["isRule"]!.GetValue<bool>().Should().BeTrue();
        var expected = text.Replace("\r\n", "\n");
        ((string?)block["text"]).Should().Be(expected, "the fixture's code rule text is the Gherkin text");
        ((string?)block["codeCardText"]).Should().Be(expected, "the card shows the exact source slice, whitespace included");
    }

    [Then(@"^the code condition ""([^""]+)"" card shows exactly the text ""(.+)""$")]
    public void ThenCodeConditionText(string id, string text)
    {
        var block = this.Block(id);
        ((string?)block["kind"]).Should().Be("code");
        block["isRule"]!.GetValue<bool>().Should().BeFalse();
        ((string?)block["text"]).Should().Be(text);
        ((string?)block["codeCardText"]).Should().Be(text);
    }

    [Then(@"^every code card's only action is ""([^""]+)""$")]
    public void ThenCodeCardAction(string action)
    {
        var codeBlocks = this.Blocks().Where(b => (string?)b["kind"] == "code").ToList();
        codeBlocks.Should().HaveCount(2, "the fixture holds one code rule and one code condition");
        foreach (var block in codeBlocks)
        {
            Strings(block["codeCardActions"]).Should().Equal([action], "code block {0} offers only the text editor", (string?)block["id"]);
        }
    }

    [Then(@"^each ""Edit in text editor"" click set Monaco's selection to exactly that card's range, revealed it once and focused Monaco$")]
    public void ThenEditInTextReveals()
    {
        var clicks = this.EditInTextClicks();
        var codeIds = this.Blocks().Where(b => (string?)b["kind"] == "code").Select(b => (string?)b["id"]).ToList();
        clicks.Select(c => (string?)c["id"]).Should().BeEquivalentTo(codeIds, "every code card's button was clicked");
        foreach (var click in clicks)
        {
            var id = (string?)click["id"];
            ((string?)click["buttonText"]).Should().Be("Edit in text editor");
            var expected = MonacoRange(click["range"]!);
            var calls = click["editorCalls"]!;
            Ranges(calls["setSelection"]).Should().Equal([expected], "code card {0} selects its whole range, once", id);
            Ranges(calls["reveal"]).Should().Equal([expected], "code card {0} scrolls its range into view, once", id);
            ((int)calls["focus"]!).Should().Be(1, "a fresh code card hands the keyboard to Monaco ({0})", id);
        }
    }

    [Then(@"^no ""Edit in text editor"" click selected a canvas block$")]
    public void ThenEditInTextSelectsNothing()
    {
        foreach (var click in this.EditInTextClicks())
        {
            click["selected"]!.AsArray().Should().BeEmpty("a code block is never a canvas selection ({0})", (string?)click["id"]);
            click["selectedClass"]!.AsArray().Should().BeEmpty();
        }
    }

    [Then(@"^no read-only banner is shown$")]
    public void ThenNoBanner() => this.Observation["canvas"]!["banners"]!.AsArray().Should().BeEmpty();

    [Then(@"^rule ""([^""]+)"" is greyed with the badge ""([^""]+)""$")]
    public void ThenRuleStaleBadge(string id, string badge)
    {
        var rule = this.Block(id);
        rule["dataStale"]!.GetValue<bool>().Should().BeTrue();
        rule["greyed"]!.GetValue<bool>().Should().BeTrue("a stale rule is visibly greyed");
        ((string?)rule["staleBadge"]).Should().Be(badge);
    }

    [Then(@"^rule ""([^""]+)"" and every block inside it have no drag handle and no drop target$")]
    public void ThenRuleInert(string id)
    {
        var rule = this.Block(id);
        ((int)rule["subtreeDragHandles"]!).Should().Be(0);
        ((int)rule["subtreeDropTargets"]!).Should().Be(0);
        var inside = this.InRule(id);
        inside.Should().HaveCountGreaterThan(1, "the rule has conditions, so the check is not vacuous");
        foreach (var block in inside)
        {
            ((int)block["ownDragHandles"]!).Should().Be(0, "{0} is inside a stale rule", (string?)block["id"]);
            block["dropTarget"]!.GetValue<bool>().Should().BeFalse("{0} is inside a stale rule", (string?)block["id"]);
            ((string?)block["draggable"] ?? "false").Should().Be("false", "{0} is not draggable", (string?)block["id"]);
        }
    }

    [Then(@"^rule ""([^""]+)"" and every block inside it are aria-readonly$")]
    public void ThenRuleAriaReadonly(string id) =>
        this.InRule(id).Should().OnlyContain(b => (string?)b["ariaReadonly"] == "true");

    [Then(@"^no rule other than ""([^""]+)"" shows a stale badge$")]
    public void ThenOnlyStaleBadge(string id)
    {
        foreach (var rule in this.Rules().Where(r => (string?)r["id"] != id))
        {
            ((string?)rule["staleBadge"]).Should().BeNull("{0} is fresh", (string?)rule["id"]);
            rule["dataStale"]!.GetValue<bool>().Should().BeFalse("{0} is fresh", (string?)rule["id"]);
        }
    }

    [Then(@"^the rules ""([^""]+)"" each have their own drag handle$")]
    public void ThenRulesHaveHandles(string ids)
    {
        foreach (var id in List(ids))
        {
            var rule = this.Block(id);
            ((int)rule["ownDragHandles"]!).Should().Be(1, "fresh rule {0} is interactive", id);
            ((string?)rule["ariaReadonly"]).Should().Be("false", "fresh rule {0} is interactive", id);
        }
    }

    [Then(@"^the rules ""([^""]+)"" each expose a drop target for their top group$")]
    public void ThenRulesHaveDropTargets(string ids)
    {
        foreach (var id in List(ids))
        {
            var top = this.InRule(id).FirstOrDefault(b => !b["isRule"]!.GetValue<bool>());
            top.Should().NotBeNull("rule {0} has a body", id);
            ((string?)top!["kind"]).Should().BeOneOf("all", "any", "none");
            top["dropTarget"]!.GetValue<bool>().Should().BeTrue("the top group of fresh rule {0} accepts drops", id);
        }
    }

    [Then(@"^the code rule ""([^""]+)"" has no drag handle and no drop target$")]
    public void ThenCodeRuleInert(string id)
    {
        var rule = this.Block(id);
        ((string?)rule["kind"]).Should().Be("code");
        ((int)rule["subtreeDragHandles"]!).Should().Be(0);
        ((int)rule["subtreeDropTargets"]!).Should().Be(0);
        ((string?)rule["ariaReadonly"]).Should().Be("true");
        ((string?)rule["draggable"] ?? "false").Should().Be("false", "a code rule is not draggable");
    }

    [Then(@"^exactly one read-only banner is shown with the text ""([^""]+)""$")]
    public void ThenBanner(string text)
    {
        var banners = this.Observation["canvas"]!["banners"]!.AsArray();
        banners.Should().HaveCount(1);
        ((string?)banners[0]!["text"]).Should().Be(text);
        ((string?)banners[0]!["role"]).Should().Be("status", "the banner is announced");
    }

    [Then(@"^the canvas is marked aria-readonly$")]
    public void ThenCanvasReadonly() => ((string?)this.Observation["canvas"]!["ariaReadonly"]).Should().Be("true");

    [Then(@"^no element in the canvas has a drag handle$")]
    public void ThenNoHandles() => ((int)this.Observation["canvas"]!["dragHandles"]!).Should().Be(0);

    [Then(@"^no element in the canvas is a drop target or draggable$")]
    public void ThenNoDropTargets()
    {
        ((int)this.Observation["canvas"]!["dropTargets"]!).Should().Be(0);
        ((int)this.Observation["canvas"]!["draggables"]!).Should().Be(0);
    }

    [Then(@"^every rule shows the badge ""([^""]+)""$")]
    public void ThenEveryRuleBadge(string badge)
    {
        var rules = this.Rules();
        rules.Should().HaveCount(7);
        rules.Should().OnlyContain(r => (string?)r["staleBadge"] == badge);
    }

    // ---------------- E2E-P8-08 selection syncs both ways, but not through code or stale rules ----------------
    [Given(@"^the canvas is wired to a mocked Monaco editor over roles\.rego$")]
    public void GivenMockedEditor()
    {
        this.staleScope.Should().Be("none", "the canvas starts from a fresh module");
        this.editorMocked = true;
    }

    [When(@"^the Monaco cursor moves, in turn, into:$")]
    public void WhenCursorMoves(DataTable table)
    {
        this.editorMocked.Should().BeTrue("the canvas never reaches a real Monaco");
        table.Rows.Should().NotBeEmpty();
        foreach (var row in table.Rows)
        {
            this.selectionActions.Add(new JsonObject { ["type"] = "move", ["text"] = row["text"] });
        }
    }

    [When(@"^the canvas block ""([^""]+)"" is clicked$")]
    public void WhenBlockClicked(string id)
    {
        this.editorMocked.Should().BeTrue("the click reveals through the mocked Monaco editor");
        this.selectionActions.Add(new JsonObject { ["type"] = "click", ["id"] = id });
    }

    [When(@"^the model refreshes with staleScope ""(none|rules|module)"" and the stale rule ""([^""]+)""$")]
    public void WhenModelRefreshes(string scope, string ruleId)
    {
        this.editorMocked.Should().BeTrue("the refresh re-renders the wired canvas");
        this.selectionActions.Add(new JsonObject { ["type"] = "refresh", ["staleScope"] = scope, ["staleRuleIds"] = new JsonArray((JsonNode)ruleId) });
    }

    [Then(@"^no canvas block was selected before the first move$")]
    public async Task ThenNothingInitiallySelected()
    {
        await this.PlaySelectionAsync();
        this.Observation["initiallySelected"]!.AsArray().Should().BeEmpty();
    }

    [Then(@"^after each move the cursor lies in the rule and the canvas selection is:$")]
    public async Task ThenSelectionTrace(DataTable table)
    {
        await this.PlaySelectionAsync();
        var moves = this.Actions("move");
        moves.Should().HaveCount(table.RowCount);
        for (var i = 0; i < table.RowCount; i++)
        {
            var row = table.Rows[i];
            var move = moves[i];
            ((string?)move["text"]).Should().Be(row["text"]);
            Strings(move["containingRules"]).Should().Equal([row["rule"]], "move {0} lands inside rule {1} only", i + 1, row["rule"]);

            string[] expected = string.IsNullOrWhiteSpace(row["selected"]) ? [] : [row["selected"]];
            Strings(move["selected"]).Should().Equal(expected, "the canvas selection after move {0} ({1})", i + 1, row["text"]);
            Strings(move["selectedClass"]).Should().Equal(expected, "the selected styling after move {0}", i + 1);
        }

        moves.Should().Contain(m => m["selected"]!.AsArray().Count > 0, "a fresh rule's block is selected, so the trace is not vacuous");
        moves.Should().Contain(m => m["selected"]!.AsArray().Count == 0, "a code rule's range selects nothing");
    }

    [Then(@"^neither the code rule ""([^""]+)"" nor the code condition ""([^""]+)"" was ever selected$")]
    public async Task ThenCodeNeverSelected(string ruleId, string conditionId)
    {
        await this.PlaySelectionAsync();
        foreach (var action in this.Actions())
        {
            Strings(action["selected"]).Should().NotContain([ruleId, conditionId], "after the {0} action", (string?)action["type"]);
        }
    }

    [Then(@"^the cursor moves never made the canvas move or focus Monaco$")]
    public async Task ThenNoReveal()
    {
        await this.PlaySelectionAsync();
        foreach (var move in this.Actions("move"))
        {
            var calls = move["editorCalls"]!;
            calls["setSelection"]!.AsArray().Should().BeEmpty("moving into {0} only selects on the canvas", (string?)move["text"]);
            calls["reveal"]!.AsArray().Should().BeEmpty("moving into {0} never scrolls Monaco", (string?)move["text"]);
            ((int)calls["focus"]!).Should().Be(0, "moving into {0} never focuses Monaco", (string?)move["text"]);
        }
    }

    [Then(@"^the click selected only ""([^""]+)"" and set Monaco's selection to exactly its range, once$")]
    public async Task ThenClickSelects(string id)
    {
        var click = await this.ClickAsync(id);
        Strings(click["selected"]).Should().Equal([id], "the clicked block is the canvas selection");
        Strings(click["selectedClass"]).Should().Equal([id]);
        Ranges(click["editorCalls"]!["setSelection"]).Should().Equal([MonacoRange(click["blockRange"]!)], "the click selects the block's range in Monaco");
    }

    [Then(@"^the click revealed that range in Monaco once without focusing it$")]
    public async Task ThenClickReveals()
    {
        await this.PlaySelectionAsync();
        var click = this.Actions("click").Should().ContainSingle("the scenario clicks one block").Which;
        Ranges(click["editorCalls"]!["reveal"]).Should().Equal([MonacoRange(click["blockRange"]!)], "the range is scrolled into view, once");
        ((int)click["editorCalls"]!["focus"]!).Should().Be(0, "a canvas click keeps the keyboard on the canvas");
    }

    [Then(@"^the click left Monaco's cursor at the start of ""([^""]+)"", inside ""([^""]+)"" too, without selecting ""\2""$")]
    public async Task ThenClickCursorNotEchoed(string id, string innerId)
    {
        var click = await this.ClickAsync(id);
        var start = MonacoRange(click["blockRange"]!);
        var cursor = click["cursorAfter"]!;
        ((int)cursor["lineNumber"]!, (int)cursor["column"]!).Should().Be((start.StartLine, start.StartColumn), "Monaco's selection starts at the block");
        Strings(click["blocksAtCursor"]).Should().Contain(innerId, "the cursor also lies in the inner block, so the check is not vacuous");
        Strings(click["selected"]).Should().Equal([id], "the reveal's own cursor move must not re-select {0}", innerId);
    }

    [Then(@"^the refresh made only ""([^""]+)"" stale and kept the clicked ""([^""]+)"" selected without touching Monaco$")]
    public async Task ThenRefresh(string ruleId, string id)
    {
        await this.PlaySelectionAsync();
        var refresh = this.Actions("refresh").Should().ContainSingle("the scenario refreshes the model once").Which;
        Strings(refresh["staleRules"]).Should().Equal([ruleId]);
        Strings(refresh["selected"]).Should().Equal([id], "a click selection survives a refresh while its id does");
        refresh["editorCalls"]!["setSelection"]!.AsArray().Should().BeEmpty();
        refresh["editorCalls"]!["reveal"]!.AsArray().Should().BeEmpty();
        ((int)refresh["editorCalls"]!["focus"]!).Should().Be(0);
    }

    [Then(@"^the move into the stale rule ""([^""]+)"" landed inside its block ""([^""]+)"" and cleared the selection$")]
    public async Task ThenStaleMove(string ruleId, string blockId)
    {
        await this.PlaySelectionAsync();
        var actions = this.Actions();
        var refreshAt = actions.FindIndex(a => (string?)a["type"] == "refresh");
        refreshAt.Should().BeGreaterThan(-1, "the rule is made stale first");
        var staleMoves = actions.Skip(refreshAt + 1)
            .Where(a => (string?)a["type"] == "move" && Strings(a["containingRules"]).SequenceEqual([ruleId]))
            .ToList();
        staleMoves.Should().NotBeEmpty("the cursor moves into {0} after it went stale", ruleId);
        foreach (var move in staleMoves)
        {
            Strings(move["containingBlocks"]).Should().Contain(blockId, "the cursor lies on a block a fresh rule would select");
            move["selected"]!.AsArray().Should().BeEmpty("a stale rule's cached ranges never drive the selection");
            move["selectedClass"]!.AsArray().Should().BeEmpty();
        }
    }

    // ---------------- helpers ----------------
    private async Task PlaySelectionAsync()
    {
        if (this.observation is not null)
        {
            return;
        }

        this.selectionActions.Should().NotBeEmpty("the When steps queue the selection actions");
        this.observation = await DesignerVitest.RunSpecAsync(
            "selection-sync.e2e.test.tsx",
            "selection sync",
            new JsonObject { ["actions"] = this.selectionActions.DeepClone() },
            this.output,
            Fixture,
            Wiring);
        this.Actions().Select(a => (string?)a["type"]).Should().Equal(this.selectionActions.Select(a => (string?)a!["type"]), "the spec plays every action in order");
    }

    private async Task<JsonObject> ClickAsync(string id)
    {
        await this.PlaySelectionAsync();
        return this.Actions("click").Should().ContainSingle(a => (string?)a["id"] == id, "the scenario clicks {0}", id).Which;
    }

    private List<JsonObject> Actions(string? type = null) =>
        this.Observation["actions"]!.AsArray().Select(a => a!.AsObject()).Where(a => type is null || (string?)a["type"] == type).ToList();

    private List<JsonObject> EditInTextClicks()
    {
        var clicks = this.Observation["editInText"] ?? throw new InvalidOperationException("The spec did not click the code cards.");
        return clicks.AsArray().Select(c => c!.AsObject()).ToList();
    }

    private List<JsonObject> Blocks() => this.Observation["blocks"]!.AsArray().Select(b => b!.AsObject()).ToList();

    private List<JsonObject> Rules() => this.Blocks().Where(b => b["isRule"]!.GetValue<bool>()).ToList();

    private List<JsonObject> InRule(string ruleId) => this.Blocks().Where(b => (string?)b["ruleId"] == ruleId).ToList();

    private JsonObject Block(string id) =>
        this.Blocks().SingleOrDefault(b => (string?)b["id"] == id) ?? throw new InvalidOperationException($"Block {id} is not in the fixture.");

    private static IEnumerable<string?> Strings(JsonNode? array) => array!.AsArray().Select(n => (string?)n);

    private static string[] List(string csv) => csv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    // The 1-based Monaco range of a 0-based LSP range, converted here independently of the designer's EditorBridge.
    private static MonacoSelection MonacoRange(JsonNode lspRange) => new(
        (int)lspRange["start"]!["line"]! + 1,
        (int)lspRange["start"]!["character"]! + 1,
        (int)lspRange["end"]!["line"]! + 1,
        (int)lspRange["end"]!["character"]! + 1);

    private static List<MonacoSelection> Ranges(JsonNode? array) =>
        array!.AsArray().Select(r => new MonacoSelection((int)r!["startLineNumber"]!, (int)r["startColumn"]!, (int)r["endLineNumber"]!, (int)r["endColumn"]!)).ToList();

    private sealed record MonacoSelection(int StartLine, int StartColumn, int EndLine, int EndColumn);
}
