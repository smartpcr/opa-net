// -----------------------------------------------------------------------
// <copyright file="h0-gate-recoverySteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:IMPLEMENT-E2E-USING-" is not a legal C# identifier (':' and '-'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>h0-gate-recovery.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Harness Foundation
/// H0", Stage 1.10 H0 Gate Recovery, D-15). The MSTest 3 copies under <c>obj/&lt;cfg&gt;/net10.0/BddSuite.MsTest3/</c>
/// written by this project's build-order reference are compared with their sources and parsed with Roslyn; the
/// committed <c>BddSuiteMsTest3Rewrite</c> task runs under this OS's MSBuild in a <see cref="TempDirFixture"/>; the
/// acceptance projects run with <c>dotnet test --no-build</c> and the TRX logger (service:vstest-trx); and the
/// committed <c>scripts/finalize-closing-pr.ps1</c> runs under <c>pwsh</c> with <c>gh</c>, <c>git</c> and
/// <c>suiterun</c> shims first on <c>PATH</c> (service:local-fs). Nothing is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H0GateRecoverySteps
{
    private const string FeatureTitle = "harness_foundation_h0_h0_gate_recovery";
    private const string MsTestProject = "tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string FinalizeScript = "scripts/finalize-closing-pr.ps1";
    private const string StagesPath = "tests/bdd/stages.yaml";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string GateBegin = "<!-- gate-evidence:begin -->";
    private const string GateEnd = "<!-- gate-evidence:end -->";
    private const string RunUrl = "https://github.com/smartpcr/opa-net/actions/runs/1001";
    private const string EscapedQuote = "\\\"";
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(10);
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly string[] GateOses = ["ubuntu-latest", "windows-latest"];
    private static readonly string[] GateConfigurations = ["Debug", "Release"];

    // The two literal AD-14 rewrites, kept independent of the csproj and of GeneratedSuitesRewriteTests.
    private static readonly (string From, string To)[] Rewrites =
    [
        (".TestMethod(DisplayName = ", ".TestMethod("),
        ("context.Properties.TryGetValue(name, out var value) ? value as string : null", "context.Properties.Contains(name) ? context.Properties[name] as string : null"),
    ];

    // A generated-style file with escaped quotes, an escaped backslash and both MSTest 4-only constructs.
    private const string ProbeSource = """
        namespace Probe;

        public sealed class Suite_Probe
        {
            [global::Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod(DisplayName = "PAR-001 parses \"a\" module [n=0]")]
            public void Case0() => Run("PAR-001 parses \"a\" module", "C:\\suites\\rego.yml");

            private static string? Setting(global::Microsoft.VisualStudio.TestTools.UnitTesting.TestContext context, string name) =>
                context.Properties.TryGetValue(name, out var value) ? value as string : null;
        }

        """;

    // gh: logs argv to gh.log; replays pr.json, run-list.json, run-view.json and artifacts/<name>/; `pr edit` stores
    // the body under edits/ and updates pr.json. Anything else exits 9.
    private const string GhShim = """
        Set-StrictMode -Off
        $ErrorActionPreference = 'Continue'
        $argv = @($args | ForEach-Object { "$_" })
        $state = $env:FINALIZE_SHIM_STATE
        Add-Content -LiteralPath (Join-Path $state 'gh.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
        function Get-Option([string] $Name) {
            $index = [array]::IndexOf($argv, $Name)
            if ($index -ge 0 -and $index + 1 -lt $argv.Count) { return $argv[$index + 1] }
            return $null
        }

        $utf8 = [System.Text.UTF8Encoding]::new($false)
        $prPath = Join-Path $state 'pr.json'
        switch ("$($argv[0]) $($argv[1])") {
            'pr view' { [System.IO.File]::ReadAllText($prPath, $utf8); exit 0 }
            'pr edit' {
                $directory = Join-Path $state 'edits'
                [void] (New-Item -ItemType Directory -Path $directory -Force)
                $text = [System.IO.File]::ReadAllText((Get-Option '--body-file'), $utf8)
                $count = @(Get-ChildItem -LiteralPath $directory -File).Count + 1
                [System.IO.File]::WriteAllText((Join-Path $directory "$count.md"), $text, $utf8)
                $pr = [System.IO.File]::ReadAllText($prPath, $utf8) | ConvertFrom-Json -AsHashtable
                $pr.body = $text
                [System.IO.File]::WriteAllText($prPath, ($pr | ConvertTo-Json -Depth 10), $utf8)
                exit 0
            }
            'run list' { [System.IO.File]::ReadAllText((Join-Path $state 'run-list.json'), $utf8); exit 0 }
            'run view' { [System.IO.File]::ReadAllText((Join-Path $state 'run-view.json'), $utf8); exit 0 }
            'run download' {
                $source = Join-Path $state "artifacts/$(Get-Option '--name')"
                if (-not (Test-Path -LiteralPath $source)) { [Console]::Error.WriteLine("no artifact $(Get-Option '--name')"); exit 1 }
                Copy-Item -Path (Join-Path $source '*') -Destination (Get-Option '--dir') -Recurse
                exit 0
            }
        }

        exit 9
        """;

    // git (canned): logs argv; `merge-base` prints merge-base.txt; `show <rev>:<path>` replays git-show/<rev>.yaml.
    private const string CannedGitShim = """
        Set-StrictMode -Off
        $argv = @($args | ForEach-Object { "$_" })
        $state = $env:FINALIZE_SHIM_STATE
        Add-Content -LiteralPath (Join-Path $state 'git.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
        if ($argv[0] -eq 'merge-base') {
            $file = Join-Path $state 'merge-base.txt'
            if (-not (Test-Path -LiteralPath $file)) { exit 1 }
            [System.IO.File]::ReadAllText($file).Trim()
            exit 0
        }

        if ($argv[0] -eq 'show') {
            $revision = ($argv[1] -split ':', 2)[0]
            $file = Join-Path $state "git-show/$($revision -replace '[\\/]', '_').yaml"
            if (-not (Test-Path -LiteralPath $file)) { exit 128 }
            [System.IO.File]::ReadAllText($file)
        }

        exit 0
        """;

    // git (logging): logs argv, then forwards to the real git named by FINALIZE_REAL_GIT.
    private const string LoggingGitShim = """
        Set-StrictMode -Off
        $argv = @($args | ForEach-Object { "$_" })
        Add-Content -LiteralPath (Join-Path $env:FINALIZE_SHIM_STATE 'git.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
        & $env:FINALIZE_REAL_GIT @argv
        exit $LASTEXITCODE
        """;

    private const string SuiterunShim = """
        Set-StrictMode -Off
        Add-Content -LiteralPath (Join-Path $env:FINALIZE_SHIM_STATE 'suiterun.log') -Value (ConvertTo-Json -Compress -InputObject @($args | ForEach-Object { "$_" }))
        exit 0
        """;

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<ProcessRun> gateRuns = [];
    private readonly List<FinalizeRun> finalizeRuns = [];

    private string[] sources = [];
    private string[] copies = [];
    private string copyDirectory = string.Empty;
    private List<string> mismatches = [];
    private List<string> cleanDiagnostics = [];
    private List<string> corruptedDiagnostics = [];
    private ProcessRun? probeRun;
    private string? probeTarget;
    private ProcessRun? classRun;
    private string? resultsDirectory;
    private ProcessRun? verifier;
    private string? state;
    private string? work;
    private string? origin;
    private string? headBefore;
    private string? stagesBefore;
    private PesterSummary? pester;
    private string? pesterTest;

    public H0GateRecoverySteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(H0GateRecoverySteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private string State => this.state ?? throw new InvalidOperationException("No shim directory was created.");

    private FinalizeRun LastRun => this.finalizeRuns.Count > 0 ? this.finalizeRuns[^1] : throw new InvalidOperationException("The script has not run.");

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            // git writes its object files read-only; clear the flag so the fixture can delete the tree.
            if (disposable is TempDirFixture fixture && Directory.Exists(fixture.Path))
            {
                foreach (var file in Directory.EnumerateFiles(fixture.Path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
            }

            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- MSTest 3 copies (service:repo-tree) ----------------
    [Given("the OpaNet.Acceptance.MsTest project built in this run's configuration, with generated {string} and rewritten {string} folders under its obj")]
    public void GivenTheBuiltCopies(string sourceFolder, string copyFolder)
    {
        var intermediate = RepoPath($"{MsTestProject}/obj/{BuildConfiguration}/net10.0");
        this.sources = RequireGenerated(Path.Combine(intermediate, sourceFolder));
        this.copyDirectory = Path.Combine(intermediate, copyFolder);
        this.copies = RequireGenerated(this.copyDirectory);
        this.output.WriteLine($"{this.sources.Length} sources, {this.copies.Length} copies under {intermediate}");
    }

    [Given("the {string} copies this build wrote for this OS and configuration")]
    public void GivenTheCopies(string copyFolder) => this.GivenTheBuiltCopies("BddSuite", copyFolder);

    [When("each {string} copy is compared with its {string} source after the two literal AD-14 rewrites")]
    public void WhenTheCopiesAreCompared(string copyFolder, string sourceFolder)
    {
        Path.GetFileName(this.copyDirectory).Should().Be(copyFolder);
        this.sources.Should().OnlyContain(s => Path.GetFileName(Path.GetDirectoryName(s)) == sourceFolder);
        this.mismatches = this.sources
            .Where(source =>
            {
                var copy = Path.Combine(this.copyDirectory, Path.GetFileName(source));
                return !File.Exists(copy) || !File.ReadAllBytes(copy).AsSpan().SequenceEqual(Utf8.GetBytes(Rewrite(File.ReadAllText(source))));
            })
            .ToList();
    }

    [Then("every source has one copy of the same name and every pair is byte-equal")]
    public void ThenEveryPairIsByteEqual()
    {
        this.copies.Select(Path.GetFileName).Should().BeEquivalentTo(this.sources.Select(Path.GetFileName));
        this.mismatches.Should().BeEmpty("each copy equals its source after the two AD-14 rewrites, byte for byte");
    }

    [Then("at least one copy contains an escaped double quote, and no copy contains {string} or {string}")]
    public void ThenTheCopiesKeepEscapes(string displayName, string tryGetValue)
    {
        this.copies.Should().Contain(c => File.ReadAllText(c).Contains(EscapedQuote, StringComparison.Ordinal), "the comparison covers the D-15 case");
        foreach (var copy in this.copies)
        {
            File.ReadAllText(copy).Should().NotContain(displayName).And.NotContain(tryGetValue, "{0} is rewritten", copy);
        }
    }

    [When("the committed MSBuild task {string} of {string} rewrites a source with escaped quotes and both MSTest 4 constructs under this OS's MSBuild")]
    public async Task WhenTheRewriteTaskRuns(string taskName, string csproj)
    {
        // The committed UsingTask element, copied verbatim into a probe project, so this OS's MSBuild runs the real code.
        var usingTask = XDocument.Load(RepoPath(csproj)).Root!.Elements("UsingTask")
            .Single(e => (string?)e.Attribute("TaskName") == taskName);
        var directory = this.NewDirectory();
        var source = Path.Combine(directory, "Probe.g.cs");
        this.probeTarget = Path.Combine(directory, "copies", "Probe.g.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(this.probeTarget)!);
        File.WriteAllText(source, Normalize(ProbeSource), Utf8);
        var probe = Path.Combine(directory, "probe.proj");
        new XDocument(new XElement(
            "Project",
            new XElement(usingTask),
            new XElement("Target", new XAttribute("Name", "Probe"), new XElement(taskName, new XAttribute("Source", source), new XAttribute("Target", this.probeTarget)))))
            .Save(probe);

        this.probeRun = await RunDotnetAsync(["msbuild", probe, "-t:Probe", "-nologo", "-nodeReuse:false", "-v:m"], null);
        this.output.WriteLine($"{this.probeRun.Command} -> exit {this.probeRun.ExitCode}");
    }

    [Then("MSBuild exits {int} and the target equals the source after the two rewrites byte for byte, keeping every escaped quote")]
    public void ThenTheProbeTargetIsRewritten(int exitCode)
    {
        this.probeRun!.ExitCode.Should().Be(exitCode, this.probeRun.Describe());
        var expected = Rewrite(Normalize(ProbeSource));
        expected.Should().NotBe(Normalize(ProbeSource), "the probe carries both constructs");
        File.ReadAllBytes(this.probeTarget!).Should().Equal(Utf8.GetBytes(expected));
        Regex.Matches(File.ReadAllText(this.probeTarget!), Regex.Escape(EscapedQuote)).Count.Should().Be(4);
        File.ReadAllText(this.probeTarget!).Should().Contain("C:\\\\suites\\\\rego.yml");
    }

    [When("the committed test class {string} of {string} runs with the TRX logger into a fresh results directory")]
    public async Task WhenTheTestClassRuns(string testClass, string project)
    {
        this.resultsDirectory = this.NewDirectory();
        this.classRun = await RunGateProjectAsync(project, this.resultsDirectory, $"FullyQualifiedName~{testClass}");
        this.output.WriteLine($"{this.classRun.Command} -> exit {this.classRun.ExitCode}");
    }

    [Then("that run exits {int} and its TRX reports the tests {string} Passed, with {int} failed and {int} not executed")]
    public void ThenTheClassRunPassed(int exitCode, string tests, int failed, int notExecuted)
    {
        this.classRun!.ExitCode.Should().Be(exitCode, this.classRun.Describe());
        var trx = this.FindTrx("OpaNet.Acceptance.UnitTest.dll");
        AssertCounters(trx, failed, notExecuted);
        var outcomes = Outcomes(trx);
        outcomes.Keys.Should().BeEquivalentTo(SplitList(tests), "the filter selects exactly that class");
        outcomes.Values.Should().OnlyContain(o => o == "Passed");
    }

    // ---------------- The gate (service:vstest-trx) ----------------
    [Given("the committed build.yml's {string} job builds and tests every combination of {string} and {string}, testing with the TRX logger")]
    public void GivenTheBuildMatrix(string job, string oses, string configurations)
    {
        SplitList(oses).Should().Equal(GateOses);
        SplitList(configurations).Should().Equal(GateConfigurations);
        var lines = Normalize(EmbeddedResources.ReadText(typeof(H0GateRecoverySteps).Assembly, "workflows/build.yml")).Split('\n');
        var start = Array.FindIndex(lines, l => l == $"  {job}:");
        start.Should().BeGreaterThanOrEqualTo(0, "build.yml has the '{0}' job", job);
        var end = Array.FindIndex(lines, start + 1, l => Regex.IsMatch(l, @"^  \S"));
        var block = lines[start..(end < 0 ? lines.Length : end)];
        string[] List(string key) => block.Select(l => Regex.Match(l, $@"^\s+{key}:\s*\[(.*)\]\s*$")).Single(m => m.Success).Groups[1].Value
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        List("os").Should().Equal(GateOses);
        List("configuration").Should().Equal(GateConfigurations);
        block.Should().Contain(l => l.Trim() == "runs-on: ${{ matrix.os }}");
        block.Should().Contain(l => l.Contains("run: dotnet build ", StringComparison.Ordinal) && l.Contains("--configuration ${{ matrix.configuration }}", StringComparison.Ordinal));
        block.Should().Contain(l => l.Contains("run: dotnet test ", StringComparison.Ordinal) && l.Contains("--configuration ${{ matrix.configuration }}", StringComparison.Ordinal)
            && l.Contains("--logger trx", StringComparison.Ordinal));
    }

    [When("each copy is parsed as C#")]
    public void WhenTheCopiesAreParsed()
    {
        this.cleanDiagnostics = this.copies.SelectMany(c => Diagnostics(c, File.ReadAllText(c))).ToList();
    }

    [Then("no copy reports any of {string}")]
    public void ThenNoCopyReports(string ids)
    {
        this.cleanDiagnostics.Where(d => SplitList(ids).Any(id => d.Contains(id, StringComparison.Ordinal))).Should().BeEmpty();
    }

    [When("each copy's escaped quotes are turned into slash-quotes, as MSBuild on Unix did before D-15, and the copies are parsed again")]
    public void WhenTheCopiesAreCorrupted()
    {
        this.corruptedDiagnostics = this.copies
            .Select(c => (Copy: c, Text: File.ReadAllText(c)))
            .Where(t => t.Text.Contains(EscapedQuote, StringComparison.Ordinal))
            .SelectMany(t => Diagnostics(t.Copy, t.Text.Replace(EscapedQuote, "/\"", StringComparison.Ordinal)))
            .ToList();
    }

    [Then("the corrupted copies report at least one of {string}")]
    public void ThenTheCorruptedCopiesReport(string ids)
    {
        this.corruptedDiagnostics.Should().Contain(d => SplitList(ids).Any(id => d.Contains(id, StringComparison.Ordinal)), "the parse catches the D-15 corruption");
    }

    [When("the gate's dotnet test runs {string} with the TRX logger into a fresh results directory, with OPANET_ACCEPTANCE_JOURNAL set to {string} there")]
    public async Task WhenTheGateRuns(string projects, string journal)
    {
        journal.Should().Be("acceptance-executed.jsonl");
        this.resultsDirectory = this.NewDirectory();
        foreach (var project in SplitList(projects))
        {
            var run = await RunGateProjectAsync(project, this.resultsDirectory, filter: null);
            this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}");
            this.gateRuns.Add(run);
        }
    }

    [When("{string} verifies the results directory")]
    public async Task WhenTheVerifierRuns(string script)
    {
        this.verifier = await RunPwshAsync(["-File", RepoPath(script), "-ResultsDirectory", this.resultsDirectory!], RepoRoot, null);
        this.output.WriteLine(this.verifier.Describe());
    }

    [Then("every gate dotnet test run exited {int}")]
    public void ThenEveryGateRunExited(int exitCode)
    {
        this.gateRuns.Should().HaveCount(2);
        foreach (var run in this.gateRuns)
        {
            run.ExitCode.Should().Be(exitCode, run.Describe());
        }
    }

    [Then("the {string} TRX reports {int} failed and {int} not executed")]
    public void ThenTheTrxCounters(string dll, int failed, int notExecuted) => AssertCounters(this.FindTrx(dll), failed, notExecuted);

    [Then("the {string} TRX reports the tests {string} Passed")]
    public void ThenTheTrxReportsPassed(string dll, string tests)
    {
        var outcomes = Outcomes(this.FindTrx(dll));
        foreach (var test in SplitList(tests))
        {
            outcomes.Should().ContainKey(test).WhoseValue.Should().Be("Passed");
        }
    }

    [Then("the verifier exits {int}")]
    public void ThenTheVerifierExits(int exitCode) => this.verifier!.ExitCode.Should().Be(exitCode, this.verifier.Describe());

    // ---------------- finalize-closing-pr.ps1 closedIn (service:local-fs) ----------------
    [Given("a fresh finalize-closing-pr shim directory with {string}, {string} and {string} shims first on PATH")]
    public void GivenAShimDirectory(string gh, string git, string suiterun)
    {
        new[] { gh, git, suiterun }.Should().Equal("gh", "git", "suiterun");
        this.state = this.NewDirectory();
        this.WriteText("bin/gh.ps1", GhShim);
        this.WriteText("bin/git.ps1", CannedGitShim);
        this.WriteText("bin/suiterun.ps1", SuiterunShim);
    }

    [Given("the shimmed {string} returns an {string} PR on head {string} of branch {string} into {string} with the body:")]
    public void GivenThePr(string command, string prState, string head, string branch, string baseRef, string body)
    {
        command.Should().Be("gh pr view 99");
        this.WritePr(prState, head, branch, baseRef, Normalize(body) + "\n");
    }

    [Given("the shimmed {string} prints the merge base {string}")]
    public void GivenTheMergeBase(string command, string mergeBase)
    {
        command.Should().Be("git merge-base origin/main hhh111");
        this.WriteText("merge-base.txt", mergeBase);
    }

    [Given("the shimmed {string} returns a stages.yaml where {string} is {string} with closedIn {string} at {string}")]
    [When("the shimmed {string} instead returns a stages.yaml where {string} is {string} with closedIn {string} at {string}")]
    public void GivenGitShow(string command, string stage, string status, string closedIn, string revision)
    {
        command.Should().Be("git show");
        stage.Should().Be("stage-h0");
        this.WriteText($"git-show/{revision.Replace('/', '_')}.yaml", StagesYaml(status, closedIn));
    }

    [Given("no other stage is closed at {string}")]
    public void GivenNoOtherStageClosed(string revision)
    {
        var lines = File.ReadAllLines(Path.Combine(this.State, "git-show", $"{revision}.yaml"));
        lines.Count(l => l.Trim() == "status: closed").Should().Be(1, "only stage-h0 is closed at {0}", revision);
    }

    [Given("the shimmed run metadata has a completed pull_request run on {string} whose four {string} jobs concluded {string}, with each leg's manifest on {string}")]
    public void GivenAGreenRun(string head, string job, string conclusion, string manifestSha)
    {
        var jobs = new JsonArray();
        var number = 0;
        foreach (var os in GateOses)
        {
            foreach (var configuration in GateConfigurations)
            {
                jobs.Add(new JsonObject
                {
                    ["name"] = $"{job} ({os}, {configuration})", ["status"] = "completed", ["conclusion"] = conclusion, ["url"] = $"{RunUrl}/job/{++number}",
                });
                var directory = $"artifacts/test-results-{os}-{configuration}";
                this.WriteJson($"{directory}/acceptance-expected.json", new JsonObject
                {
                    ["schema"] = "opanet-acceptance-expected/v1", ["selection"] = "gate", ["headSha"] = manifestSha, ["ledgerCases"] = 0,
                });
                this.WriteText($"{directory}/acceptance.trx", NewTrx(240));
            }
        }

        var run = new JsonObject { ["databaseId"] = 1001, ["status"] = "completed", ["conclusion"] = conclusion, ["url"] = RunUrl, ["headSha"] = head };
        this.WriteJson("run-list.json", new JsonArray(run.DeepClone()));
        run["jobs"] = jobs;
        this.WriteJson("run-view.json", run);
    }

    [When("a git repository with a bare origin is set up whose {string} holds a stages.yaml where {string} is {string} with closedIn {string}")]
    public async Task WhenAGitRepository(string baseBranch, string stage, string status, string closedIn)
    {
        stage.Should().Be("stage-h0");
        this.origin = Path.Combine(this.State, "origin.git");
        this.work = Path.Combine(this.State, "work");
        var hooks = Directory.CreateDirectory(Path.Combine(this.State, "no-hooks")).FullName;
        await this.GitAsync(this.State, "init", "--quiet", "--bare", "-b", baseBranch, this.origin);
        await this.GitAsync(this.State, "init", "--quiet", "-b", baseBranch, this.work);
        foreach (var (key, value) in new[]
                 {
                     ("user.name", "gate-recovery-e2e"), ("user.email", "gate-recovery-e2e@example.invalid"), ("core.autocrlf", "false"),
                     ("commit.gpgsign", "false"), ("core.hooksPath", hooks),
                 })
        {
            await this.GitAsync(this.work, "config", key, value);
        }

        this.WriteStages(StagesYaml(status, closedIn));
        await this.GitAsync(this.work, "add", ".");
        await this.GitAsync(this.work, "commit", "--quiet", "-m", "base");
        await this.GitAsync(this.work, "remote", "add", "origin", this.origin);
        await this.GitAsync(this.work, "push", "--quiet", "origin", baseBranch);
    }

    [When("its branch {string} commits and pushes a stages.yaml where {string} is {string} with closedIn {string} while {string} stays {string} with closedIn {string}")]
    public async Task WhenTheBranchRecloses(string branch, string stage, string status, string closedIn, string other, string otherStatus, string otherClosedIn)
    {
        (stage, other).Should().Be(("stage-h0", "stage-h1"));
        await this.GitAsync(this.work!, "checkout", "--quiet", "-b", branch);
        this.WriteStages(StagesYaml(status, closedIn, otherStatus, otherClosedIn));
        await this.GitAsync(this.work!, "commit", "--quiet", "-am", $"reclose {stage}");
        await this.GitAsync(this.work!, "push", "--quiet", "origin", branch);
        this.headBefore = (await this.GitAsync(this.work!, "rev-parse", "HEAD")).Trim();
        this.stagesBefore = File.ReadAllText(this.StagesFile, Utf8);
    }

    [When("the shimmed {string} instead returns an {string} PR on that branch's head into {string} with the body:")]
    public async Task WhenThePrIsOnTheBranch(string command, string prState, string baseRef, string body)
    {
        command.Should().Be("gh pr view 99");
        var branch = (await this.GitAsync(this.work!, "rev-parse", "--abbrev-ref", "HEAD")).Trim();
        this.WritePr(prState, this.headBefore!, branch, baseRef, Normalize(body) + "\n");
    }

    [When("finalize-closing-pr.ps1 runs with {string}")]
    public Task WhenTheScriptRuns(string arguments) => this.RunFinalizeAsync(arguments, this.State);

    [When("finalize-closing-pr.ps1 runs in the git repository, through a logging {string} shim over the real git, with {string}")]
    public Task WhenTheScriptRunsInTheRepository(string git, string arguments)
    {
        git.Should().Be("git");
        this.WriteText("bin/git.ps1", LoggingGitShim);
        return this.RunFinalizeAsync(arguments, this.work!);
    }

    [Then("the run exits {int}")]
    public void ThenTheRunExits(int exitCode) => this.LastRun.ExitCode.Should().Be(exitCode, this.LastRun.Describe());

    [Then("the run's output names each of {string}")]
    public void ThenTheOutputNames(string names)
    {
        foreach (var name in names.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            this.LastRun.Output.Should().Contain(name, this.LastRun.Describe());
        }
    }

    [Then("the run's output names no stage and no {string}")]
    public void ThenTheOutputNamesNoStage(string text)
    {
        this.LastRun.Output.Should().NotContain("stage '", this.LastRun.Describe()).And.NotContain(text);
    }

    [Then("the run's gh log has no {string} call")]
    public void ThenTheGhLogHasNo(string command)
    {
        this.LastRun.GhCalls.Should().NotBeEmpty(this.LastRun.Describe());
        this.LastRun.GhCalls.Select(c => string.Join(' ', c.Take(2))).Should().NotContain(command, this.LastRun.Describe());
        this.LastRun.Edits.Should().BeEmpty(this.LastRun.Describe());
    }

    [Then("the run's git log shows {string} of {string} and {string}")]
    public void ThenTheGitLogShows(string verb, string first, string second)
    {
        this.LastRun.GitCalls.Where(c => c.Length > 1 && c[0] == verb).Select(c => c[1]).Should().Equal([first, second], this.LastRun.Describe());
    }

    [Then("the run's git log has no {string} of {string} and no {string} or {string} call")]
    public void ThenTheGitLogHasNo(string verb, string target, string commit, string push)
    {
        this.LastRun.GitCalls.Should().NotContain(c => c.Length > 1 && c[0] == verb && c[1] == target, this.LastRun.Describe());
        this.LastRun.GitCalls.Select(GitVerb).Should().NotContain([commit, push], this.LastRun.Describe());
    }

    [Then("the run's suiterun log is empty")]
    public void ThenTheSuiterunLogIsEmpty() => this.LastRun.SuiterunCalls.Should().BeEmpty(this.LastRun.Describe());

    [Then("the run's suiterun log shows exactly {string}")]
    public void ThenTheSuiterunLogShows(string call) =>
        this.LastRun.SuiterunCalls.Select(c => string.Join(' ', c)).Should().Equal([call], this.LastRun.Describe());

    [Then("the run passed {int} body to {string}, reading {string} and never {string}")]
    public void ThenTheRunPassedACorrectedBody(int bodies, string command, string reads, string never)
    {
        command.Should().Be("gh pr edit");
        this.LastRun.Edits.Should().HaveCount(bodies, this.LastRun.Describe());
        this.LastRun.Edits.Should().OnlyContain(b => b.Contains(reads, StringComparison.Ordinal) && !b.Contains(never, StringComparison.Ordinal));
    }

    [Then("the run passed {int} body to {string}, whose gate-evidence block reads {string} and whose text outside it is unchanged")]
    public void ThenTheRunRecordedEvidence(int bodies, string command, string line)
    {
        command.Should().Be("gh pr edit");
        this.LastRun.Edits.Should().HaveCount(bodies, this.LastRun.Describe());
        var body = this.LastRun.Edits[0];
        Normalize(Block(body)).Split('\n').Should().Contain(line);
        Outside(body).Should().Be(Outside(this.LastRun.BodyBefore));
    }

    [Then("stages.yaml differs from before only in the {string} {string} line, which now reads {string}")]
    public void ThenStagesDifferOnlyIn(string stage, string key, string value)
    {
        var before = this.stagesBefore!.Split('\n');
        var after = File.ReadAllText(this.StagesFile, Utf8).Split('\n');
        after.Should().HaveCount(before.Length);
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        changed.Should().ContainSingle(this.LastRun.Describe());
        before[changed[0]].Trim().Should().StartWith(key);
        after[changed[0]].Should().Be(Regex.Replace(before[changed[0]], @"(?<=closedIn:\s*)\S+", value));
        before.Take(changed[0]).Last(l => l.TrimStart().StartsWith("- id:", StringComparison.Ordinal)).Trim().Should().Be($"- id: {stage}");
    }

    [Then("{string} still reads closedIn {string}")]
    public void ThenTheOtherStageStillReads(string stage, string closedIn)
    {
        var lines = File.ReadAllText(this.StagesFile, Utf8).Split('\n');
        var start = Array.FindIndex(lines, l => l.Trim() == $"- id: {stage}");
        lines.Skip(start + 1).TakeWhile(l => !l.TrimStart().StartsWith("- id:", StringComparison.Ordinal)).Select(l => l.Trim())
            .Should().Contain($"closedIn: {closedIn}");
    }

    [Then("the repository's last commit is {string}, is pushed to origin's {string} and leaves a clean checkout")]
    public async Task ThenTheLastCommitIsPushed(string subject, string branch)
    {
        (await this.GitAsync(this.work!, "log", "-1", "--format=%s")).Trim().Should().Be(subject);
        var head = (await this.GitAsync(this.work!, "rev-parse", "HEAD")).Trim();
        (await this.GitAsync(this.work!, "rev-parse", "HEAD~1")).Trim().Should().Be(this.headBefore, "the fix sits on the PR head");
        (await this.GitAsync(this.State, "--git-dir", this.origin!, "rev-parse", $"refs/heads/{branch}")).Trim().Should().Be(head);
        (await this.GitAsync(this.work!, "status", "--porcelain")).Trim().Should().BeEmpty();
        (await this.GitAsync(this.work!, "diff", "--name-only", "HEAD~1", "HEAD")).Trim().Should().Be(StagesPath);
    }

    // ---------------- committed Pester test ----------------
    [When("the committed Pester test {string} of {string} runs")]
    public async Task WhenThePesterTestRuns(string testName, string testFile)
    {
        var runner = Path.Combine(this.NewDirectory(), "run-pester.ps1");
        File.WriteAllText(runner, """
            param([string] $Path, [string] $FullName)
            $ErrorActionPreference = 'Stop'
            Import-Module Pester -MinimumVersion 5.0 -ErrorAction Stop
            $configuration = New-PesterConfiguration
            $configuration.Run.Path = $Path
            $configuration.Run.PassThru = $true
            $configuration.Filter.FullName = $FullName
            $configuration.Output.Verbosity = 'Detailed'
            $result = Invoke-Pester -Configuration $configuration
            [ordered]@{
                version = (Get-Module Pester).Version.ToString()
                passed  = $result.PassedCount
                failed  = $result.FailedCount
                skipped = $result.SkippedCount
                tests   = @($result.Tests | ForEach-Object { "$($_.Path -join '.')=$($_.Result)" })
            } | ConvertTo-Json -Compress
            """);

        this.pesterTest = testName;
        var pattern = "*." + Regex.Replace(testName, @"[\[\]\*\?`]", m => "`" + m.Value);
        var run = await RunPwshAsync(["-File", runner, "-Path", RepoPath(testFile), "-FullName", pattern], RepoRoot, null);
        var line = Normalize(run.Stdout).Split('\n').LastOrDefault(l => l.StartsWith('{'));
        line.Should().NotBeNull("the Pester runner prints a summary; Pester 5 must be installed for pwsh.\n{0}", run.Describe());
        var summary = JsonNode.Parse(line!)!;
        var tests = summary["tests"] is JsonArray array ? array.Select(t => (string)t!).ToList() : [(string)summary["tests"]!];
        this.pester = new PesterSummary((string)summary["version"]!, (int)summary["passed"]!, (int)summary["failed"]!, (int)summary["skipped"]!, tests, run);
    }

    [Then("Pester {int} reports that test Passed as the only selected test, with {int} failed or skipped")]
    public void ThenPesterReports(int major, int failedOrSkipped)
    {
        var summary = this.pester!;
        Version.Parse(summary.Version).Major.Should().BeGreaterThanOrEqualTo(major);
        summary.Passed.Should().Be(1, summary.Run.Describe());
        var selected = summary.Tests.Where(t => !t.EndsWith("=NotRun", StringComparison.Ordinal)).ToList();
        selected.Should().ContainSingle(summary.Run.Describe());
        selected[0].Should().EndWith($".{this.pesterTest}=Passed", summary.Run.Describe());
        (summary.Failed + summary.Skipped).Should().Be(failedOrSkipped, summary.Run.Describe());
        summary.Run.ExitCode.Should().Be(0, summary.Run.Describe());
    }

    // ---------------- helpers ----------------
    private static string Rewrite(string text) =>
        Rewrites.Aggregate(text, (current, rewrite) => current.Replace(rewrite.From, rewrite.To, StringComparison.Ordinal));

    private static string[] RequireGenerated(string directory)
    {
        Directory.Exists(directory).Should().BeTrue("{0} is written by the build of OpaNet.Acceptance.MsTest in {1}", directory, BuildConfiguration);
        var files = Directory.GetFiles(directory, "*.g.cs").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        files.Should().NotBeEmpty("{0} holds the generated suites", directory);
        return files;
    }

    private static IEnumerable<string> Diagnostics(string path, string text) =>
        CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview), path)
            .GetDiagnostics()
            .Select(d => $"{d.Id} {Path.GetFileName(path)}{d.Location.GetLineSpan().StartLinePosition}");

    private XDocument FindTrx(string dll)
    {
        XNamespace ns = TrxNamespace;
        var found = Directory.GetFiles(this.resultsDirectory!, "*.trx")
            .Select(XDocument.Load)
            .Where(x => x.Descendants(ns + "UnitTest").Select(u => (string?)u.Attribute("storage") ?? string.Empty)
                .Concat(x.Descendants(ns + "RunInfo").Select(r => r.Value))
                .Any(m => m.Contains(dll, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        found.Should().ContainSingle("the run writes one TRX for {0}", dll);
        return found[0];
    }

    private static void AssertCounters(XDocument trx, int failed, int notExecuted)
    {
        var counters = trx.Descendants(XName.Get("Counters", TrxNamespace)).Single();
        ((int)counters.Attribute("failed")!).Should().Be(failed);
        ((int)counters.Attribute("notExecuted")!).Should().Be(notExecuted);
    }

    // Test method name -> outcome of every result in the TRX.
    private static Dictionary<string, string> Outcomes(XDocument trx) =>
        trx.Descendants(XName.Get("UnitTestResult", TrxNamespace))
            .ToDictionary(r => ((string)r.Attribute("testName")!).Split('.')[^1], r => (string)r.Attribute("outcome")!);

    private static string StagesYaml(string h0Status, string h0ClosedIn, string h1Status = "open", string h1ClosedIn = "null") => Normalize($"""
        # e2e ledger
        stages:
          - id: stage-h0
            kind: harness
            status: {h0Status}
            closedIn: {h0ClosedIn}
            needs: []
            owes: 0
            provides: [core.*, wait, case.begin, case.end]
          - id: stage-h1
            kind: harness
            status: {h1Status}
            closedIn: {h1ClosedIn}
            needs: [stage-h0]
            owes: 1
            provides: [engine.eval]

        """);

    private static string NewTrx(double seconds)
    {
        var start = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="{Guid.NewGuid()}" name="e2e" xmlns="{TrxNamespace}">
              <Times creation="{start:o}" queuing="{start:o}" start="{start:o}" finish="{start.AddSeconds(seconds):o}" />
              <TestDefinitions><UnitTest name="t" storage="/repo/bin/release/net10.0/opanet.acceptance.mstest.dll" id="{Guid.NewGuid()}"><TestMethod codeBase="/repo/opanet.acceptance.mstest.dll" className="C" name="t" /></UnitTest></TestDefinitions>
              <ResultSummary outcome="Completed"><Counters total="1" executed="1" passed="1" failed="0" error="0" notExecuted="0" /></ResultSummary>
            </TestRun>
            """;
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Block(string body)
    {
        var start = body.IndexOf(GateBegin, StringComparison.Ordinal);
        var end = body.IndexOf(GateEnd, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start).And.BeGreaterThan(-1);
        return body[(start + GateBegin.Length)..end];
    }

    private static string Outside(string body) =>
        body[..(body.IndexOf(GateBegin, StringComparison.Ordinal) + GateBegin.Length)] + body[body.IndexOf(GateEnd, StringComparison.Ordinal)..];

    // The git subcommand, past leading "-C <dir>", "-c <key=value>" and "--git-dir <dir>" options.
    private static string GitVerb(string[] call)
    {
        var i = 0;
        while (i < call.Length && call[i] is "-C" or "-c" or "--git-dir")
        {
            i += 2;
        }

        return i < call.Length ? call[i] : string.Empty;
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string[]> ReadCalls(string log, int skip) =>
        File.Exists(log) ? File.ReadAllLines(log, Utf8).Skip(skip).Select(l => JsonSerializer.Deserialize<string[]>(l) ?? []).ToList() : [];

    private static int LineCount(string log) => File.Exists(log) ? File.ReadAllLines(log, Utf8).Length : 0;

    private string StagesFile => Path.Combine(this.work!, "tests", "bdd", "stages.yaml");

    private void WriteStages(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.StagesFile)!);
        File.WriteAllText(this.StagesFile, text, Utf8);
    }

    private void WriteText(string relative, string text)
    {
        var path = Path.Combine([this.State, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Utf8);
    }

    private void WriteJson(string relative, JsonNode node) =>
        this.WriteText(relative, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    private void WritePr(string prState, string head, string branch, string baseRef, string body) =>
        this.WriteJson("pr.json", new JsonObject
        {
            ["number"] = 99, ["state"] = prState, ["headRefOid"] = head, ["headRefName"] = branch, ["baseRefName"] = baseRef,
            ["body"] = body, ["comments"] = new JsonArray(), ["mergeCommit"] = null,
        });

    private string ReadPrBody() => (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(this.State, "pr.json"), Utf8))!["body"] ?? string.Empty;

    private async Task RunFinalizeAsync(string arguments, string workingDirectory)
    {
        var logs = new[] { "gh", "git", "suiterun" }.ToDictionary(t => t, t => Path.Combine(this.State, $"{t}.log"));
        var skip = logs.ToDictionary(p => p.Key, p => LineCount(p.Value));
        var edits = Path.Combine(this.State, "edits");
        var editsBefore = Directory.Exists(edits) ? Directory.GetFiles(edits).Length : 0;
        var bodyBefore = this.ReadPrBody();
        var environment = new Dictionary<string, string>
        {
            ["PATH"] = Path.Combine(this.State, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            ["FINALIZE_SHIM_STATE"] = this.State,
            ["FINALIZE_REAL_GIT"] = RealGit.Value,
        };
        var run = await RunPwshAsync(
            new[] { "-File", RepoPath(FinalizeScript) }.Concat(arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
            workingDirectory,
            environment);
        var newEdits = Directory.Exists(edits)
            ? Directory.GetFiles(edits).OrderBy(f => int.Parse(Path.GetFileNameWithoutExtension(f), System.Globalization.CultureInfo.InvariantCulture))
                .Skip(editsBefore).Select(f => File.ReadAllText(f, Utf8)).ToList()
            : [];
        this.finalizeRuns.Add(new FinalizeRun(
            run, bodyBefore, ReadCalls(logs["gh"], skip["gh"]), ReadCalls(logs["git"], skip["git"]), ReadCalls(logs["suiterun"], skip["suiterun"]), newEdits));
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}\n{run.Stdout}");
    }

    private async Task<string> GitAsync(string directory, params string[] args)
    {
        var info = NewStartInfo(RealGit.Value, directory);
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        var run = await RunAsync(info);
        run.ExitCode.Should().Be(0, run.Describe());
        return run.Stdout;
    }

    private static readonly Lazy<string> RealGit = new(() =>
    {
        var names = OperatingSystem.IsWindows() ? new[] { "git.exe", "git.cmd" } : ["git"];
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory.Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new InvalidOperationException("git must be on PATH for this scenario (no skip).");
    });

    // --no-build: built in this configuration by this project's build-order references. Without a filter the project's
    // own VSTestTestCaseFilter applies, as in the plain gate; a non-category filter is ANDed with it.
    private static Task<ProcessRun> RunGateProjectAsync(string project, string results, string? filter)
    {
        var args = new List<string>
        {
            "test", RepoPath($"{BindingsDirectory}/{project}/{project}.csproj"), "--configuration", BuildConfiguration, "--no-build",
            "--logger", $"trx;LogFileName={project}.trx", "--results-directory", results, "-nodeReuse:false",
        };
        if (filter is not null)
        {
            args.AddRange(["--filter", filter]);
        }

        // Replaces an outer gate's journal, so the nested run never writes into it.
        return RunDotnetAsync(args, new Dictionary<string, string> { [JournalVariable] = Path.Combine(results, "acceptance-executed.jsonl") });
    }

    private static Task<ProcessRun> RunDotnetAsync(IEnumerable<string> args, Dictionary<string, string>? environment)
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        var info = NewStartInfo(!string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet", RepoRoot);
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var name in info.Environment.Keys.Where(k =>
                     k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || k.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     k.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        foreach (var (key, value) in environment ?? [])
        {
            info.Environment[key] = value;
        }

        return RunAsync(info);
    }

    private static Task<ProcessRun> RunPwshAsync(IEnumerable<string> args, string workingDirectory, Dictionary<string, string>? environment)
    {
        var info = NewStartInfo("pwsh", workingDirectory);
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive" }.Concat(args))
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var (key, value) in environment ?? [])
        {
            info.Environment[key] = value;
        }

        return RunAsync(info);
    }

    private static ProcessStartInfo NewStartInfo(string fileName, string workingDirectory)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // The checkout's own git environment (a hook or worktree) must never leak into the synthetic repositories.
        foreach (var name in info.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        return info;
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}".TrimEnd();
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException($"{info.FileName} did not start.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"'{info.FileName}' could not be started; it must be on PATH for this scenario (no skip).", exception);
        }

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(ProcessTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"{command} did not finish within {ProcessTimeout}.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    private string NewDirectory()
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        return fixture.Path;
    }

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}.\nstdout:\n{this.Stdout}\nstderr:\n{this.Stderr}";
    }

    private sealed record FinalizeRun(
        ProcessRun Process,
        string BodyBefore,
        List<string[]> GhCalls,
        List<string[]> GitCalls,
        List<string[]> SuiterunCalls,
        List<string> Edits)
    {
        public int ExitCode => this.Process.ExitCode;

        public string Output => this.Process.Stdout + this.Process.Stderr;

        public string Describe() =>
            $"{this.Process.Describe()}\ngh calls:\n{string.Join('\n', this.GhCalls.Select(c => string.Join(' ', c)))}";
    }

    private sealed record PesterSummary(string Version, int Passed, int Failed, int Skipped, List<string> Tests, ProcessRun Run);
}
