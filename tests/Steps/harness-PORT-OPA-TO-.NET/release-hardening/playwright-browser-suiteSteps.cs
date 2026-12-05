// -----------------------------------------------------------------------
// <copyright file="playwright-browser-suiteSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.release_hardening;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;
using Reqnroll;
using Reqnroll.UnitTestProvider;

/// <summary>
/// Step definitions for <c>playwright-browser-suite.feature</c> (Stage 9.1, A17). The Background provisions what
/// Playwright's <c>globalSetup</c> needs (the published host with the designer, and Chromium); the Given steps collect
/// the scenario data; the When step stages the QA-owned <c>a17-browser.qa.spec.ts</c> under
/// <c>web/designer/e2e/__forge_e2e__/&lt;run&gt;/</c> and runs its one matching test with the real Playwright config, so
/// a real host process and real Chromium are involved; the Then steps assert what the spec recorded from Monaco and the
/// canvas. All npm, publish and Playwright work holds <see cref="DesignerVitest.NodeGate"/>, because <c>npm ci</c>
/// (directly or inside the <c>BuildDesigner</c> publish) replaces <c>node_modules</c>.
/// </summary>
[Binding]
public sealed class PlaywrightBrowserSuiteSteps
{
    private const string HostUrlVariable = "OPANET_DESIGNER_HOST_URL";

    // Set by .github/workflows/e2e-release-hardening.yml and its Azure twin: the CI lane that owns the browser suite.
    private const string BrowserLaneVariable = "OPANET_E2E_BROWSER_LANE";

    private const string SpecFile = "a17-browser.qa.spec.ts";

    private const string StageFolder = "__forge_e2e__";

    private const string Slot = "__slot_<n>__";

    private static readonly TimeSpan NpmTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromMinutes(25);
    private static readonly TimeSpan BrowserInstallTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PlaywrightTimeout = TimeSpan.FromMinutes(6);

    // Far beyond PlaywrightTimeout, so a stage this old cannot belong to a live run in any process.
    private static readonly TimeSpan AbandonedStageAge = TimeSpan.FromHours(2);

    private static readonly Regex SlotNumber = new(@"__slot_\d+__", RegexOptions.CultureInvariant);

    private static bool hostPublished;
    private static bool chromiumInstalled;

    private readonly IReqnrollOutputHelper output;
    private readonly IUnitTestRuntimeProvider runtime;
    private readonly JsonObject input = [];

    private JsonObject? observation;

    public PlaywrightBrowserSuiteSteps(IReqnrollOutputHelper output, IUnitTestRuntimeProvider runtime)
    {
        this.output = output;
        this.runtime = runtime;
    }

    private static string RepoRoot => DesignerVitest.RepoRoot;

    private static string DesignerDir => DesignerVitest.DesignerDir;

    private static string PublishDir => Path.Combine(RepoRoot, "artifacts", "designer-host");

    private static string SpecSourceDir =>
        Path.Combine(RepoRoot, "tests", "Features", "harness-PORT-OPA-TO-.NET", "release-hardening", "playwright");

    private JsonObject Observation => this.observation ?? throw new InvalidOperationException("The browser spec has not run yet.");

    // ---------------- provisioning ----------------
    [Given(@"^the host process and Chromium started by Playwright$")]
    public async Task GivenHostAndChromium()
    {
        if (SkipOutsideBrowserLane(out var reason))
        {
            this.runtime.TestIgnore(reason);
            return;
        }

        var external = Environment.GetEnvironmentVariable(HostUrlVariable);
        await DesignerVitest.NodeGate.WaitAsync();
        try
        {
            if (string.IsNullOrEmpty(external))
            {
                // globalSetup spawns `dotnet artifacts/designer-host/OpaNet.Designer.Host.dll`; publish it once per run
                // (BuildDesigner=true also runs npm ci) and again if another scenario removed the tree since.
                var dll = Path.Combine(PublishDir, "OpaNet.Designer.Host.dll");
                if (!hostPublished || !File.Exists(dll))
                {
                    var result = await DesignerVitest.RunAsync(
                        DotnetCommand(),
                        ["publish", "src/OpaNet.Designer.Host", "-c", "Release", "-p:BuildDesigner=true", "-o", "artifacts/designer-host", "-nodeReuse:false"],
                        RepoRoot,
                        ScrubMsBuildEnvironment,
                        PublishTimeout);
                    this.output.WriteLine($"dotnet publish exited {result.ExitCode}");
                    result.ExitCode.Should().Be(0, "the host must publish with the designer:\n{0}", result.Tail);
                    hostPublished = true;
                }

                File.Exists(dll).Should().BeTrue("globalSetup starts the host from {0}", dll);
                File.ReadAllText(Path.Combine(PublishDir, "wwwroot", "index.html")).Should().Contain("<div id=\"root\">", "the published host serves the compiled designer");
            }
            else
            {
                this.output.WriteLine($"{HostUrlVariable}={external}: globalSetup targets it and spawns nothing");
            }

            if (!File.Exists(PlaywrightCli()) || !File.Exists(Path.Combine(DesignerDir, "node_modules", ".package-lock.json")))
            {
                var result = await DesignerVitest.RunAsync(NpmCommand(), NpmArgs("ci", "--no-audit", "--no-fund"), DesignerDir, null, NpmTimeout);
                result.ExitCode.Should().Be(0, "npm ci must restore web/designer:\n{0}", result.Tail);
            }

            File.Exists(PlaywrightCli()).Should().BeTrue("@playwright/test is restored from the committed lock file");

            if (!chromiumInstalled)
            {
                // A no-op when the browser revision @playwright/test pins is already cached.
                var result = await DesignerVitest.RunAsync("node", [PlaywrightCli(), "install", "chromium"], DesignerDir, null, BrowserInstallTimeout);
                this.output.WriteLine($"playwright install chromium exited {result.ExitCode}");
                result.ExitCode.Should().Be(0, "Chromium must be installed for @playwright/test:\n{0}", result.Tail);
                chromiumInstalled = true;
            }
        }
        finally
        {
            DesignerVitest.NodeGate.Release();
        }
    }

    // ---------------- scenario data ----------------
    [Given(@"^the workspace file ""([^""]+)"" is open in the designer$")]
    public void GivenFileOpen(string file)
    {
        File.Exists(Path.Combine(DesignerDir, "e2e", "fixtures", file)).Should().BeTrue("the seeded workspace holds the fixture {0}", file);
        this.input["file"] = file;
    }

    [Given(@"^a completed canvas drop of schema field ""([^""]+)"" onto the body group of rule ""([^""]+)""$")]
    public void GivenCompletedDrop(string field, string rule)
    {
        this.input["field"] = field;
        this.input["rule"] = rule;
    }

    [Given(@"^the run panel query is ""([^""]+)""$")]
    public void GivenQuery(string query) => this.input["query"] = query;

    [Given(@"^the run panel input is:$")]
    public void GivenRunInput(string json)
    {
        JsonNode.Parse(json).Should().NotBeNull("the run input is JSON");
        this.input["input"] = json.Trim();
    }

    // ---------------- gestures ----------------
    [When(@"^schema field ""([^""]+)"" is dragged onto the body group of rule ""([^""]+)""$")]
    public async Task WhenDragged(string field, string rule)
    {
        this.input["field"] = field;
        this.input["rule"] = rule;
        await this.RunSpecAsync("QA A17 drop: schema field onto a rule group");
    }

    [When(@"^""([^""]+)"" is pressed in Monaco$")]
    public async Task WhenKeyPressed(string key)
    {
        this.input["key"] = key;
        await this.RunSpecAsync("QA A17 undo: Monaco undo reverts a canvas drop in both views");

        // The Given's precondition: the drop really completed in both views before the key was pressed.
        this.Text("droppedText").Should().NotBe(this.Text("beforeText"), "the canvas drop must change the Monaco text");
        this.Canvas("droppedCanvas").Should().HaveCount(this.Canvas("beforeCanvas").Count + 1, "the canvas drop adds one block");
    }

    [When(@"^Run is clicked$")]
    public async Task WhenRunClicked()
    {
        this.input["group"] = "any";
        this.input["rule"] ??= "allow";
        await this.RunSpecAsync("QA A17 run: Run shows the decision and marks the fired operand");
    }

    // ---------------- drag-and-drop ----------------
    [Then(@"^Monaco shows ""([^""]+)"" as the last condition of rule ""([^""]+)""$")]
    public void ThenMonacoShowsLast(string expression, string rule)
    {
        expression.Should().Contain(Slot);
        var pattern = Regex.Escape(expression).Replace(Regex.Escape(Slot), @"__slot_\d+__", StringComparison.Ordinal);
        var after = this.Text("afterText");
        Regex.IsMatch(after, $@"(?m)^{Regex.Escape(rule)} if \{{\n(?:.*\n)*?    {pattern}\n\}}")
            .Should().BeTrue("the dropped expression is the last line of rule {0}:\n{1}", rule, after);
        SlotNumber.Matches(after).Should().HaveCount(1, "the drop leaves exactly one placeholder");
    }

    [Then(@"^the Monaco text outside the dropped line is unchanged$")]
    public void ThenRestUnchanged()
    {
        var before = this.Text("beforeText").Split('\n');
        var after = this.Text("afterText").Split('\n');
        after.Should().HaveCount(before.Length + 1, "the drop inserts exactly one line");
        var inserted = after.Where(l => SlotNumber.IsMatch(l)).ToList();
        inserted.Should().ContainSingle();
        after.Where(l => !SlotNumber.IsMatch(l)).Should().Equal(before, "only the dropped line differs");
    }

    [Then(@"^the canvas shows a new ""([^""]+)"" block at the end of the group$")]
    public void ThenNewBlock(string kind)
    {
        var before = this.Canvas("beforeCanvas");
        var after = this.Canvas("afterCanvas");
        after.Should().HaveCount(before.Count + 1, "the canvas re-renders with the dropped block");
        ((string?)after[^1]["kind"]).Should().Be(kind);
        ((int)this.Observation["afterVersion"]!).Should().BeGreaterThan((int)this.Observation["beforeVersion"]!, "the canvas re-renders from a newer model");
    }

    [Then(@"^the new block's left operand is the reference ""([^""]+)"" and its right operand is empty$")]
    public void ThenNewBlockOperands(string reference)
    {
        var added = this.Canvas("afterCanvas")[^1];
        ((string?)added["left"]?["kind"]).Should().Be("ref");
        ((string?)added["left"]?["text"]).Should().Be(reference);
        ((string?)added["right"]?["kind"]).Should().Be("empty");
    }

    [Then(@"^the conditions that were already in the group are unchanged on the canvas$")]
    public void ThenExistingUnchanged()
    {
        var before = this.Canvas("beforeCanvas");
        var after = this.Canvas("afterCanvas");
        before.Should().NotBeEmpty();
        after.Take(before.Count).Select(b => b.ToJsonString()).Should().Equal(before.Select(b => b.ToJsonString()));
    }

    // ---------------- undo ----------------
    [Then(@"^the Monaco text returns to the pre-drop state$")]
    public void ThenTextReverted() => this.Text("undoneText").Should().Be(this.Text("beforeText"));

    [Then(@"^the canvas returns to the pre-drop state$")]
    public void ThenCanvasReverted()
    {
        var before = this.Canvas("beforeCanvas");
        before.Should().NotBeEmpty();
        this.Canvas("undoneCanvas").Select(b => b.ToJsonString()).Should().Equal(before.Select(b => b.ToJsonString()));
    }

    // ---------------- run panel ----------------
    [Then(@"^the result shows ""([^""]+)""$")]
    public void ThenResult(string expected)
    {
        ((string?)this.Observation["outcome"]).Should().Be("result");
        ((string?)this.Observation["result"]).Should().Be(expected);
    }

    [Then(@"^the first operand of the ""or"" group in rule ""([^""]+)"" is marked ""([^""]+)""$")]
    public void ThenFirstOperandMarked(string rule, string mark)
    {
        ((string?)this.input["rule"]).Should().Be(rule);
        var traces = this.Observation["operandTraces"]!.AsArray();
        traces.Should().HaveCount(2, "authz.rego's `or` group has two operands");
        ((string?)traces[0]).Should().Be(mark);
    }

    [Then(@"^the ""or"" group itself is marked ""([^""]+)""$")]
    public void ThenGroupMarked(string mark) => ((string?)this.Observation["groupTrace"]).Should().Be(mark);

    [Then(@"^no operand of the ""or"" group carried a trace mark before Run was clicked$")]
    public void ThenNoMarkBefore()
    {
        this.Observation["operandTracesBefore"]!.AsArray().Should().HaveCount(2).And.OnlyContain(t => t == null);
        this.Observation["groupTraceBefore"].Should().BeNull();
    }

    // ---------------- runner ----------------

    /// <summary>
    /// Stages the QA spec, runs the single test titled <paramref name="title"/> through the real Playwright config
    /// (no retries: a flaky pass is not a pass), asserts it ran and passed, and loads its recorded observation.
    /// </summary>
    private async Task RunSpecAsync(string title)
    {
        var source = Path.Combine(SpecSourceDir, SpecFile);
        File.Exists(source).Should().BeTrue("the QA spec {0} is committed", source);

        var run = Guid.NewGuid().ToString("N")[..12];
        var stageRoot = Path.Combine(DesignerDir, "e2e", StageFolder);
        var stage = Path.Combine(stageRoot, run);
        var scratch = Path.Combine(Path.GetTempPath(), $"opanet-e2e-pw-{run}");
        Directory.CreateDirectory(scratch);
        var inputFile = Path.Combine(scratch, "input.json");
        var observationFile = Path.Combine(scratch, "observation.json");
        var reportFile = Path.Combine(scratch, "report.json");
        await File.WriteAllTextAsync(inputFile, this.input.ToJsonString());

        DesignerVitest.ProcessResult result;
        await DesignerVitest.NodeGate.WaitAsync();
        try
        {
            // Only this run's stage is created and removed; NodeGate is process-local, so another process's live stage
            // must survive. Stages older than any live run can be (a killed run) are pruned.
            PruneAbandonedStages(stageRoot);
            Directory.CreateDirectory(stage);
            File.Copy(source, Path.Combine(stage, SpecFile));

            result = await DesignerVitest.RunAsync(
                "node",
                [PlaywrightCli(), "test", "-c", "e2e/playwright.config.ts", "--reporter=json", "--retries=0", "--workers=1", "--grep", Regex.Escape(title), run],
                DesignerDir,
                env =>
                {
                    env["FORGE_E2E_INPUT"] = inputFile;
                    env["FORGE_E2E_OBSERVATIONS"] = observationFile;
                    env["PLAYWRIGHT_JSON_OUTPUT_FILE"] = reportFile;
                    env["PLAYWRIGHT_JSON_OUTPUT_NAME"] = reportFile;
                    env["PLAYWRIGHT_HTML_OPEN"] = "never";
                },
                PlaywrightTimeout);
        }
        finally
        {
            TryDelete(stage);
            TryDeleteIfEmpty(stageRoot);
            DesignerVitest.NodeGate.Release();
        }

        try
        {
            this.output.WriteLine($"playwright '{title}' exited {result.ExitCode}");
            var diagnostics = $"{result.Tail}\n--- host log ---\n{HostLogTail()}";
            File.Exists(reportFile).Should().BeTrue("Playwright must write its JSON report:\n{0}", diagnostics);
            var report = JsonNode.Parse(await File.ReadAllTextAsync(reportFile))!;

            var errors = string.Join("\n", report["errors"]?.AsArray().Select(e => (string?)e?["message"]) ?? []);
            var specs = Specs(report["suites"]).ToList();
            specs.Should().ContainSingle("exactly one test is selected by --grep '{0}':\n{1}\n{2}", title, errors, diagnostics);
            ((string?)specs[0]["title"]).Should().Be(title);

            var test = specs[0]["tests"]!.AsArray().Should().ContainSingle().Subject!;
            var results = test["results"]!.AsArray();
            var failures = string.Join("\n", results.SelectMany(r => r!["errors"]?.AsArray() ?? []).Select(e => (string?)e?["message"]));
            ((string?)test["status"]).Should().Be("expected", "the browser test must pass, never skip:\n{0}\n{1}", failures, diagnostics);
            results.Should().ContainSingle();
            ((string?)results[0]!["status"]).Should().Be("passed", failures);
            ((int)report["stats"]!["skipped"]!).Should().Be(0);
            ((int)report["stats"]!["unexpected"]!).Should().Be(0);
            result.ExitCode.Should().Be(0, diagnostics);

            File.Exists(observationFile).Should().BeTrue("the spec records what Monaco and the canvas show");
            this.observation = JsonNode.Parse(await File.ReadAllTextAsync(observationFile))!.AsObject();
            this.output.WriteLine($"workspace {(string?)this.observation["workspace"]}");
        }
        finally
        {
            TryDelete(scratch);
        }
    }

    private static IEnumerable<JsonObject> Specs(JsonNode? suites)
    {
        foreach (var suite in suites?.AsArray() ?? [])
        {
            foreach (var spec in suite!["specs"]?.AsArray() ?? [])
            {
                yield return spec!.AsObject();
            }

            foreach (var nested in Specs(suite["suites"]))
            {
                yield return nested;
            }
        }
    }

    private string Text(string key) =>
        ((string?)this.Observation[key] ?? throw new InvalidOperationException($"The spec recorded no '{key}'.")).Replace("\r\n", "\n");

    private List<JsonObject> Canvas(string key) =>
        (this.Observation[key] ?? throw new InvalidOperationException($"The spec recorded no '{key}'."))
            .AsArray().Select(b => b!.AsObject()).ToList();

    // The browser suite is CI-only and non-gating (D10). On CI it runs in its own lane (e2e-release-hardening), not on
    // every build.yml leg; off CI (a developer machine, the Forge gate) it always runs.
    private static bool SkipOutsideBrowserLane(out string reason)
    {
        reason = string.Empty;
        var onCi = string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(Environment.GetEnvironmentVariable("TF_BUILD"), "true", StringComparison.OrdinalIgnoreCase);
        if (!onCi ||
            string.Equals(Environment.GetEnvironmentVariable(BrowserLaneVariable), "true", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(HostUrlVariable)))
        {
            return false;
        }

        reason = $"A17 browser scenarios run in the CI-only e2e-release-hardening lane ({BrowserLaneVariable}=true), " +
                 "not on build.yml legs (D10); their gate twins are E2E-P6-19, E2E-P7-04, E2E-P7-05, E2E-P7-08..10, E2E-P8-09, E2E-P8-16..19.";
        return true;
    }

    private static string PlaywrightCli() => Path.Combine(DesignerDir, "node_modules", "@playwright", "test", "cli.js");

    private static string HostLogTail()
    {
        var log = Path.Combine(RepoRoot, "artifacts", "playwright", "designer-host.log");
        try
        {
            var text = File.Exists(log) ? File.ReadAllText(log) : "(no host log)";
            return text.Length <= 3000 ? text : "..." + text[^3000..];
        }
        catch (IOException ex)
        {
            return ex.Message;
        }
    }

    private static string NpmCommand() => OperatingSystem.IsWindows() ? "cmd.exe" : "npm";

    private static List<string> NpmArgs(params string[] args) =>
        OperatingSystem.IsWindows() ? ["/d", "/c", "npm", .. args] : [.. args];

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    // The test host inherits MSBuild variables from `dotnet test`; a nested publish must start from a clean slate.
    private static void ScrubMsBuildEnvironment(IDictionary<string, string?> env)
    {
        foreach (var key in env.Keys.ToList())
        {
            if (key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("MSBUILDNOINPROCNODE", StringComparison.OrdinalIgnoreCase))
            {
                env.Remove(key);
            }
        }
    }

    private static void PruneAbandonedStages(string stageRoot)
    {
        if (!Directory.Exists(stageRoot))
        {
            return;
        }

        var cutoff = DateTime.UtcNow - AbandonedStageAge;
        foreach (var dir in new DirectoryInfo(stageRoot).EnumerateDirectories())
        {
            if (dir.CreationTimeUtc < cutoff)
            {
                TryDelete(dir.FullName);
            }
        }
    }

    private static void TryDeleteIfEmpty(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
