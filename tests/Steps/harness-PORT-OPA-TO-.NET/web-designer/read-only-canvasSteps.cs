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

    private readonly IReqnrollOutputHelper output;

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
    public async Task WhenRendered()
    {
        this.staleScope.Should().NotBeNull("a fixture staleness is set first");
        var input = new JsonObject
        {
            ["staleScope"] = this.staleScope,
            ["staleRuleIds"] = new JsonArray([.. this.staleRuleIds.Select(id => (JsonNode)id)]),
        };
        this.observation = await DesignerVitest.RunSpecAsync("canvas-render.e2e.test.tsx", "canvas render", input, this.output, Fixture);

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

    // ---------------- E2E-P8-08 selection sync excludes code ----------------
    [Given(@"^the canvas is wired to a mocked Monaco editor over roles\.rego$")]
    public void GivenMockedEditor()
    {
        this.staleScope.Should().Be("none", "selection sync is checked on a fresh module");
        this.editorMocked = true;
    }

    [When(@"^the Monaco cursor moves, in turn, into:$")]
    public async Task WhenCursorMoves(DataTable table)
    {
        this.editorMocked.Should().BeTrue("the canvas never reaches a real Monaco");
        var moves = new JsonArray([.. table.Rows.Select(r => (JsonNode)new JsonObject { ["text"] = r["text"] })]);
        moves.Should().NotBeEmpty();
        this.observation = await DesignerVitest.RunSpecAsync(
            "selection-sync.e2e.test.tsx",
            "selection sync",
            new JsonObject { ["moves"] = moves },
            this.output,
            Fixture);
        this.Moves().Select(m => (string?)m["text"]).Should().Equal(table.Rows.Select(r => r["text"]));
    }

    [Then(@"^no canvas block was selected before the first move$")]
    public void ThenNothingInitiallySelected() => this.Observation["initiallySelected"]!.AsArray().Should().BeEmpty();

    [Then(@"^after each move the cursor lies in the rule and the canvas selection is:$")]
    public void ThenSelectionTrace(DataTable table)
    {
        var moves = this.Moves();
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
    public void ThenCodeNeverSelected(string ruleId, string conditionId)
    {
        foreach (var move in this.Moves())
        {
            Strings(move["selected"]).Should().NotContain([ruleId, conditionId]);
        }
    }

    [Then(@"^the cursor moves never made the canvas move or focus Monaco$")]
    public void ThenNoReveal()
    {
        var calls = this.Observation["editorCalls"]!;
        ((int)calls["setSelection"]!).Should().Be(0);
        ((int)calls["reveal"]!).Should().Be(0);
        ((int)calls["focus"]!).Should().Be(0);
    }

    // ---------------- helpers ----------------
    private List<JsonObject> Blocks() => this.Observation["blocks"]!.AsArray().Select(b => b!.AsObject()).ToList();

    private List<JsonObject> Rules() => this.Blocks().Where(b => b["isRule"]!.GetValue<bool>()).ToList();

    private List<JsonObject> InRule(string ruleId) => this.Blocks().Where(b => (string?)b["ruleId"] == ruleId).ToList();

    private JsonObject Block(string id) =>
        this.Blocks().SingleOrDefault(b => (string?)b["id"] == id) ?? throw new InvalidOperationException($"Block {id} is not in the fixture.");

    private List<JsonObject> Moves() => this.Observation["moves"]!.AsArray().Select(m => m!.AsObject()).ToList();

    private static IEnumerable<string?> Strings(JsonNode? array) => array!.AsArray().Select(n => (string?)n);

    private static string[] List(string csv) => csv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
