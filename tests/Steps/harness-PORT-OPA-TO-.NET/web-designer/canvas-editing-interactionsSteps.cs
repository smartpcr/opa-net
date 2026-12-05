// -----------------------------------------------------------------------
// <copyright file="canvas-editing-interactionsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;

using System.Text.Json.Nodes;
using FluentAssertions;
using Reqnroll;

/// <summary>
/// Step definitions for <c>canvas-editing-interactions.feature</c> (Stage 8.3). The When steps queue actions; the first
/// Then after them plays every queued action from a fresh render in the QA-owned Vitest spec
/// <c>canvas-editing.e2e.test.tsx</c> (<see cref="DesignerVitest"/>), which drives the real designer modules over a
/// mocked LSP server and a mocked Monaco text model and records one snapshot per action. Each Then asserts the snapshot
/// of the latest queued action (or the whole trace). "the designer node_modules restored by npm ci" is bound by
/// <see cref="DesignerShellAndMonacoEditorSteps"/>.
/// </summary>
[Binding]
public sealed class CanvasEditingInteractionsSteps
{
    private const string ApplyBlockEdit = "rego/applyBlockEdit";

    private const string BlockModel = "rego/blockModel";

    private const string Source = @"^the user drops the (palette|schema field|block|rule) ""([^""]+)""(?: block)? ";

    private readonly IReqnrollOutputHelper output;
    private readonly JsonArray actions = [];
    private readonly List<string> replacedWith = [];

    private int? editorVersion;
    private int? firstReplyAction;
    private List<(string Replace, string With)> appliedEdits = [];
    private JsonObject? observation;
    private int playedActions = -1;

    public CanvasEditingInteractionsSteps(IReqnrollOutputHelper output) => this.output = output;

    private JsonArray Steps => this.Play()["steps"]!.AsArray();

    private JsonNode Current => this.Steps[^1]!;

    private JsonArray Requests => this.Current["edits"]!.AsArray();

    // ---------------- fixture ----------------
    [Given(@"^the roles\.rego model rendered on the canvas over a mocked LSP connection with the editor at version (\d+)$")]
    public void GivenRendered(int version) => this.editorVersion = version;

    // ---------------- gestures ----------------
    [When(Source + @"before the block ""([^""]+)""$")]
    public void WhenDroppedBefore(string kind, string id, string block) => this.Drag(kind, id, $"block:{block}");

    [When(Source + @"at the end of the group ""([^""]+)""$")]
    public void WhenDroppedAtGroupEnd(string kind, string id, string group) => this.Drag(kind, id, $"group-end:{group}");

    [When(Source + @"on the ""([^""]+)"" slot of ""([^""]+)""$")]
    public void WhenDroppedOnSlot(string kind, string id, string slot, string block) => this.Drag(kind, id, $"operand:{block}:{slot}");

    [When(@"^the user sets the kind of the group ""([^""]+)"" to ""(all|any|none)"" in the inspector$")]
    public void WhenGroupKindSet(string group, string kind)
    {
        this.Queue(new JsonObject { ["do"] = "select", ["block"] = group });
        this.Queue(new JsonObject { ["do"] = "groupKind", ["kind"] = kind });
    }

    [When(@"^the palette ""([^""]+)"" block hovers over the end of the group ""([^""]+)""$")]
    public void WhenPaletteHovers(string key, string group) =>
        this.Queue(new JsonObject { ["do"] = "hover", ["source"] = $"palette:{key}", ["target"] = $"group-end:{group}" });

    [When(@"^the drop is released$")]
    public void WhenReleased() => this.Queue(new JsonObject { ["do"] = "release" });

    [When(@"^the user types ""([^""]*)"" after ""([^""]+)""$")]
    public void WhenTypes(string text, string after) => this.Queue(new JsonObject { ["do"] = "type", ["after"] = after, ["text"] = text });

    [When(@"^Monaco (undo|redo) is invoked once$")]
    public void WhenUndoRedo(string command) => this.Queue(new JsonObject { ["do"] = command });

    [When(@"^(\d+) ms pass$")]
    public void WhenIdle(int ms) => this.Queue(new JsonObject { ["do"] = "idle", ["ms"] = ms });

    // ---------------- server replies ----------------
    [When(@"^the server replies to request (\d+) with applied edits for version (\d+):$")]
    public void WhenApplied(int request, int version, Table table)
    {
        var edits = table.Rows.Select(row => (Replace: Unescape(row["replace"]), With: Unescape(row["with"]))).ToList();
        edits.Should().NotBeEmpty();
        this.appliedEdits = edits;
        this.replacedWith.AddRange(edits.Select(e => e.With));
        this.firstReplyAction ??= this.actions.Count;
        this.Queue(new JsonObject
        {
            ["do"] = "reply",
            ["request"] = request,
            ["reply"] = new JsonObject
            {
                ["kind"] = "applied",
                ["version"] = version,
                ["edits"] = new JsonArray([.. edits.Select(e => (JsonNode)new JsonObject { ["replace"] = e.Replace, ["with"] = e.With })]),
            },
        });
    }

    [When(@"^the server rejects request (\d+) at version (\d+) with code ""([^""]+)"" and reason ""(.+)""$")]
    public void WhenRejected(int request, int version, string code, string reason)
    {
        this.firstReplyAction ??= this.actions.Count;
        this.Queue(new JsonObject
        {
            ["do"] = "reply",
            ["request"] = request,
            ["reply"] = new JsonObject { ["kind"] = "rejected", ["version"] = version, ["code"] = code, ["reason"] = reason },
        });
    }

    [When(@"^the server answers request (\d+) with JSON-RPC error (-?\d+) ""([^""]+)""$")]
    public void WhenRpcError(int request, int code, string message) =>
        this.Queue(new JsonObject { ["do"] = "replyError", ["request"] = request, ["code"] = code, ["message"] = message });

    // ---------------- requests ----------------
    [Then(@"^exactly (one|two) ""rego/applyBlockEdit"" requests? (?:is|are) sent$")]
    public void ThenRequestCount(string count)
    {
        var expected = count == "one" ? 1 : 2;
        this.Requests.Should().HaveCount(expected, "each gesture sends one request, retried at most once");
        this.Wire(ApplyBlockEdit).Should().HaveCount(expected, "the wire carries exactly the recorded requests");
    }

    [Then(@"^request (\d+) addresses roles\.rego at version (\d+)$")]
    public void ThenRequestAddresses(int request, int version)
    {
        var edit = this.Request(request);
        ((string?)edit["uri"]).Should().Be((string?)this.Play()["uri"]);
        ((int)edit["version"]!).Should().Be(version);
    }

    [Then(@"^request (\d+) carries op ""(\w+)"", parent ""([^""]+)"", target ""([^""]+)"" and index ""([^""]+)""$")]
    public void ThenRequestAddressing(int request, string op, string parent, string target, string index)
    {
        var edit = this.Request(request).AsObject();
        ((string?)edit["op"]).Should().Be(op);
        AssertField(edit, "parent", parent);
        AssertField(edit, "target", target);
        AssertField(edit, "index", index);
    }

    [Then(@"^request (\d+) has the payload (\{.*\})$")]
    public void ThenRequestPayload(int request, string payload)
    {
        var actual = this.Request(request)["payload"];
        JsonNode.DeepEquals(actual, JsonNode.Parse(payload)).Should().BeTrue($"the payload is {payload} but was {actual?.ToJsonString()}");
    }

    [Then(@"^request (\d+) was sent after the editor's version (\d+) reached the server$")]
    public void ThenSentAfterSync(int request, int version)
    {
        var wire = this.Play()["wire"]!.AsArray().Select(f => f!).ToList();
        var at = wire.Select((frame, i) => (frame, i)).Where(x => (string?)x.frame["method"] == ApplyBlockEdit).ElementAt(request - 1).i;
        var lastSync = wire.Take(at).LastOrDefault(f => (string?)f["method"] is "textDocument/didOpen" or "textDocument/didChange");
        lastSync.Should().NotBeNull("the document is opened before any edit");
        ((int)lastSync!["version"]!).Should().Be(version);
    }

    [Then(@"^request (\d+) repeats request (\d+) at version (\d+)$")]
    public void ThenRetried(int retry, int original, int version)
    {
        var expected = this.Request(original).DeepClone().AsObject();
        expected["version"] = version;
        JsonNode.DeepEquals(this.Request(retry), expected).Should().BeTrue(
            $"the retry re-resolves the same addressing at the new version: expected {expected.ToJsonString()}, got {this.Request(retry).ToJsonString()}");
    }

    [Then(@"^""rego/blockModel"" was refetched once, between request (\d+) and request (\d+)$")]
    public void ThenRefetchedBetween(int first, int second)
    {
        ((int)this.Current["blockModelFetches"]!).Should().Be((int)this.Steps[0]!["blockModelFetches"]! + 1);
        var methods = this.Play()["wire"]!.AsArray().Select(f => (string?)f!["method"]).ToList();
        var edits = methods.Select((m, i) => (m, i)).Where(x => x.m == ApplyBlockEdit).Select(x => x.i).ToList();
        edits.Should().HaveCountGreaterThanOrEqualTo(second);
        methods.Skip(edits[first - 1]).Take(edits[second - 1] - edits[first - 1]).Count(m => m == BlockModel).Should().Be(1);
    }

    [Then(@"^""rego/blockModel"" was not refetched$")]
    public void ThenNotRefetched() =>
        ((int)this.Current["blockModelFetches"]!).Should().Be((int)this.Steps[0]!["blockModelFetches"]!);

    // ---------------- editor text ----------------
    [Then(@"^the editor text and version are unchanged$")]
    public void ThenTextUnchanged()
    {
        ((string?)this.Current["text"]).Should().Be((string?)this.Play()["initialText"]);
        ((int)this.Current["version"]!).Should().Be(this.editorVersion);
    }

    [Then(@"^the editor is at version (\d+) and the reply edits were not applied$")]
    public void ThenStaleNotApplied(int version)
    {
        ((int)this.Current["version"]!).Should().Be(version);
        foreach (var step in this.Steps)
        {
            foreach (var with in this.replacedWith)
            {
                ((string)step!["text"]!).Should().NotContain(with, $"a stale reply is never applied (after '{step["action"]}')");
            }
        }
    }

    [Then(@"^the editor text equals the pre-reply text with the reply edits applied$")]
    public void ThenEditsApplied()
    {
        var expected = Apply(this.PreReplyText(), this.appliedEdits);
        ((string?)this.Current["text"]).Should().Be(expected);
    }

    [Then(@"^the editor text equals the pre-reply text$")]
    public void ThenPreReplyText() => ((string?)this.Current["text"]).Should().Be(this.PreReplyText());

    // ---------------- canvas ----------------
    [Then(@"^the canvas shows the busy state$")]
    public void ThenBusy()
    {
        var canvas = this.Current["canvas"]!;
        ((bool)canvas["dataBusy"]!).Should().BeTrue();
        ((string?)canvas["ariaBusy"]).Should().Be("true");
        ((bool)canvas["busyClass"]!).Should().BeTrue();
    }

    [Then(@"^the canvas is not busy$")]
    public void ThenNotBusy()
    {
        var canvas = this.Current["canvas"]!;
        ((bool)canvas["present"]!).Should().BeTrue();
        ((bool)canvas["dataBusy"]!).Should().BeFalse();
        ((string?)canvas["ariaBusy"]).Should().NotBe("true");
        ((bool)canvas["busyClass"]!).Should().BeFalse();
    }

    [Then(@"^no block shows feedback$")]
    public void ThenNoFeedback() => this.Current["feedback"]!.AsArray().Should().BeEmpty();

    [Then(@"^the block ""([^""]+)"" shows the feedback ""(.+)""$")]
    public void ThenFeedback(string block, string text) => this.Feedback(block, text);

    [Then(@"^the block ""([^""]+)"" shows the ""(\w+)"" feedback ""(.+)""$")]
    public void ThenCodedFeedback(string block, string code, string text) =>
        ((string?)this.Feedback(block, text)["code"]).Should().Be(code);

    [Then(@"^the group ""([^""]+)"" shows the ""(\w+)"" drop verdict ""(.+)""$")]
    public void ThenVerdict(string group, string verdict, string reason)
    {
        var match = this.Current["verdicts"]!.AsArray()
            .Where(v => (string?)v!["block"] == group && (string?)v["zone"] == "group")
            .ToList();
        match.Should().ContainSingle($"the hover marks {group}'s group drop zone: {this.Current["verdicts"]!.ToJsonString()}");
        ((string?)match[0]!["verdict"]).Should().Be(verdict);
        ((string?)match[0]!["reason"]).Should().Be(reason);
        ((string?)match[0]!["title"]).Should().Be(reason);
    }

    private static string Unescape(string cell) => cell.Replace("\\n", "\n");

    private static void AssertField(JsonObject edit, string key, string expected)
    {
        if (expected == "(none)")
        {
            edit.ContainsKey(key).Should().BeFalse($"tech-spec 7.2.1 sends no {key} for this op: {edit.ToJsonString()}");
        }
        else
        {
            edit[key]?.ToString().Should().Be(expected, $"{key} of {edit.ToJsonString()}");
            edit.ContainsKey(key).Should().BeTrue();
        }
    }

    private static string Apply(string text, IEnumerable<(string Replace, string With)> edits)
    {
        var located = edits.Select(e =>
        {
            var at = text.IndexOf(e.Replace, StringComparison.Ordinal);
            at.Should().BeGreaterThanOrEqualTo(0, $"'{e.Replace}' is in the pre-reply text");
            return (At: at, e.Replace, e.With);
        }).OrderByDescending(e => e.At);
        foreach (var e in located)
        {
            text = text[..e.At] + e.With + text[(e.At + e.Replace.Length)..];
        }

        return text;
    }

    private JsonNode Feedback(string block, string text)
    {
        var all = this.Current["feedback"]!.AsArray();
        var match = all.Where(f => (string?)f!["block"] == block && (string?)f["text"] == text && !(bool)f["inInspector"]!).ToList();
        match.Should().ContainSingle($"the drop target {block} shows the message: {all.ToJsonString()}");
        return match[0]!;
    }

    private string PreReplyText()
    {
        this.firstReplyAction.Should().NotBeNull("a reply has been queued");
        return (string)this.Steps[this.firstReplyAction!.Value]!["text"]!;
    }

    private JsonNode Request(int n)
    {
        this.Requests.Should().HaveCountGreaterThanOrEqualTo(n);
        return this.Requests[n - 1]!;
    }

    private List<JsonNode> Wire(string method) =>
        [.. this.Play()["wire"]!.AsArray().Where(f => (string?)f!["method"] == method).Select(f => f!)];

    private void Drag(string kind, string id, string target)
    {
        var prefix = kind switch
        {
            "palette" => "palette",
            "schema field" => "schema",
            "block" => "block",
            _ => "rule",
        };
        this.Queue(new JsonObject { ["do"] = "drag", ["source"] = $"{prefix}:{id}", ["target"] = target });
    }

    private void Queue(JsonObject action) => this.actions.Add(action);

    private JsonObject Play()
    {
        if (this.observation is not null && this.playedActions == this.actions.Count)
        {
            return this.observation;
        }

        this.editorVersion.Should().NotBeNull("the canvas is rendered first");
        var input = new JsonObject
        {
            ["editorVersion"] = this.editorVersion,
            ["schema"] = new JsonArray("input.user.role"),
            ["actions"] = this.actions.DeepClone(),
        };
        this.observation = DesignerVitest.RunSpecAsync(
            "canvas-editing.e2e.test.tsx", "canvas editing", input, this.output, "roles-fixture.ts", "editing-wiring.tsx").GetAwaiter().GetResult();
        this.playedActions = this.actions.Count;
        this.observation["steps"]!.AsArray().Should().HaveCount(this.actions.Count + 1, "one snapshot per action after the render");
        ((int)this.observation["steps"]![0]!["version"]!).Should().Be(this.editorVersion);
        return this.observation;
    }
}
