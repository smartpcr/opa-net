// -----------------------------------------------------------------------
// <copyright file="run-panel-and-trace-overlaySteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;

using System.Text.Json.Nodes;
using FluentAssertions;
using Reqnroll;

/// <summary>
/// Step definitions for <c>run-panel-and-trace-overlay.feature</c> (Stage 8.4). Each scenario queues mocked
/// <c>/api/v1/eval</c> responses, runs the QA-owned Vitest spec <c>run-overlay.e2e.test.tsx</c> over the QA authz.rego
/// fixture with App.tsx's run wiring in jsdom (<see cref="DesignerVitest"/>), and asserts what the spec recorded after each
/// run: the request sent, the trace locations served, the run panel, the Problems panel and every canvas block's trace
/// state. "the designer node_modules restored by npm ci" is bound by <see cref="DesignerShellAndMonacoEditorSteps"/>.
/// </summary>
[Binding]
public sealed class RunPanelAndTraceOverlaySteps
{
    private const string Spec = "run-overlay.e2e.test.tsx";

    private const string Fixture = "authz-run-fixture.ts";

    private static readonly string[] TraceStates = ["fired", "failed", "not-reached"];

    private readonly IReqnrollOutputHelper output;
    private readonly JsonArray runs = [];

    private string? query;
    private string? inputText;
    private List<string>? staleRuleIds;
    private JsonObject? observation;

    public RunPanelAndTraceOverlaySteps(IReqnrollOutputHelper output) => this.output = output;

    private JsonObject Observation => this.observation ?? throw new InvalidOperationException("No Vitest spec has run yet.");

    // ---------------- Given ----------------
    [Given(@"^the run query ""([^""]+)"" with the input JSON ""(.+)""$")]
    public void GivenQueryAndInput(string query, string inputJson)
    {
        JsonNode.Parse(inputJson).Should().NotBeNull("the scenario's input is valid JSON");
        this.query = query;
        this.inputText = inputJson;
    }

    [Given(@"^the authz\.rego run fixture open in the designer with an unsaved buffer and no stale rules$")]
    public void GivenFreshFixture() => this.staleRuleIds = [];

    [Given(@"^the authz\.rego run fixture open in the designer with an unsaved buffer and the stale rule ""([^""]+)""$")]
    public void GivenStaleFixture(string ruleId) => this.staleRuleIds = [ruleId];

    [Given(@"^a mocked eval response 200 with no results and the trace:$")]
    public void GivenTraceNoResults(DataTable trace) => this.runs.Add(Run200(new JsonArray(), trace));

    [Given(@"^a mocked eval response 200 with the result ""([^""]+)"" and the trace:$")]
    public void GivenTraceWithResult(string result, DataTable trace) =>
        this.runs.Add(Run200(new JsonArray(JsonNode.Parse(result)), trace));

    [Given(@"^a mocked eval response 422 with the single error ""([^""]+)"" ""([^""]+)"" at ""([^""]+)"" row (\d+) col (\d+) text ""([^""]+)""$")]
    public void GivenCompileError(string code, string message, string file, int row, int col, string text) =>
        this.runs.Add(new JsonObject
        {
            ["status"] = 422,
            ["errors"] = new JsonArray(new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
                ["file"] = file,
                ["row"] = row,
                ["col"] = col,
                ["text"] = text,
            }),
        });

    // ---------------- When ----------------
    [When(@"^Run is clicked once per mocked eval response$")]
    public async Task WhenRunClicked()
    {
        this.staleRuleIds.Should().NotBeNull("the fixture is opened first");
        this.query.Should().NotBeNull("the query is typed first");
        this.runs.Should().NotBeEmpty("at least one eval response is queued");

        var input = new JsonObject
        {
            ["staleRuleIds"] = new JsonArray([.. this.staleRuleIds!.Select(id => (JsonNode)id)]),
            ["query"] = this.query,
            ["inputText"] = this.inputText,
            ["runs"] = this.runs.DeepClone(),
        };
        this.observation = await DesignerVitest.RunSpecAsync(Spec, "run overlay", input, this.output, Fixture);

        Strings(this.Observation["unexpected"]).Should().BeEmpty("the designer only calls the mocked workspace and eval routes");
        this.Observation["runEnabledBeforeQuery"]!.GetValue<bool>().Should().BeFalse("Run is disabled until a query is typed");
        var recorded = this.Observation["runs"]!.AsArray();
        recorded.Should().HaveCount(this.runs.Count, "the spec clicked Run once per queued response");
        foreach (var run in recorded)
        {
            run!["enabledBeforeClick"]!.GetValue<bool>().Should().BeTrue("Run is enabled once the query is typed");
            ((int)run["blocks"]!.AsArray().Count).Should().BeGreaterThan(0);
            run["blocks"]!.AsArray().Should().OnlyContain(b => (int)b!["nodes"]! == 1, "every fixture block renders exactly once");
        }
    }

    // ---------------- Then: request ----------------
    [Then(@"^exactly one eval request was sent, carrying the unsaved buffer of ""([^""]+)"", the query, the input and trace ""([^""]+)""$")]
    public void ThenRequestCarriedBuffer(string path, string trace)
    {
        ((int)this.Observation["evalRequests"]!).Should().Be(1);
        var fixture = this.Observation["fixture"]!;
        ((string?)fixture["path"]).Should().Be(path);
        var buffer = (string)fixture["bufferText"]!;
        buffer.Should().NotBe((string?)fixture["savedText"], "the buffer is unsaved, so the saved text would be the wrong module");

        var request = this.Run(1)["request"]!;
        ((string?)request["query"]).Should().Be(this.query);
        ((string?)request["trace"]).Should().Be(trace);
        ((string?)request["workspaceId"]).Should().Be("w");
        JsonNode.DeepEquals(request["input"], JsonNode.Parse(this.inputText!)).Should().BeTrue("the typed input JSON is sent parsed: {0}", request["input"]?.ToJsonString());
        var modules = request["modules"]!.AsArray();
        modules.Should().HaveCount(1);
        ((string?)modules[0]!["path"]).Should().Be(path);
        ((string?)modules[0]!["text"]).Should().Be(buffer, "the run evaluates exactly what the user sees");
        ((int)request["timeoutMs"]!).Should().BePositive();
    }

    [Then(@"^exactly (\d+) eval requests were sent$")]
    public void ThenEvalRequestCount(int count) => ((int)this.Observation["evalRequests"]!).Should().Be(count);

    // ---------------- Then: trace locations ----------------
    [Then(@"^every trace event of run (\d+) is located at its block's exact source text in ""([^""]+)""$")]
    public void ThenEventsLocated(int run, string path)
    {
        var events = this.Run(run)["events"]!.AsArray();
        events.Should().NotBeEmpty();
        var lines = ((string)this.Observation["fixture"]!["bufferText"]!).Split('\n');
        foreach (var e in events)
        {
            var location = e!["location"]!;
            ((string?)location["file"]).Should().Be(path);
            var row = (int)location["row"]!;
            var col = (int)location["col"]!;
            var text = (string)location["text"]!;
            var firstLine = text.Split('\n')[0];
            row.Should().BeInRange(1, lines.Length);
            lines[row - 1].Substring(col - 1).Should().StartWith(firstLine, "the {0} event at {1} points at its source text", (string?)e["op"], (string?)e["at"]);
        }
    }

    [Then(@"^the run (\d+) trace events at ""([^""]+)"" lie inside the stale rule ""([^""]+)"" and no other rule$")]
    public void ThenEventsInsideStaleRule(int run, string ats, string ruleId)
    {
        this.staleRuleIds.Should().Equal(ruleId);
        var targets = List(ats);
        var events = this.Run(run)["events"]!.AsArray().Where(e => targets.Contains((string)e!["at"]!)).ToList();
        events.Select(e => (string)e!["at"]!).Distinct().Should().BeEquivalentTo(targets, "each named event was served");
        foreach (var e in events)
        {
            Strings(e!["insideRules"]).Should().Equal(new[] { ruleId }, "the event at {0} lies only inside {1}", (string?)e["at"], ruleId);
        }
    }

    // ---------------- Then: canvas overlay ----------------
    [Then(@"^after run (\d+) the canvas shows the trace states:$")]
    public void ThenTraceStates(int run, DataTable table)
    {
        foreach (var row in table.Rows)
        {
            var id = row["block"];
            var state = row["state"];
            TraceStates.Should().Contain(state);
            var block = this.Block(run, id);
            ((string?)block["trace"]).Should().Be(state, "block {0} shows {1} (data-trace)", id, state);
            Strings(block["traceClasses"]).Should().Equal(new[] { $"trace-{state}" }, "block {0} carries exactly one trace class", id);
        }
    }

    [Then(@"^after run (\d+) the code rule ""([^""]+)"" shows no trace state$")]
    public void ThenCodeRuleNoTrace(int run, string id)
    {
        var block = this.Block(run, id);
        block["isRule"]!.GetValue<bool>().Should().BeTrue();
        block["readOnly"]!.GetValue<bool>().Should().BeTrue("a code rule is not modelled");
        AssertNoTrace(block);
    }

    [Then(@"^after run (\d+) the stale rule ""([^""]+)"" is badged stale and it and every block inside it show no trace state$")]
    public void ThenStaleRuleNoTrace(int run, string ruleId)
    {
        var rule = this.Block(run, ruleId);
        rule["isRule"]!.GetValue<bool>().Should().BeTrue();
        rule["staleBadge"]!.GetValue<bool>().Should().BeTrue("rule {0} is rendered stale", ruleId);
        var inside = this.Blocks(run).Where(b => (string?)b["ruleId"] == ruleId).ToList();
        inside.Should().HaveCountGreaterThan(1, "the stale rule has condition blocks");
        foreach (var block in inside)
        {
            block["readOnly"]!.GetValue<bool>().Should().BeTrue("{0} is inside a stale rule", (string?)block["id"]);
            AssertNoTrace(block);
        }

        this.Blocks(run).Where(b => b["isRule"]!.GetValue<bool>() && (string?)b["id"] != ruleId)
            .Should().OnlyContain(b => !b["staleBadge"]!.GetValue<bool>(), "only {0} is stale", ruleId);
    }

    [Then(@"^after run (\d+) no block shows a trace state and no overlay notice is shown$")]
    public void ThenNoTraceAnywhere(int run)
    {
        foreach (var block in this.Blocks(run))
        {
            AssertNoTrace(block);
        }

        ((string?)this.Run(run)["overlayNotice"]).Should().BeNull();
    }

    [Then(@"^after run (\d+) no overlay notice is shown and the Problems panel is empty$")]
    public void ThenNoNoticeNoProblems(int run)
    {
        var r = this.Run(run);
        ((string?)r["overlayNotice"]).Should().BeNull("the overlay is drawn, not withheld");
        r["problems"]!.AsArray().Should().BeEmpty();
        ((string?)r["problemsEmpty"]).Should().Be("No problems.");
    }

    // ---------------- Then: run panel / Problems ----------------
    [Then(@"^after run (\d+) the run panel shows the outcome ""([^""]+)"" with the result ""([^""]+)""$")]
    public void ThenOutcomeWithResult(int run, string outcome, string result)
    {
        var r = this.Run(run);
        ((string?)r["outcome"]).Should().Be(outcome);
        Strings(r["results"]).Should().Equal(result);
        Strings(r["runAlerts"]).Should().BeEmpty();
    }

    [Then(@"^after run (\d+) the run panel shows the outcome ""([^""]+)"" with the alert ""([^""]+)""$")]
    public void ThenOutcomeWithAlert(int run, string outcome, string alert)
    {
        var r = this.Run(run);
        ((string?)r["outcome"]).Should().Be(outcome);
        Strings(r["runAlerts"]).Should().Equal(alert);
    }

    [Then(@"^after run (\d+) no result is shown$")]
    public void ThenNoResult(int run) => Strings(this.Run(run)["results"]).Should().BeEmpty("a compile failure shows no result, not even the previous run's");

    [Then(@"^after run (\d+) the Problems panel lists exactly one problem, from the run: ""([^""]+)"" ""([^""]+)"" at ""([^""]+)""$")]
    public void ThenProblemListed(int run, string code, string message, string location)
    {
        var r = this.Run(run);
        ((string?)r["problemsEmpty"]).Should().BeNull();
        var problems = r["problems"]!.AsArray();
        problems.Should().HaveCount(1);
        var problem = problems[0]!;
        ((string?)problem["source"]).Should().Be("run");
        ((string?)problem["origin"]).Should().Be("(last run)");
        ((string?)problem["severity"]).Should().Be("problem-error");
        ((string?)problem["code"]).Should().Be(code);
        ((string?)problem["message"]).Should().Be(message);
        ((string?)problem["location"]).Should().Be(location);
    }

    private static JsonObject Run200(JsonArray results, DataTable trace)
    {
        var events = new JsonArray();
        foreach (var row in trace.Rows)
        {
            events.Add(new JsonObject { ["op"] = row["op"], ["at"] = row["at"] });
        }

        events.Should().NotBeEmpty();
        return new JsonObject { ["status"] = 200, ["results"] = results, ["trace"] = events };
    }

    private static void AssertNoTrace(JsonNode block)
    {
        var id = (string?)block["id"];
        ((string?)block["trace"]).Should().BeNull("block {0} shows no overlay state", id);
        Strings(block["traceClasses"]).Should().BeEmpty("block {0} carries no trace class", id);
    }

    private static List<string> List(string csv) =>
        csv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    private static List<string> Strings(JsonNode? node) =>
        node?.AsArray().Select(n => (string)n!).ToList() ?? [];

    private JsonNode Run(int run)
    {
        var all = this.Observation["runs"]!.AsArray();
        run.Should().BeInRange(1, all.Count);
        return all[run - 1]!;
    }

    private List<JsonNode> Blocks(int run) => [.. this.Run(run)["blocks"]!.AsArray().Select(b => b!)];

    private JsonNode Block(int run, string id) =>
        this.Blocks(run).SingleOrDefault(b => (string?)b["id"] == id) ?? throw new InvalidOperationException($"No fixture block {id}.");
}
