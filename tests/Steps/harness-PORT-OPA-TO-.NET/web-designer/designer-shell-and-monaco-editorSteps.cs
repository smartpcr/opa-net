// -----------------------------------------------------------------------
// <copyright file="designer-shell-and-monaco-editorSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Reqnroll;
using Reqnroll.UnitTestProvider;

/// <summary>
/// Step definitions for <c>designer-shell-and-monaco-editor.feature</c> (Stage 8.1). The three in-process scenarios
/// copy a QA-owned Vitest spec from <c>tests/Features/.../web-designer/vitest</c> into
/// <c>web/designer/src/__forge_e2e__/&lt;run&gt;/</c>, run it with Vitest + jsdom (the browser globals <c>WebSocket</c>
/// and <c>fetch</c> stubbed, so the designer's production defaults run), and assert the JSON the spec recorded. The
/// publish scenario runs the real <c>dotnet publish ... -p:BuildDesigner=true</c> and repeats the CI assertion step
/// over the output on the local file system.
/// </summary>
[Binding]
public sealed class DesignerShellAndMonacoEditorSteps
{
    private const string E2eFolderName = "__forge_e2e__";

    private static readonly TimeSpan NpmTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan VitestTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromMinutes(25);

    // npm ci (directly or inside BuildDesignerAssets) replaces node_modules, so no Vitest run may overlap it. The gate
    // is shared with every other web-designer binding class that stages specs (DesignerVitest).
    private static readonly SemaphoreSlim NodeGate = DesignerVitest.NodeGate;

    private static readonly Regex AssetReference = new(@"(?:src|href)=""/?(assets/[^""]+\.(?:js|css))""", RegexOptions.CultureInvariant);

    private readonly IReqnrollOutputHelper output;
    private readonly IUnitTestRuntimeProvider runtime;
    private readonly List<(string Path, string Text)> models = [];
    private readonly List<(string Path, string Text)> edits = [];

    private bool socketMocked;
    private string? workspaceId;
    private JsonObject? observation;

    private string? fetchWorkspace;
    private string? fetchPath;
    private string? fetchEtag;
    private string? fetchText;
    private int putStatus;
    private string? putCode;
    private string? editedPath;
    private string? editedText;

    private string? publishDir;
    private string? indexHtml;
    private List<string> assetReferences = [];

    public DesignerShellAndMonacoEditorSteps(IReqnrollOutputHelper output, IUnitTestRuntimeProvider runtime)
    {
        this.output = output;
        this.runtime = runtime;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string DesignerDir => Path.Combine(RepoRoot, "web", "designer");

    private static string SpecSourceDir =>
        Path.Combine(RepoRoot, "tests", "Features", "harness-PORT-OPA-TO-.NET", "web-designer", "vitest");

    private JsonObject Observation => this.observation ?? throw new InvalidOperationException("No Vitest spec has run yet.");

    // ---------------- shared provisioning ----------------
    [Given(@"^the designer node_modules restored by npm ci$")]
    public async Task GivenNodeModulesRestored()
    {
        await NodeGate.WaitAsync();
        try
        {
            if (File.Exists(Path.Combine(DesignerDir, "node_modules", "vitest", "package.json")) &&
                File.Exists(Path.Combine(DesignerDir, "node_modules", ".package-lock.json")))
            {
                return;
            }

            File.Exists(Path.Combine(DesignerDir, "package-lock.json")).Should().BeTrue("npm ci restores from the committed lock file");
            var result = await RunAsync(NpmCommand(), NpmArgs("ci", "--no-audit", "--no-fund"), DesignerDir, null, NpmTimeout);
            this.output.WriteLine($"npm ci exited {result.ExitCode}");
            result.ExitCode.Should().Be(0, "npm ci must restore web/designer:\n{0}", result.Tail);
        }
        finally
        {
            NodeGate.Release();
        }
    }

    [Given(@"^a mocked browser WebSocket$")]
    public void GivenMockedWebSocket() => this.socketMocked = true;

    [Given(@"^the open workspace ""([^""]+)""$")]
    public void GivenOpenWorkspace(string id) => this.workspaceId = id;

    // ---------------- E2E-P8-01 initialize options ----------------
    [When(@"^the editor adapter starts against ""([^""]+)""$")]
    public async Task WhenAdapterStarts(string url)
    {
        this.socketMocked.Should().BeTrue("the adapter must never reach a real socket");
        await this.RunSpecAsync(
            "initialize-options.e2e.test.ts",
            "initialize options",
            new JsonObject { ["workspaceId"] = this.workspaceId, ["url"] = url });
    }

    [Then(@"^exactly one WebSocket was opened, to ""([^""]+)""$")]
    public void ThenOneSocketOpened(string url)
    {
        Strings(this.Observation["urls"]).Should().Equal(url);
        this.Observation["sentBeforeOpen"]!.AsArray().Should().BeEmpty("nothing may be written before the socket opens");
    }

    [Then(@"^the first JSON-RPC message is ""([^""]+)""$")]
    public void ThenFirstMessage(string method)
    {
        var before = this.Observation["framesBeforeReply"]!.AsArray();
        before.Should().HaveCount(1, "the client waits for the initialize result before sending anything else");
        var first = this.Observation["frames"]!.AsArray()[0]!;
        ((string?)first["jsonrpc"]).Should().Be("2.0");
        ((string?)first["method"]).Should().Be(method);
        first["id"].Should().NotBeNull("initialize is a request");
    }

    [Then(@"^its initializationOptions\.defaultRegoVersion is (\d+)$")]
    public void ThenDefaultRegoVersion(int version)
    {
        var value = this.InitializationOptions()["defaultRegoVersion"];
        value.Should().NotBeNull();
        value!.GetValueKind().Should().Be(JsonValueKind.Number);
        ((int)value).Should().Be(version);
    }

    [Then(@"^its initializationOptions\.workspaceId is ""([^""]+)""$")]
    public void ThenWorkspaceId(string id) => ((string?)this.InitializationOptions()["workspaceId"]).Should().Be(id);

    [Then(@"^the session became ready and the second message is ""([^""]+)""$")]
    public void ThenReadyAndInitialized(string method)
    {
        ((string?)this.Observation["state"]).Should().Be("ready");
        var frames = this.Observation["frames"]!.AsArray();
        frames.Should().HaveCountGreaterThanOrEqualTo(2);
        ((string?)frames[1]!["method"]).Should().Be(method);
        frames[1]!["id"].Should().BeNull("initialized is a notification");
    }

    // ---------------- E2E-P8-02 reconnect replays documents ----------------
    [Given(@"^an open Monaco model ""([^""]+)"" with the text:$")]
    public void GivenOpenModel(string path, string text) => this.models.Add((path, Normalize(text)));

    [Given(@"^after connecting, ""([^""]+)"" is edited to:$")]
    public void GivenEditedAfterConnect(string path, string text)
    {
        this.models.Should().Contain(m => m.Path == path, "only an open model can be edited");
        this.edits.Add((path, Normalize(text)));
    }

    [When(@"^the mocked socket closes with code (\d+)$")]
    public async Task WhenSocketCloses(int code)
    {
        this.socketMocked.Should().BeTrue("the adapter must never reach a real socket");
        var input = new JsonObject
        {
            ["workspaceId"] = this.workspaceId,
            ["url"] = "ws://designer.test/lsp",
            ["closeCode"] = code,
            ["models"] = new JsonArray([.. this.models.Select(m => (JsonNode)new JsonObject { ["path"] = m.Path, ["text"] = m.Text })]),
            ["edits"] = new JsonArray([.. this.edits.Select(e => (JsonNode)new JsonObject { ["path"] = e.Path, ["text"] = e.Text })]),
        };
        await this.RunSpecAsync("reconnect-replay.e2e.test.ts", "reconnect replays documents", input);
    }

    [Then(@"^the client opened a second WebSocket$")]
    public void ThenSecondSocket()
    {
        ((string?)this.Observation["stateAfterClose"]).Should().Be("reconnecting");
        var sockets = this.Sockets();
        sockets.Should().HaveCount(2);
        ((string?)sockets[1]!["url"]).Should().Be((string?)sockets[0]!["url"]);
    }

    [Then(@"^the second socket's messages are (.+)$")]
    public void ThenSecondSocketMessages(string list)
    {
        var expected = Regex.Matches(list, @"""([^""]+)""").Select(m => m.Groups[1].Value).ToArray();
        var actual = this.Sockets()[1]!["frames"]!.AsArray().Select(f => (string?)f!["method"] ?? "<response>").ToArray();
        actual.Should().Equal(expected);
    }

    [Then(@"^didOpen was sent for ""([^""]+)"" with its current text and version$")]
    public void ThenDidOpenFor(string path)
    {
        var expectedText = this.edits.Any(e => e.Path == path)
            ? this.edits.Last(e => e.Path == path).Text
            : this.models.Single(m => m.Path == path).Text;
        var model = this.Observation["models"]!.AsArray().Single(m => (string?)m!["path"] == path)!;
        ((string?)model["text"]).Should().Be(expectedText, "the spec's model must hold the Gherkin text");
        var uri = (string)model["uri"]!;

        var opened = this.DidOpens(this.Sockets()[1]!).Where(d => (string?)d["uri"] == uri).ToList();
        opened.Should().HaveCount(1, "{0} is replayed exactly once", uri);
        ((string?)opened[0]["languageId"]).Should().Be("rego");
        ((string?)opened[0]["text"]).Should().Be(expectedText);
        ((int)opened[0]["version"]!).Should().Be((int)model["version"]!);
        if (this.edits.Any(e => e.Path == path))
        {
            ((int)opened[0]["version"]!).Should().BeGreaterThan(1, "the edited model's current version is replayed");
        }
    }

    [Then(@"^the first socket received no didOpen replay$")]
    public void ThenFirstSocketNoReplay() => this.DidOpens(this.Sockets()[0]!).Should().BeEmpty();

    [Then(@"^the session is ready again$")]
    public void ThenReadyAgain() => ((string?)this.Observation["finalState"]).Should().Be("ready");

    // ---------------- E2E-P8-03 save conflict surfaced ----------------
    [Given(@"^a mocked fetch serving workspace ""([^""]+)"" with ""([^""]+)"" at etag ""([^""]+)"" and the text:$")]
    public void GivenMockedFetch(string workspace, string path, string etag, string text)
    {
        this.fetchWorkspace = workspace;
        this.fetchPath = path;
        this.fetchEtag = $"\"{etag}\"";
        this.fetchText = Normalize(text);
    }

    [Given(@"^the mocked PUT of ""([^""]+)"" returns (\d+) with code ""([^""]+)""$")]
    public void GivenMockedPut(string path, int status, string code)
    {
        path.Should().Be(this.fetchPath);
        this.putStatus = status;
        this.putCode = code;
    }

    [Given(@"^the file list is rendered and ""([^""]+)"" is opened and edited to:$")]
    public void GivenOpenedAndEdited(string path, string text)
    {
        path.Should().Be(this.fetchPath);
        this.editedPath = path;
        this.editedText = Normalize(text);
    }

    [When(@"^the user clicks save on ""([^""]+)""$")]
    public async Task WhenUserSaves(string path)
    {
        path.Should().Be(this.editedPath);
        var input = new JsonObject
        {
            ["workspaceId"] = this.fetchWorkspace,
            ["path"] = this.fetchPath,
            ["etag"] = this.fetchEtag,
            ["text"] = this.fetchText,
            ["putStatus"] = this.putStatus,
            ["putCode"] = this.putCode,
            ["edited"] = this.editedText,
        };
        await this.RunSpecAsync("save-conflict.e2e.test.tsx", "save conflict surfaced", input);
        ((string?)this.Observation["statusAfterOpen"]).Should().Be("clean");
        ((string?)this.Observation["statusBeforeSave"]).Should().Be("dirty");
    }

    [Then(@"^exactly one PUT was sent with If-Match ""([^""]+)"" and the edited text as its body$")]
    public void ThenOnePut(string etag)
    {
        var puts = this.Calls().Where(c => (string?)c["method"] == "PUT").ToList();
        puts.Should().HaveCount(1);
        ((string?)puts[0]["url"]).Should().Be(this.FileUrl);
        ((string?)puts[0]["headers"]!["If-Match"]).Should().Be($"\"{etag}\"");
        ((string?)puts[0]["body"]).Should().Be(this.editedText);
    }

    [Then(@"^the file list shows ""([^""]+)"" with status ""([^""]+)""$")]
    public void ThenFileListStatus(string path, string status)
    {
        path.Should().Be(this.fetchPath);
        ((string?)this.Observation["item"]!["status"]).Should().Be(status);
        ((string?)this.Observation["file"]!["status"]).Should().Be(status);
    }

    [Then(@"^the file list item shows the text ""([^""]+)"" and an alert$")]
    public void ThenItemTextAndAlert(string text)
    {
        ((string?)this.Observation["item"]!["text"]).Should().Contain(text);
        ((int)this.Observation["item"]!["alerts"]!).Should().BeGreaterThan(0);
    }

    [Then(@"^the buffer of ""([^""]+)"" still holds the edited text$")]
    public void ThenBufferKept(string path)
    {
        path.Should().Be(this.fetchPath);
        ((string?)this.Observation["file"]!["buffer"]).Should().Be(this.editedText);
    }

    [Then(@"^the last saved text and etag ""([^""]+)"" of ""([^""]+)"" are unchanged$")]
    public void ThenSavedUnchanged(string etag, string path)
    {
        path.Should().Be(this.fetchPath);
        ((string?)this.Observation["file"]!["savedText"]).Should().Be(this.fetchText);
        ((string?)this.Observation["file"]!["etag"]).Should().Be($"\"{etag}\"");
    }

    [Then(@"^no request re-read ""([^""]+)"" after the PUT$")]
    public void ThenNoReread(string path)
    {
        path.Should().Be(this.fetchPath);
        var calls = this.Calls();
        var putIndex = calls.FindIndex(c => (string?)c["method"] == "PUT");
        putIndex.Should().BeGreaterThanOrEqualTo(0);
        calls.Skip(putIndex + 1).Should().BeEmpty("a conflict must not reload, and so discard, the buffer");
    }

    // ---------------- E2E-P8-21 published host contains the designer ----------------
    [Given(@"^the CI workflow runs ""([^""]+)"" and the assertion step on the Release-ubuntu leg$")]
    public void GivenCiWorkflowPublishes(string command)
    {
        var lines = ReadEmbedded("workflows/build.yml").Replace("\r\n", "\n").Split('\n');
        var run = Array.FindIndex(lines, l => l.Trim() == $"run: {command}");
        run.Should().BeGreaterThan(0, "build.yml must run `{0}`", command);
        StepCondition(lines, run).Should().Contain("matrix.configuration == 'Release'").And.Contain("matrix.os == 'ubuntu-latest'");

        var assert = Array.FindIndex(lines, run, l => l.Contains("artifacts/designer-host/wwwroot", StringComparison.Ordinal));
        assert.Should().BeGreaterThan(run, "the assertion step follows the publish step");
        StepCondition(lines, assert).Should().Contain("matrix.configuration == 'Release'").And.Contain("matrix.os == 'ubuntu-latest'");
    }

    [Given(@"^""([^""]+)"" has run from the repository root$")]
    public async Task GivenPublishHasRun(string command)
    {
        var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        parts[0].Should().Be("dotnet");
        var outIndex = Array.IndexOf(parts, "-o");
        outIndex.Should().BeGreaterThan(0, "the command names its output directory");
        var outDir = Path.GetFullPath(Path.Combine(RepoRoot, parts[outIndex + 1]));

        if (SkipPublishOnThisCiLeg(out var reason))
        {
            this.runtime.TestIgnore(reason);
            return;
        }

        // A stale tree from an earlier run must not satisfy the assertions.
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        await NodeGate.WaitAsync();
        try
        {
            var args = parts.Skip(1).Append("-nodeReuse:false").ToList();
            var result = await RunAsync(DotnetCommand(), args, RepoRoot, ScrubMsBuildEnvironment, PublishTimeout);
            this.output.WriteLine($"dotnet publish exited {result.ExitCode}");
            result.ExitCode.Should().Be(0, "`{0}` must succeed:\n{1}", command, result.Tail);
        }
        finally
        {
            NodeGate.Release();
        }

        Directory.Exists(outDir).Should().BeTrue();
    }

    [When(@"^the CI assertion step inspects ""([^""]+)""$")]
    public void WhenCiAssertionInspects(string dir)
    {
        this.publishDir = Path.GetFullPath(Path.Combine(RepoRoot, dir));
        var index = Path.Combine(this.publishDir, "wwwroot", "index.html");
        this.indexHtml = File.Exists(index) ? File.ReadAllText(index) : null;
        this.assetReferences = this.indexHtml is null
            ? []
            : AssetReference.Matches(this.indexHtml).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();
        this.output.WriteLine($"index.html references: {string.Join(", ", this.assetReferences)}");
    }

    [Then(@"^""wwwroot/index\.html"" exists and hosts the designer root element$")]
    public void ThenIndexExists()
    {
        this.indexHtml.Should().NotBeNull("{0}/wwwroot/index.html must be published", this.publishDir);
        this.indexHtml.Should().Contain("<div id=\"root\">");
    }

    [Then(@"^index\.html references at least one ""assets/\*\.js"" file$")]
    public void ThenReferencesJs() =>
        this.assetReferences.Should().Contain(r => r.EndsWith(".js", StringComparison.Ordinal));

    [Then(@"^every ""assets/\*\.js"" and ""assets/\*\.css"" file index\.html references exists in ""wwwroot/assets""$")]
    public void ThenEveryAssetExists()
    {
        this.assetReferences.Should().NotBeEmpty();
        var assets = Path.Combine(this.publishDir!, "wwwroot", "assets");
        foreach (var reference in this.assetReferences)
        {
            var file = Path.Combine(this.publishDir!, "wwwroot", reference.Replace('/', Path.DirectorySeparatorChar));
            Path.GetDirectoryName(file).Should().Be(assets, "{0} must live directly in wwwroot/assets", reference);
            File.Exists(file).Should().BeTrue("index.html references {0}", reference);
            new FileInfo(file).Length.Should().BeGreaterThan(0, "{0} must not be empty", reference);
        }
    }

    // ---------------- helpers ----------------

    // build.yml's dotnet test runs on all four matrix legs, but only the Release-ubuntu leg publishes and asserts the
    // designer host; the other legs would pay for a redundant 25-minute publish. Local runs (no GITHUB_ACTIONS) still run.
    private static bool SkipPublishOnThisCiLeg(out string reason)
    {
        reason = string.Empty;
        if (!string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var runnerOs = Environment.GetEnvironmentVariable("RUNNER_OS") ?? string.Empty;
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        if (string.Equals(runnerOs, "Linux", StringComparison.OrdinalIgnoreCase) && configuration == "Release")
        {
            return false;
        }

        reason = $"E2E-P8-21 publishes only on the Release-ubuntu CI leg (this leg: RUNNER_OS={runnerOs}, {configuration}).";
        return true;
    }
    private string FileUrl => $"/api/v1/workspaces/{this.fetchWorkspace}/files/{this.fetchPath}";

    private JsonObject InitializationOptions()
    {
        var first = this.Observation["frames"]!.AsArray()[0]!;
        return first["params"]?["initializationOptions"]?.AsObject()
            ?? throw new InvalidOperationException("initialize carried no initializationOptions.");
    }

    private JsonArray Sockets() => this.Observation["sockets"]!.AsArray();

    private List<JsonObject> Calls() => this.Observation["calls"]!.AsArray().Select(c => c!.AsObject()).ToList();

    private List<JsonObject> DidOpens(JsonNode socket) =>
        socket["frames"]!.AsArray()
            .Where(f => (string?)f!["method"] == "textDocument/didOpen")
            .Select(f => f!["params"]!["textDocument"]!.AsObject())
            .ToList();

    private async Task RunSpecAsync(string spec, string title, JsonObject input)
    {
        File.Exists(Path.Combine(SpecSourceDir, spec)).Should().BeTrue("the QA spec {0} is committed", spec);
        var run = Guid.NewGuid().ToString("N")[..8];

        // The specs import the designer by relative path, so they are staged under src/. tsconfig.json and
        // vite.config.ts exclude src/__forge_e2e__ from `tsc` and from a plain `npm test`; only the spec named in
        // FORGE_E2E_SPEC is collected, so a stage left behind by a killed host cannot break the designer gates.
        var e2eRoot = Path.Combine(DesignerDir, "src", E2eFolderName);
        var stage = Path.Combine(e2eRoot, run);
        var specRelative = $"src/{E2eFolderName}/{run}/{spec}";
        var scratch = Path.Combine(Path.GetTempPath(), $"opanet-e2e-designer-{run}");
        Directory.CreateDirectory(scratch);

        ProcessResult result;
        var inputFile = Path.Combine(scratch, "input.json");
        var observationFile = Path.Combine(scratch, "observation.json");
        var reportFile = Path.Combine(scratch, "report.json");
        try
        {
            await File.WriteAllTextAsync(inputFile, input.ToJsonString());

            // Staging runs under NodeGate, so no other run's stage is live and every existing entry is stale.
            await NodeGate.WaitAsync();
            try
            {
                PurgeStaleStages(e2eRoot);
                Directory.CreateDirectory(stage);
                File.Copy(Path.Combine(SpecSourceDir, "harness.ts"), Path.Combine(stage, "harness.ts"));
                File.Copy(Path.Combine(SpecSourceDir, spec), Path.Combine(stage, spec));

                var vitest = Path.Combine(DesignerDir, "node_modules", "vitest", "vitest.mjs");
                File.Exists(vitest).Should().BeTrue("node_modules must be restored before a spec runs");
                result = await RunAsync(
                    "node",
                    [vitest, "run", specRelative, "--reporter=json", $"--outputFile={reportFile}"],
                    DesignerDir,
                    env =>
                    {
                        env["FORGE_E2E_SPEC"] = specRelative;
                        env["FORGE_E2E_INPUT"] = inputFile;
                        env["FORGE_E2E_OBSERVATIONS"] = observationFile;
                        env["CI"] = "true";
                    },
                    VitestTimeout);
            }
            finally
            {
                TryDelete(stage);
                if (Directory.Exists(e2eRoot) && !Directory.EnumerateFileSystemEntries(e2eRoot).Any())
                {
                    TryDelete(e2eRoot);
                }

                NodeGate.Release();
            }

            this.output.WriteLine($"vitest {spec} exited {result.ExitCode}");
            File.Exists(reportFile).Should().BeTrue("vitest must write its JSON report:\n{0}", result.Tail);
            var report = JsonNode.Parse(await File.ReadAllTextAsync(reportFile))!;
            var assertions = report["testResults"]!.AsArray().SelectMany(f => f!["assertionResults"]!.AsArray()).ToList();
            var failures = string.Join(
                "\n",
                report["testResults"]!.AsArray().Select(f => (string?)f!["message"])
                    .Concat(assertions.SelectMany(a => a!["failureMessages"]?.AsArray() ?? []).Select(m => (string?)m))
                    .Where(m => !string.IsNullOrEmpty(m)));
            assertions.Should().HaveCount(1, "the spec holds one test:\n{0}\n{1}", failures, result.Tail);
            ((string?)assertions[0]!["title"]).Should().Be(title);
            ((string?)assertions[0]!["status"]).Should().Be("passed", "the spec must pass, never skip:\n{0}\n{1}", failures, result.Tail);
            ((int)report["numPendingTests"]!).Should().Be(0);
            ((int)report["numTodoTests"]!).Should().Be(0);
            result.ExitCode.Should().Be(0, result.Tail);

            File.Exists(observationFile).Should().BeTrue("the spec records its observations");
            this.observation = JsonNode.Parse(await File.ReadAllTextAsync(observationFile))!.AsObject();
        }
        finally
        {
            TryDelete(scratch);
        }
    }

    // Removes stages a killed or timed-out run left behind; a stage that cannot be removed fails the run loudly
    // rather than lingering unnoticed behind the .gitignore entry.
    private static void PurgeStaleStages(string e2eRoot)
    {
        if (!Directory.Exists(e2eRoot))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(e2eRoot).ToList())
        {
            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, recursive: true);
            }
            else
            {
                File.Delete(entry);
            }
        }

        Directory.EnumerateFileSystemEntries(e2eRoot).Should().BeEmpty("stale {0} stages must be removed before staging", E2eFolderName);
    }

    private static string StepCondition(string[] lines, int index)
    {
        for (var i = index; i >= 0; i--)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("if:", StringComparison.Ordinal))
            {
                return trimmed;
            }

            if (trimmed.StartsWith("- name:", StringComparison.Ordinal))
            {
                break;
            }
        }

        return string.Empty;
    }

    private static string ReadEmbedded(string name)
    {
        using var stream = typeof(DesignerShellAndMonacoEditorSteps).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded resource '{name}' was not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n") + "\n";

    private static IEnumerable<string> Strings(JsonNode? array) => array!.AsArray().Select(n => (string)n!);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return OnDiskCasing(dir);
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    // AppContext.BaseDirectory keeps the caller's casing (e.g. "e:\work\..."). Node keys ES modules by URL, so a cwd
    // whose casing differs from the real path makes the spec import a second copy of `vitest` and fail with
    // "Vitest failed to find the current suite". Every path handed to node is therefore rebuilt from on-disk names.
    private static string OnDiskCasing(DirectoryInfo dir)
    {
        if (!OperatingSystem.IsWindows())
        {
            return dir.FullName;
        }

        var segments = new Stack<string>();
        for (var current = dir; current.Parent is not null; current = current.Parent)
        {
            var actual = current.Parent.EnumerateDirectories(current.Name).FirstOrDefault();
            segments.Push(actual?.Name ?? current.Name);
        }

        var root = dir.Root.FullName;
        if (root.Length >= 2 && root[1] == ':')
        {
            root = char.ToUpperInvariant(root[0]) + root[1..];
        }

        return Path.Combine([root, .. segments]);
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

    private static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> args,
        string workingDirectory,
        Action<IDictionary<string, string?>>? configure,
        TimeSpan timeout)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        configure?.Invoke(info.Environment);

        var log = new StringBuilder();
        using var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (log) { log.AppendLine(e.Data); } } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (log) { log.AppendLine(e.Data); } } };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} {string.Join(' ', info.ArgumentList)} did not finish within {timeout}.\n{Tail(log)}");
        }

        process.WaitForExit();
        return new ProcessResult(process.ExitCode, Tail(log));
    }

    private static string Tail(StringBuilder log)
    {
        string text;
        lock (log)
        {
            text = log.ToString();
        }

        return text.Length <= 6000 ? text : "..." + text[^6000..];
    }

    private sealed record ProcessResult(int ExitCode, string Tail);
}
