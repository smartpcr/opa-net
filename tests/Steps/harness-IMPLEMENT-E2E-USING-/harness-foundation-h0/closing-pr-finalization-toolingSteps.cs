// -----------------------------------------------------------------------
// <copyright file="closing-pr-finalization-toolingSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:IMPLEMENT-E2E-USING-" is not a legal C# identifier (':' and '-'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>closing-pr-finalization-tooling.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Harness Foundation H0", Stage 1.9 Closing PR Finalization Tooling). The committed
/// <c>scripts/finalize-closing-pr.ps1</c> runs under <c>pwsh</c> as a child process whose <c>PATH</c> starts with a
/// <see cref="TempDirFixture"/> of <c>gh</c>, <c>git</c> and <c>suiterun</c> PowerShell shims: they log argv and
/// replay canned PR JSON, run JSON, artifacts and stages.yaml (service:local-fs; no network, no GitHub login). The
/// -FixClosedIn scenario uses a real git repository and bare origin in the same fixture, with a git shim that logs argv
/// and forwards to the real git. The matching committed Pester test then runs as well. Nothing is skipped: a missing
/// <c>pwsh</c>, <c>git</c> or Pester 5 fails.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class ClosingPrFinalizationToolingSteps
{
    private const string FeatureTitle = "harness_foundation_h0_closing_pr_finalization_tooling";
    private const string Script = "scripts/finalize-closing-pr.ps1";
    private const string StagesPath = "tests/bdd/stages.yaml";
    private const string GateBegin = "<!-- gate-evidence:begin -->";
    private const string GateEnd = "<!-- gate-evidence:end -->";
    private const string NoteBegin = "<!-- budget-overrun-note:begin -->";
    private const string NoteEnd = "<!-- budget-overrun-note:end -->";
    private const string RunUrl = "https://github.com/smartpcr/opa-net/actions/runs/1001";
    private const string StateVariable = "FINALIZE_SHIM_STATE";
    private const string RealGitVariable = "FINALIZE_REAL_GIT";
    private const string DefaultBody = "## Evidence\n\nstage: stage-h0\nclosedIn: pr-97\n\n" + GateBegin + "pending-ci" + GateEnd + "\n\nTrailing text.\n";
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(10);
    private static readonly UTF8Encoding Utf8 = new(false);

    // The four gate legs in the order the script writes them, with the job number of each leg's canned job URL.
    private static readonly (string Os, string Configuration)[] GateLegs =
    [
        ("ubuntu-latest", "Debug"), ("ubuntu-latest", "Release"), ("windows-latest", "Debug"), ("windows-latest", "Release"),
    ];

    // gh: logs argv as one JSON line to gh.log; replays pr.json, run-list.json, run-view.json and artifacts/<name>/.
    // `pr edit` and `pr comment` store the body file under edits/ or comments/ and update pr.json, so a second run
    // reads what the first one wrote. Anything else exits 9.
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
        function Save-Into([string] $Folder) {
            $directory = Join-Path $state $Folder
            [void] (New-Item -ItemType Directory -Path $directory -Force)
            $text = [System.IO.File]::ReadAllText((Get-Option '--body-file'), $utf8)
            $count = @(Get-ChildItem -LiteralPath $directory -File).Count + 1
            [System.IO.File]::WriteAllText((Join-Path $directory "$count.md"), $text, $utf8)
            return $text
        }

        switch ("$($argv[0]) $($argv[1])") {
            'pr view' { [System.IO.File]::ReadAllText($prPath, $utf8); exit 0 }
            'pr edit' {
                $pr = [System.IO.File]::ReadAllText($prPath, $utf8) | ConvertFrom-Json -AsHashtable
                $pr.body = Save-Into 'edits'
                [System.IO.File]::WriteAllText($prPath, ($pr | ConvertTo-Json -Depth 10), $utf8)
                exit 0
            }
            'pr comment' {
                $pr = [System.IO.File]::ReadAllText($prPath, $utf8) | ConvertFrom-Json -AsHashtable
                $pr.comments = @($pr.comments) + @(@{ body = (Save-Into 'comments') })
                [System.IO.File]::WriteAllText($prPath, ($pr | ConvertTo-Json -Depth 10), $utf8)
                exit 0
            }
            'run list' { [System.IO.File]::ReadAllText((Join-Path $state 'run-list.json'), $utf8); exit 0 }
            'run view' { [System.IO.File]::ReadAllText((Join-Path $state 'run-view.json'), $utf8); exit 0 }
            'run download' {
                # As gh does: several --name values download into <dir>/<name>, one into <dir>; no matching name fails.
                $names = @(for ($i = 0; $i -lt $argv.Count - 1; $i++) { if ($argv[$i] -ceq '--name') { $argv[$i + 1] } })
                $found = @($names | Where-Object { Test-Path -LiteralPath (Join-Path $state "artifacts/$_") })
                if ($found.Count -eq 0) { [Console]::Error.WriteLine("no artifact $($names -join ', ')"); exit 1 }
                foreach ($name in $found) {
                    $destination = if ($names.Count -gt 1) { Join-Path (Get-Option '--dir') $name } else { Get-Option '--dir' }
                    [void] (New-Item -ItemType Directory -Path $destination -Force)
                    Copy-Item -Path (Join-Path $state "artifacts/$name/*") -Destination $destination -Recurse
                }
                exit 0
            }
        }

        exit 9
        """;

    // git (canned): logs argv to git.log; `git merge-base` prints merge-base.txt (exit 1 when absent);
    // `git show <rev>:<path>` replays git-show/<rev with / as _>.yaml.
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

    // git (logging): logs argv to git.log, then forwards to the real git named by FINALIZE_REAL_GIT.
    private const string LoggingGitShim = """
        Set-StrictMode -Off
        $argv = @($args | ForEach-Object { "$_" })
        Add-Content -LiteralPath (Join-Path $env:FINALIZE_SHIM_STATE 'git.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
        & $env:FINALIZE_REAL_GIT @argv
        exit $LASTEXITCODE
        """;

    // suiterun: logs argv to suiterun.log and exits 0.
    private const string SuiterunShim = """
        Set-StrictMode -Off
        Add-Content -LiteralPath (Join-Path $env:FINALIZE_SHIM_STATE 'suiterun.log') -Value (ConvertTo-Json -Compress -InputObject @($args | ForEach-Object { "$_" }))
        exit 0
        """;

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<FinalizeRun> runs = [];
    private readonly Dictionary<string, string> conclusions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> manifestShas = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> durations = new(StringComparer.Ordinal);

    private string? state;
    private string? work;
    private string? origin;
    private string? stagesBefore;
    private string? headBefore;
    private string? note;
    private string runHeadSha = string.Empty;
    private string runStatus = "completed";
    private string runEvent = "pull_request";
    private string runConclusion = "success";
    private PesterSummary? pester;
    private string? pesterTest;

    public ClosingPrFinalizationToolingSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private string State => this.state ?? throw new InvalidOperationException("No shim directory was created.");

    private FinalizeRun LastRun => this.runs.Count > 0 ? this.runs[^1] : throw new InvalidOperationException("The script has not run.");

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

    // ---------------- shim directory ----------------
    [Given("a fresh finalize-closing-pr shim directory with {string}, {string} and {string} shims first on PATH")]
    public void GivenAShimDirectory(string gh, string git, string suiterun)
    {
        new[] { gh, git, suiterun }.Should().Equal("gh", "git", "suiterun");
        this.CreateShims(CannedGitShim);
    }

    [Given("a fresh finalize-closing-pr shim directory with {string} and {string} shims and a logging {string} shim over the real git first on PATH")]
    public void GivenAShimDirectoryWithRealGit(string gh, string suiterun, string git)
    {
        new[] { gh, suiterun, git }.Should().Equal("gh", "suiterun", "git");
        this.CreateShims(LoggingGitShim);
    }

    // ---------------- PR and stages.yaml ----------------
    [Given("the shimmed {string} returns an {string} PR on head {string} of branch {string} into {string}")]
    public void GivenThePr(string command, string prState, string head, string branch, string baseRef)
    {
        command.Should().Be("gh pr view 97");
        this.WritePr(prState, head, branch, baseRef, DefaultBody, mergeCommit: null);
    }

    [Given("the shimmed {string} returns a stages.yaml where {string} is {string} with closedIn {string} at {string}")]
    public void GivenGitShowReturns(string command, string stage, string status, string closedIn, string revision)
    {
        command.Should().Be("git show");
        stage.Should().Be("stage-h0");
        this.WriteText($"git-show/{revision.Replace('/', '_')}.yaml", StagesYaml(status, closedIn));
    }

    [Given("the shimmed {string} prints the merge base {string}")]
    public void GivenGitMergeBasePrints(string command, string mergeBase)
    {
        command.Should().Be("git merge-base origin/main hhh111");
        this.WriteText("merge-base.txt", mergeBase);
    }

    // The PR closes the stage: it is open at the merge base (mmm000) and closed at head.
    [Given("an {string} PR {int} on head {string} whose stages.yaml closes {string} with closedIn {string}")]
    public void GivenAClosingPr(string prState, int number, string head, string stage, string closedIn)
    {
        number.Should().Be(97);
        stage.Should().Be("stage-h0");
        this.WritePr(prState, head, "ws/stage-h0", "main", DefaultBody, mergeCommit: null);
        this.WriteText("merge-base.txt", "mmm000");
        this.WriteText("git-show/mmm000.yaml", StagesYaml("open", "null"));
        this.WriteText($"git-show/{head}.yaml", StagesYaml("closed", closedIn));
    }

    [Given("the PR body has no {string} markers")]
    public void GivenTheBodyHasNoMarkers(string marker)
    {
        this.ReadPrBody().Should().NotContain(marker);
    }

    [Given("the PR body adds, outside the gate-evidence markers, the reviewed note:")]
    public void GivenTheBodyAddsANote(string text)
    {
        this.note = Normalize(text);
        this.note.Should().StartWith(NoteBegin).And.EndWith(NoteEnd);
        var body = DefaultBody.Replace(GateEnd + "\n", GateEnd + "\n\n" + this.note + "\n", StringComparison.Ordinal);
        body.Should().NotBe(DefaultBody);
        this.SetPrBody(body);
    }

    [When("the PR body instead places the reviewed note markers inside the gate-evidence block")]
    public void WhenTheNoteMovesInside()
    {
        this.note.Should().NotBeNull();
        var body = DefaultBody.Replace(GateBegin + "pending-ci" + GateEnd, GateBegin + "pending-ci\n" + this.note + "\n" + GateEnd, StringComparison.Ordinal);
        body.Should().NotBe(DefaultBody);
        this.SetPrBody(body);
    }

    [Given("the shimmed {string} returns a {string} PR with mergeCommit {string}")]
    [When("the shimmed {string} instead returns an {string} PR with mergeCommit {string} and no comment")]
    [When("the shimmed {string} instead returns a {string} PR with mergeCommit {string} and no comment")]
    public void GivenAMergedPr(string command, string prState, string mergeCommit)
    {
        command.Should().Be("gh pr view 97");
        this.WritePr(prState, "hhh111", "ws/stage-h0", "main", DefaultBody, mergeCommit);
    }

    // ---------------- git repository (-FixClosedIn) ----------------
    [Given("a git repository with a bare origin whose {string} holds a stages.yaml where {string} is {string} with closedIn {string}")]
    public async Task GivenAGitRepository(string baseBranch, string stage, string status, string closedIn)
    {
        stage.Should().Be("stage-h0");
        this.origin = Path.Combine(this.State, "origin.git");
        this.work = Path.Combine(this.State, "work");
        var hooks = Directory.CreateDirectory(Path.Combine(this.State, "no-hooks")).FullName;
        await this.GitAsync(this.State, "init", "--quiet", "--bare", "-b", baseBranch, this.origin);
        await this.GitAsync(this.State, "init", "--quiet", "-b", baseBranch, this.work);
        foreach (var (key, value) in new[]
                 {
                     ("user.name", "finalize-e2e"), ("user.email", "finalize-e2e@example.invalid"), ("core.autocrlf", "false"),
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

    [Given("its branch {string} commits and pushes a stages.yaml where {string} is {string} with closedIn {string} while {string} stays {string} with closedIn {string}")]
    public async Task GivenTheBranchCloses(string branch, string stage, string status, string closedIn, string other, string otherStatus, string otherClosedIn)
    {
        (stage, other).Should().Be(("stage-h0", "stage-h1"));
        this.work.Should().NotBeNull();
        await this.GitAsync(this.work!, "checkout", "--quiet", "-b", branch);
        this.WriteStages(StagesYaml(status, closedIn, otherStatus, otherClosedIn));
        await this.GitAsync(this.work!, "commit", "--quiet", "-am", $"close {stage}");
        await this.GitAsync(this.work!, "push", "--quiet", "origin", branch);
        this.headBefore = (await this.GitAsync(this.work!, "rev-parse", "HEAD")).Trim();
        this.stagesBefore = File.ReadAllText(this.StagesFile, Utf8);
    }

    [Given("the shimmed {string} returns an {string} PR on that branch's head into {string} with the body:")]
    public async Task GivenThePrOnTheBranch(string command, string prState, string baseRef, string body)
    {
        command.Should().Be("gh pr view 97");
        this.headBefore.Should().NotBeNull();
        var branch = (await this.GitAsync(this.work!, "rev-parse", "--abbrev-ref", "HEAD")).Trim();
        this.WritePr(prState, this.headBefore!, branch, baseRef, Normalize(body) + "\n", mergeCommit: null);
    }

    // ---------------- run metadata and artifacts ----------------
    [Given("the shimmed run metadata has a completed pull_request run on {string} whose four {string} jobs concluded {string}")]
    public void GivenAPullRequestRun(string head, string job, string conclusion)
    {
        job.Should().Be("build-and-test");
        this.runHeadSha = head;
        this.runEvent = "pull_request";
        foreach (var (os, configuration) in GateLegs)
        {
            this.conclusions[$"{os} {configuration}"] = conclusion;
        }

        this.WriteRun();
    }

    [Given("the shimmed run metadata has a completed push run on {string} that concluded {string}")]
    public void GivenAPushRun(string mergeCommit, string conclusion)
    {
        this.runHeadSha = mergeCommit;
        this.runEvent = "push";
        this.runConclusion = conclusion;
        this.WriteRun();
    }

    // `gh run rerun --failed` keeps databaseId 1001 and its URL; only the conclusion changes.
    [When("the shimmed push run on {string} instead concludes {string} at the same run URL")]
    public void WhenThePushRunConcludes(string mergeCommit, string conclusion)
    {
        this.runHeadSha = mergeCommit;
        this.runEvent = "push";
        this.runStatus = "completed";
        this.runConclusion = conclusion;
        this.WriteRun();
    }

    [Given("the shimmed artifacts carry manifests with headSha {string} and acceptance TRX Times apart by:")]
    public void GivenArtifacts(string head, DataTable table)
    {
        table.Rows.Select(r => (r["os"], r["configuration"])).Should().Equal(GateLegs);
        foreach (var row in table.Rows)
        {
            var leg = $"{row["os"]} {row["configuration"]}";
            this.manifestShas[leg] = head;
            this.durations[leg] = int.Parse(row["seconds"], NumberStyles.None, CultureInfo.InvariantCulture);
        }

        this.WriteArtifacts();
    }

    [Given("the shimmed artifacts carry manifests with headSha {string} and acceptance TRX Times {int} to {int} seconds apart")]
    public void GivenDefaultArtifacts(string head, int first, int last)
    {
        (first, last).Should().Be((240, 420));
        for (var i = 0; i < GateLegs.Length; i++)
        {
            var leg = $"{GateLegs[i].Os} {GateLegs[i].Configuration}";
            this.manifestShas[leg] = head;
            this.durations[leg] = first + (i * 60);
        }

        this.WriteArtifacts();
    }

    [Given("the gate fault {string}")]
    public void GivenTheGateFault(string fault)
    {
        switch (fault)
        {
            case "the windows-latest Release build-and-test job concluded failure":
                this.conclusions["windows-latest Release"] = "failure";
                this.WriteRun();
                break;
            case "the ubuntu-latest Debug manifest carries headSha mmm000":
                this.manifestShas["ubuntu-latest Debug"] = "mmm000";
                this.WriteArtifacts();
                break;
            case "the pull_request run is still in_progress":
                this.runStatus = "in_progress";
                this.WriteRun();
                break;
            default:
                throw new ArgumentException($"Unknown gate fault '{fault}'.", nameof(fault));
        }
    }

    // ---------------- running the script ----------------
    [When("finalize-closing-pr.ps1 runs with {string}")]
    [When("finalize-closing-pr.ps1 runs again with {string}")]
    public Task WhenTheScriptRuns(string arguments) => this.RunFinalizeAsync(arguments, this.State);

    [When("finalize-closing-pr.ps1 runs in the git repository with {string}")]
    public Task WhenTheScriptRunsInTheRepository(string arguments)
    {
        this.work.Should().NotBeNull();
        return this.RunFinalizeAsync(arguments, this.work!);
    }

    [Then("the run exits {int}")]
    public void ThenTheRunExits(int exitCode)
    {
        this.LastRun.ExitCode.Should().Be(exitCode, this.LastRun.Describe());
    }

    [Then("both runs exit {int}")]
    public void ThenBothRunsExit(int exitCode)
    {
        this.runs.Should().HaveCount(2);
        foreach (var run in this.runs)
        {
            run.ExitCode.Should().Be(exitCode, run.Describe());
        }
    }

    [Then("both runs exit {int} and each passed {int} body to {string}")]
    public void ThenBothRunsExitAndEdit(int exitCode, int bodies, string command)
    {
        command.Should().Be("gh pr edit");
        this.ThenBothRunsExit(exitCode);
        foreach (var run in this.runs)
        {
            run.Edits.Should().HaveCount(bodies, run.Describe());
            run.GhCalls.Count(c => Verb(c) == "pr edit").Should().Be(bodies, run.Describe());
        }
    }

    [Then("the run's output names each of {string}")]
    public void ThenTheOutputNames(string names)
    {
        foreach (var name in names.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            this.LastRun.Stdout.Should().Contain(name, this.LastRun.Describe());
        }
    }

    [Then("the run's gh log has no {string} call")]
    public void ThenTheGhLogHasNo(string command)
    {
        this.LastRun.GhCalls.Should().NotBeEmpty("the script reads the PR through gh first.\n{0}", this.LastRun.Describe());
        this.LastRun.GhCalls.Select(Verb).Should().NotContain(command, this.LastRun.Describe());
        if (command == "pr edit")
        {
            this.LastRun.Edits.Should().BeEmpty(this.LastRun.Describe());
        }
    }

    [Then("the run's git log shows {string} of {string} and {string}")]
    public void ThenTheGitLogShows(string verb, string first, string second)
    {
        this.LastRun.GitCalls.Where(c => c.Length > 1 && c[0] == verb).Select(c => c[1])
            .Should().Equal([first, second], this.LastRun.Describe());
    }

    [Then("the run passed {int} body to {string}")]
    public void ThenTheRunPassedBodies(int bodies, string command)
    {
        command.Should().Be("gh pr edit");
        this.LastRun.Edits.Should().HaveCount(bodies, this.LastRun.Describe());
        this.LastRun.GhCalls.Count(c => Verb(c) == "pr edit").Should().Be(bodies, this.LastRun.Describe());
    }

    // ---------------- -FixClosedIn ----------------
    [Then("stages.yaml differs from before only in the {string} {string} line, which now reads {string}")]
    public void ThenStagesDifferOnlyIn(string stage, string key, string value)
    {
        this.stagesBefore.Should().NotBeNull();
        var before = this.stagesBefore!.Split('\n');
        var after = File.ReadAllText(this.StagesFile, Utf8).Split('\n');
        after.Should().HaveCount(before.Length, "only one line changes");
        var changed = Enumerable.Range(0, before.Length).Where(i => !string.Equals(before[i], after[i], StringComparison.Ordinal)).ToList();
        changed.Should().ContainSingle("exactly one line of {0} changes.\n{1}", StagesPath, this.LastRun.Describe());
        var line = changed[0];
        before[line].TrimStart().Should().StartWith(key);
        after[line].Should().Be(Regex.Replace(before[line], @"(?<=closedIn:\s*)\S+", value), "only the value of the {0} line changes", key);
        before.Take(line).Last(l => l.TrimStart().StartsWith("- id:", StringComparison.Ordinal)).Trim()
            .Should().Be($"- id: {stage}", "the changed line belongs to {0}", stage);
    }

    [Then("{string} still reads closedIn {string}")]
    public void ThenTheOtherStageStillReads(string stage, string closedIn)
    {
        var lines = File.ReadAllText(this.StagesFile, Utf8).Split('\n');
        var start = Array.FindIndex(lines, l => l.Trim() == $"- id: {stage}");
        start.Should().BeGreaterThanOrEqualTo(0);
        var block = lines.Skip(start + 1).TakeWhile(l => !l.TrimStart().StartsWith("- id:", StringComparison.Ordinal));
        block.Select(l => l.Trim()).Should().Contain($"closedIn: {closedIn}");
    }

    [Then("the run passed {int} body to {string}, reading {string} and never {string}")]
    public void ThenTheRunPassedACorrectedBody(int bodies, string command, string reads, string never)
    {
        this.ThenTheRunPassedBodies(bodies, command);
        foreach (var body in this.LastRun.Edits.Select(Utf8.GetString))
        {
            body.Should().Contain(reads).And.NotContain(never);
        }
    }

    [Then("the run's suiterun log shows exactly {string}")]
    public void ThenTheSuiterunLogShows(string call)
    {
        this.LastRun.SuiterunCalls.Select(c => string.Join(' ', c)).Should().Equal([call], this.LastRun.Describe());
    }

    [Then("the run's git log shows a {string} call and then a {string} call")]
    public void ThenTheGitLogShowsCommitThenPush(string first, string second)
    {
        var verbs = this.LastRun.GitCalls.Select(GitVerb).ToList();
        var commit = verbs.IndexOf(first);
        var push = verbs.IndexOf(second);
        commit.Should().BeGreaterThanOrEqualTo(0, "git log: {0}", string.Join(" | ", verbs));
        push.Should().BeGreaterThan(commit, "git log: {0}", string.Join(" | ", verbs));
        verbs.Count(v => v == first).Should().Be(1);
        verbs.Count(v => v == second).Should().Be(1);
        this.LastRun.GitCalls[push].Should().Contain("origin");
    }

    [Then("the repository's last commit is {string}, is pushed to origin's {string} and leaves a clean checkout")]
    public async Task ThenTheLastCommitIsPushed(string subject, string branch)
    {
        (await this.GitAsync(this.work!, "log", "-1", "--format=%s")).Trim().Should().Be(subject);
        var head = (await this.GitAsync(this.work!, "rev-parse", "HEAD")).Trim();
        head.Should().NotBe(this.headBefore, "the fix is a new commit");
        (await this.GitAsync(this.work!, "rev-parse", "HEAD~1")).Trim().Should().Be(this.headBefore, "the fix sits on the PR head");
        (await this.GitAsync(this.State, "--git-dir", this.origin!, "rev-parse", $"refs/heads/{branch}")).Trim().Should().Be(head);
        (await this.GitAsync(this.work!, "status", "--porcelain")).Trim().Should().BeEmpty();
        (await this.GitAsync(this.work!, "diff", "--name-only", "HEAD~1", "HEAD")).Trim().Should().Be(StagesPath);
    }

    // ---------------- gate evidence ----------------
    [Then("the gate-evidence block of that body reads {string}")]
    public void ThenTheBlockReads(string line)
    {
        BlockLines(this.LastEdit()).Should().Contain(line);
    }

    [Then("the gate-evidence block lists {int} gateRuns URLs and {int} gateDurations entries, in this order:")]
    public void ThenTheBlockLists(int runCount, int durationCount, DataTable table)
    {
        var rows = table.Rows.Select(r => (Os: r["os"], Configuration: r["configuration"], Seconds: r["seconds"])).ToList();
        rows.Should().HaveCount(runCount).And.HaveCount(durationCount);
        var expected = new List<string> { $"headSha: {this.runHeadSha}", "gateRuns[]:" };
        expected.AddRange(rows.Select(r => $"  - {{ os: {r.Os}, configuration: {r.Configuration}, url: {RunUrl}/job/{JobNumber(r.Os, r.Configuration)} }}"));
        expected.Add("gateDurations[]:");
        expected.AddRange(rows.Select(r => $"  - {{ os: {r.Os}, configuration: {r.Configuration}, seconds: {r.Seconds} }}"));

        // Stage 5.7 (D-28 (4)): the four green e2e legs the fixture run carries, in the same leg order.
        expected.Add("e2eRuns[]:");
        expected.AddRange(rows.Select(r => $"  - {{ os: {r.Os}, configuration: {r.Configuration}, url: {RunUrl}/job/{E2EJobNumber(r.Os, r.Configuration)}, total: 351, passed: 348, failed: 0 }}"));
        BlockLines(this.LastEdit()).Should().Equal(expected, "the generated block.\n{0}", this.LastRun.Describe());
    }

    [Then("the gate-evidence block has no {string} line")]
    public void ThenTheBlockHasNo(string key)
    {
        BlockLines(this.LastEdit()).Should().NotContain(l => l.StartsWith(key, StringComparison.Ordinal));
    }

    [Then("the body outside the gate-evidence block is unchanged")]
    public void ThenTheOutsideIsUnchanged()
    {
        var input = this.LastRun.BodyBefore;
        var written = this.LastEdit();
        Outside(written).Should().Be(Outside(input));
    }

    [Then("the second run read the body written by the first through the gh shim")]
    public void ThenTheSecondRunReadTheFirstBody()
    {
        this.runs.Should().HaveCount(2);
        this.runs[0].Edits.Should().ContainSingle();
        this.runs[1].BodyBefore.Should().Be(Utf8.GetString(this.runs[0].Edits[0]));
        this.runs[1].GhCalls.Select(Verb).Should().StartWith("pr view");
    }

    [Then("the body passed to {string} by the second run is byte-identical to the first")]
    public void ThenTheBodiesAreIdentical(string command)
    {
        command.Should().Be("gh pr edit");
        this.runs.Should().HaveCount(2);
        this.runs[0].Edits.Should().ContainSingle();
        this.runs[1].Edits.Should().ContainSingle();
        this.runs[1].Edits[0].Should().Equal(this.runs[0].Edits[0]);
    }

    [Then("the gate-evidence block of each body contains {string}")]
    public void ThenEachBlockContains(string line)
    {
        var bodies = this.AllEdits();
        bodies.Should().NotBeEmpty();
        foreach (var body in bodies)
        {
            BlockLines(body).Should().Contain(line);
            BlockLines(body).Count(l => l.StartsWith("budgetOverrun:", StringComparison.Ordinal)).Should().Be(1);
        }
    }

    [Then("the gate-evidence block of no body contains {string}")]
    public void ThenNoBlockContains(string text)
    {
        foreach (var body in this.AllEdits())
        {
            Block(body).Should().NotContain(text);
        }
    }

    [Then("the reviewed note in each body is byte-identical to the input")]
    public void ThenTheNoteIsUnchanged()
    {
        this.note.Should().NotBeNull();
        var bodies = this.AllEdits();
        bodies.Should().NotBeEmpty();
        foreach (var body in bodies)
        {
            var start = body.IndexOf(NoteBegin, StringComparison.Ordinal);
            var end = body.IndexOf(NoteEnd, StringComparison.Ordinal);
            start.Should().BeGreaterThan(body.IndexOf(GateEnd, StringComparison.Ordinal), "the note stays outside the block");
            Utf8.GetBytes(body[start..(end + NoteEnd.Length)]).Should().Equal(Utf8.GetBytes(this.note!));
            Outside(body).Should().Be(Outside(this.runs[0].BodyBefore));
        }
    }

    // ---------------- PostMerge ----------------
    [Then("the first run posted {int} comment containing {string}, {string} and the run URL")]
    public void ThenTheFirstRunPosted(int count, string marker, string mergeCommit)
    {
        var first = this.runs[0];
        first.Comments.Should().HaveCount(count, first.Describe());
        first.GhCalls.Count(c => Verb(c) == "pr comment").Should().Be(count);
        var comment = first.Comments[0];
        comment.Should().StartWith(marker).And.Contain(mergeCommit).And.Contain($"mainGateRun: {RunUrl}").And.Contain("conclusion: success");
    }

    [Then("the second run posted no comment")]
    public void ThenTheSecondRunPostedNone()
    {
        this.runs.Should().HaveCountGreaterThanOrEqualTo(2);
        this.AssertNoComment(this.runs[1]);
        this.runs[1].GhCalls.Select(Verb).Should().Contain("run view", "the rerun checked the main run again");
    }

    [Then("the run posted no comment")]
    public void ThenTheRunPostedNone()
    {
        this.AssertNoComment(this.LastRun);
    }

    [Then("the run posted {int} comment containing {string}, {string}, the run URL and {string}")]
    public void ThenTheRunPosted(int count, string marker, string mergeCommit, string conclusion)
    {
        var run = this.LastRun;
        run.Comments.Should().HaveCount(count, run.Describe());
        run.GhCalls.Count(c => Verb(c) == "pr comment").Should().Be(count, run.Describe());
        foreach (var comment in run.Comments)
        {
            Normalize(comment).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Should().Equal([marker, mergeCommit, $"mainGateRun: {RunUrl}", conclusion], run.Describe());
        }
    }

    [Then("the PR carries {int} {string} comments whose conclusion lines read {string}")]
    public void ThenThePrCarriesComments(int count, string marker, string conclusions)
    {
        var pr = JsonNode.Parse(File.ReadAllText(Path.Combine(this.State, "pr.json"), Utf8))!;
        var comments = (pr["comments"] as JsonArray ?? new JsonArray())
            .Select(c => Normalize((string?)c?["body"] ?? string.Empty))
            .Where(b => b.StartsWith(marker, StringComparison.Ordinal))
            .ToList();
        comments.Should().HaveCount(count);
        comments.Select(b => b.Split('\n').Single(l => l.StartsWith("conclusion:", StringComparison.Ordinal)))
            .Should().Equal(conclusions.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    // ---------------- committed Pester test ----------------
    [When("the committed Pester test {string} of {string} runs")]
    public async Task WhenThePesterTestRuns(string testName, string testFile)
    {
        var path = RepoPath(testFile);
        File.Exists(path).Should().BeTrue("{0} is committed", testFile);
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
                notRun  = $result.NotRunCount
                tests   = @($result.Tests | ForEach-Object { "$($_.Path -join '.')=$($_.Result)" })
            } | ConvertTo-Json -Compress
            """);

        this.pesterTest = testName;
        var pattern = "*." + Regex.Replace(testName, @"[\[\]\*\?`]", m => "`" + m.Value);
        var info = NewStartInfo("pwsh", RepoRoot);
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", runner, "-Path", path, "-FullName", pattern })
        {
            info.ArgumentList.Add(arg);
        }

        var run = await RunAsync(info);
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}");
        var summary = ParseLastJsonObject(run.Stdout);
        summary.Should().NotBeNull("the Pester runner prints a summary; Pester 5 must be installed for pwsh.\n{0}", run.Describe());
        this.pester = new PesterSummary(
            (string)summary!["version"]!,
            (int)summary["passed"]!,
            (int)summary["failed"]!,
            (int)summary["skipped"]!,
            summary["tests"] is JsonArray tests ? tests.Select(t => (string)t!).ToList() : [(string)summary["tests"]!],
            run);
        this.output.WriteLine($"Pester {this.pester.Version}: {string.Join(", ", this.pester.Tests.Where(t => !t.EndsWith("=NotRun", StringComparison.Ordinal)))}");
    }

    // The FullName filter leaves every other test of the file NotRun; only the named test may run, and it must pass.
    // Tests are reported by their unexpanded Path, since Pester expands "<n>" in ExpandedPath.
    [Then("Pester {int} reports that test Passed as the only selected test, with {int} failed or skipped")]
    public void ThenPesterReports(int major, int failedOrSkipped)
    {
        this.pester.Should().NotBeNull();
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
    private static string StagesYaml(string h0Status, string h0ClosedIn, string h1Status = "open", string h1ClosedIn = "null") => $"""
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

        """.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static int JobNumber(string os, string configuration) => Array.IndexOf(GateLegs, (os, configuration)) + 1;

    private static int E2EJobNumber(string os, string configuration) => JobNumber(os, configuration) + 10;

    private static string Verb(string[] call) => call.Length >= 2 ? $"{call[0]} {call[1]}" : string.Join(' ', call);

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

    private static string Block(string body)
    {
        var start = body.IndexOf(GateBegin, StringComparison.Ordinal);
        var end = body.IndexOf(GateEnd, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        end.Should().BeGreaterThan(start);
        return body[(start + GateBegin.Length)..end];
    }

    private static List<string> BlockLines(string body) =>
        Normalize(Block(body)).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string Outside(string? body)
    {
        body.Should().NotBeNull();
        var start = body!.IndexOf(GateBegin, StringComparison.Ordinal) + GateBegin.Length;
        var end = body.IndexOf(GateEnd, StringComparison.Ordinal);
        return body[..start] + body[end..];
    }

    private static List<string[]> ReadCalls(string log, int skip) =>
        File.Exists(log)
            ? File.ReadAllLines(log, Utf8).Skip(skip).Select(line => JsonSerializer.Deserialize<string[]>(line) ?? []).ToList()
            : [];

    private static int LineCount(string log) => File.Exists(log) ? File.ReadAllLines(log, Utf8).Length : 0;

    private static List<string> FilesIn(string directory) =>
        Directory.Exists(directory)
            ? Directory.GetFiles(directory).OrderBy(f => int.Parse(Path.GetFileNameWithoutExtension(f), CultureInfo.InvariantCulture)).ToList()
            : [];

    private static string NewTrx(double seconds, string assembly, int total = 1, int passed = 1)
    {
        var start = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        var finish = start.AddSeconds(seconds);
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="{Guid.NewGuid()}" name="e2e" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Times creation="{start:o}" queuing="{start:o}" start="{start:o}" finish="{finish:o}" />
              <TestDefinitions><UnitTest name="t" storage="/repo/bin/release/net10.0/{assembly}" id="{Guid.NewGuid()}"><TestMethod codeBase="/repo/{assembly}" className="C" name="t" /></UnitTest></TestDefinitions>
              <ResultSummary outcome="Completed"><Counters total="{total}" executed="{passed}" passed="{passed}" failed="0" error="0" notExecuted="{total - passed}" /></ResultSummary>
            </TestRun>
            """;
    }

    private void CreateShims(string gitShim)
    {
        this.state = this.NewDirectory();
        this.WriteText("bin/gh.ps1", GhShim);
        this.WriteText("bin/git.ps1", gitShim);
        this.WriteText("bin/suiterun.ps1", SuiterunShim);
        this.output.WriteLine($"shim directory: {this.state}");
    }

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

    private void WritePr(string prState, string head, string branch, string baseRef, string body, string? mergeCommit)
    {
        this.WriteJson("pr.json", new JsonObject
        {
            ["number"] = 97,
            ["state"] = prState,
            ["headRefOid"] = head,
            ["headRefName"] = branch,
            ["baseRefName"] = baseRef,
            ["body"] = body,
            ["comments"] = new JsonArray(),
            ["mergeCommit"] = mergeCommit is null ? null : new JsonObject { ["oid"] = mergeCommit },
        });
    }

    private string ReadPrBody() =>
        (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(this.State, "pr.json"), Utf8))!["body"] ?? string.Empty;

    private void SetPrBody(string body)
    {
        var path = Path.Combine(this.State, "pr.json");
        var pr = JsonNode.Parse(File.ReadAllText(path, Utf8))!.AsObject();
        pr["body"] = body;
        this.WriteJson("pr.json", pr);
    }

    // A run 1001 of build.yml on runHeadSha (plus an older failed run 900 that must not be picked). A pull_request run
    // carries the four build-and-test jobs (conclusions per leg) and a failed playwright job that is not a gate leg.
    private void WriteRun()
    {
        var completed = this.runStatus == "completed";
        var older = new JsonObject
        {
            ["databaseId"] = 900, ["status"] = "completed", ["conclusion"] = "failure",
            ["url"] = "https://github.com/smartpcr/opa-net/actions/runs/900", ["headSha"] = this.runHeadSha,
        };
        var latest = new JsonObject
        {
            ["databaseId"] = 1001, ["status"] = this.runStatus, ["conclusion"] = completed ? this.runConclusion : string.Empty,
            ["url"] = RunUrl, ["headSha"] = this.runHeadSha,
        };
        this.WriteJson("run-list.json", new JsonArray(latest, older));

        var jobs = new JsonArray();
        if (this.runEvent == "pull_request")
        {
            foreach (var (os, configuration) in GateLegs)
            {
                jobs.Add(new JsonObject
                {
                    ["name"] = $"build-and-test ({os}, {configuration})", ["status"] = "completed",
                    ["conclusion"] = this.conclusions[$"{os} {configuration}"], ["url"] = $"{RunUrl}/job/{JobNumber(os, configuration)}",
                });
            }

            // Stage 5.7 (D-28 (4)): the four green e2e legs every green pull_request run carries.
            foreach (var (os, configuration) in GateLegs)
            {
                jobs.Add(new JsonObject
                {
                    ["name"] = $"e2e ({os}, {configuration})", ["status"] = "completed",
                    ["conclusion"] = "success", ["url"] = $"{RunUrl}/job/{E2EJobNumber(os, configuration)}",
                });
            }

            jobs.Add(new JsonObject { ["name"] = "playwright", ["status"] = "completed", ["conclusion"] = "failure", ["url"] = $"{RunUrl}/job/90" });
        }

        this.WriteJson("run-view.json", new JsonObject
        {
            ["databaseId"] = 1001, ["status"] = this.runStatus, ["conclusion"] = completed ? this.runConclusion : string.Empty,
            ["url"] = RunUrl, ["headSha"] = this.runHeadSha, ["jobs"] = jobs,
        });
    }

    // Each leg's test-results artifact: acceptance-expected.json, the acceptance TRX and an unrelated 5000-second TRX
    // that must not count as the leg's duration.
    private void WriteArtifacts()
    {
        foreach (var (os, configuration) in GateLegs)
        {
            var leg = $"{os} {configuration}";
            var directory = $"artifacts/test-results-{os}-{configuration}";
            this.WriteJson($"{directory}/acceptance-expected.json", new JsonObject
            {
                ["schema"] = "opanet-acceptance-expected/v1", ["selection"] = "gate", ["headSha"] = this.manifestShas[leg], ["ledgerCases"] = 0,
            });
            this.WriteText($"{directory}/runner_acceptance.trx", NewTrx(this.durations[leg], "opanet.acceptance.mstest.dll"));
            this.WriteText($"{directory}/runner_runtime.trx", NewTrx(5000, "opanet.runtime.tests.dll"));
            this.WriteText($"artifacts/e2e-results-{os}-{configuration}/runner_e2e.trx", NewTrx(2000, "OpaNet.E2E.Tests.dll", total: 351, passed: 348));
        }
    }

    private string LastEdit()
    {
        this.LastRun.Edits.Should().NotBeEmpty(this.LastRun.Describe());
        return Utf8.GetString(this.LastRun.Edits[^1]);
    }

    private List<string> AllEdits() => this.runs.SelectMany(r => r.Edits).Select(Utf8.GetString).ToList();

    private void AssertNoComment(FinalizeRun run)
    {
        run.Comments.Should().BeEmpty(run.Describe());
        run.GhCalls.Select(Verb).Should().NotContain("pr comment", run.Describe());
    }

    private async Task RunFinalizeAsync(string arguments, string workingDirectory)
    {
        var scriptPath = RepoPath(Script);
        File.Exists(scriptPath).Should().BeTrue("{0} is committed", Script);
        var logs = new[] { "gh", "git", "suiterun" }.ToDictionary(t => t, t => Path.Combine(this.State, $"{t}.log"));
        var skip = logs.ToDictionary(p => p.Key, p => LineCount(p.Value));
        var editsBefore = FilesIn(Path.Combine(this.State, "edits")).Count;
        var commentsBefore = FilesIn(Path.Combine(this.State, "comments")).Count;
        var bodyBefore = File.Exists(Path.Combine(this.State, "pr.json")) ? this.ReadPrBody() : null;

        var info = NewStartInfo("pwsh", workingDirectory);
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", scriptPath }
                     .Concat(arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["PATH"] = Path.Combine(this.State, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        info.Environment[StateVariable] = this.State;
        info.Environment[RealGitVariable] = RealGit.Value;
        var run = await RunAsync(info);
        var record = new FinalizeRun(
            run,
            bodyBefore,
            ReadCalls(logs["gh"], skip["gh"]),
            ReadCalls(logs["git"], skip["git"]),
            ReadCalls(logs["suiterun"], skip["suiterun"]),
            FilesIn(Path.Combine(this.State, "edits")).Skip(editsBefore).Select(File.ReadAllBytes).ToList(),
            FilesIn(Path.Combine(this.State, "comments")).Skip(commentsBefore).Select(f => File.ReadAllText(f, Utf8)).ToList());
        this.runs.Add(record);
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}");
        this.output.WriteLine(run.Stdout);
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

    // The JSON object printed last: from the last line that starts with "{".
    private static JsonNode? ParseLastJsonObject(string stdout)
    {
        var lines = Normalize(stdout).Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (!lines[i].StartsWith('{'))
            {
                continue;
            }

            try
            {
                return JsonNode.Parse(string.Join('\n', lines[i..]));
            }
            catch (JsonException)
            {
            }
        }

        return null;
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
        string? BodyBefore,
        List<string[]> GhCalls,
        List<string[]> GitCalls,
        List<string[]> SuiterunCalls,
        List<byte[]> Edits,
        List<string> Comments)
    {
        public int ExitCode => this.Process.ExitCode;

        public string Stdout => this.Process.Stdout;

        public string Describe() =>
            $"{this.Process.Describe()}\ngh calls:\n{string.Join('\n', this.GhCalls.Select(c => string.Join(' ', c)))}";
    }

    private sealed record PesterSummary(string Version, int Passed, int Failed, int Skipped, List<string> Tests, ProcessRun Run);
}
