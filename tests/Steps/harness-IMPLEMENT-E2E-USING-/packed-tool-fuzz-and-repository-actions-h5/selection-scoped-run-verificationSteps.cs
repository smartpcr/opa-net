// -----------------------------------------------------------------------
// <copyright file="selection-scoped-run-verificationSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>selection-scoped-run-verification.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Packed Tool Fuzz and Repository Actions H5", Stage 6.7 Selection Scoped Run Verification). The committed
/// <c>scripts/verify-acceptance-run.ps1</c> and <c>scripts/run-acceptance-selection.ps1</c> run under <c>pwsh</c> as
/// child processes over files in a <see cref="TempDirFixture"/>; the wrapper runs against a scratch repository root with
/// a logging <c>dotnet</c> shim first on the child's PATH; the built <c>suiterun.dll</c> of this configuration writes the
/// off-gate and gate manifests over the read-only checkout. GITHUB_* variables are set or removed on each child's environment
/// only. Nothing is skipped: a missing <c>pwsh</c> or build output fails.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class SelectionScopedRunVerificationSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_selection_scoped_run_verification";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string ManifestSchema = "opanet-acceptance-expected/v1";
    private const string ExpectedFile = "acceptance-expected.json";
    private const string JournalFile = "acceptance-executed.jsonl";
    private const string TrxFile = "acceptance.trx";
    private const string AcceptanceDll = "OpaNet.Acceptance.MsTest.dll";
    private const string GeneratedNamespace = "OpaNet.Acceptance.Suites";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string ShimLogVariable = "DOTNET_SHIM_LOG";
    private const string ShimSha = "sss000";
    private const string TestMethodAttribute = "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute";
    private const string TestCategoryAttribute = "Microsoft.VisualStudio.TestTools.UnitTesting.TestCategoryAttribute";
    private static readonly string[] GitHubVariables = ["GITHUB_EVENT_NAME", "GITHUB_EVENT_PATH", "GITHUB_SHA"];
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(5);

    // The shim body: logs argv, OPANET_ACCEPTANCE_JOURNAL and whether the stale journal line is still on disk; writes an
    // empty manifest (headSha GITHUB_SHA) for `run ... expected` and a zero-test TRX of an unmatched filter for `test`.
    private const string ShimBody = """
        $ErrorActionPreference = 'Stop'
        $argv = @($args | ForEach-Object { "$_" })
        $stale = Join-Path (Get-Location).Path 'TestResults/off-gate/acceptance-executed.jsonl'
        $entry = [ordered]@{
            argv         = $argv
            journal      = $env:OPANET_ACCEPTANCE_JOURNAL
            staleJournal = (Test-Path -LiteralPath $stale) -and ((Get-Content -LiteralPath $stale -Raw) -match 'stale')
        }
        Add-Content -LiteralPath $env:DOTNET_SHIM_LOG -Value ($entry | ConvertTo-Json -Compress)

        if ($argv[0] -eq 'run' -and $argv -contains 'expected') {
            $out = $argv[[array]::IndexOf($argv, '--out') + 1]
            $selection = $argv[[array]::IndexOf($argv, '--selection') + 1]
            $manifest = [ordered]@{
                schema = 'opanet-acceptance-expected/v1'; selection = $selection; headSha = $env:GITHUB_SHA
                ledgerCases = 0; expectedCaseRows = @(); expectedTrxTests = @()
            }
            Set-Content -LiteralPath $out -Value ($manifest | ConvertTo-Json -Depth 5)
        }
        elseif ($argv[0] -eq 'test') {
            $results = $argv[[array]::IndexOf($argv, '--results-directory') + 1]
            Set-Content -LiteralPath (Join-Path $results 'shim.trx') -Value @"
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun id="$([guid]::NewGuid())" name="shim" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <ResultSummary outcome="Completed">
            <Counters total="0" executed="0" passed="0" failed="0" error="0" notExecuted="0" />
            <RunInfos><RunInfo computerName="shim" outcome="Warning"><Text>No test matches the given testcase filter in /repo/bin/Release/net10.0/OpaNet.Acceptance.MsTest.dll</Text></RunInfo></RunInfos>
          </ResultSummary>
        </TestRun>
        "@
        }

        exit 0
        """;

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, string> directories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SampleCase> directoryCases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VerifierRun> verifierRuns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> verifierEnvironment = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> ownEnvironment = GitHubVariables.ToDictionary(v => v, Environment.GetEnvironmentVariable, StringComparer.Ordinal);

    private string? scratchRoot;
    private string? shimBin;
    private int wrapperRunCount;
    private WrapperRun? wrapper;
    private ProcessRun? expectedRun;
    private string? expectedOut;
    private string? suitesHash;

    public SelectionScopedRunVerificationSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(SelectionScopedRunVerificationSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- verify-acceptance-run.ps1 over synthetic files (service:local-fs) ----------------

    [Given("a results directory {string} whose manifest has selection {string}, headSha {string}, ledgerCases {int} and one row and one TRX test for {string}")]
    public void GivenAManifestWithOneCase(string name, string selection, string headSha, int ledgerCases, string reference)
    {
        var sample = ResolveCase(reference);
        this.directoryCases[name] = sample;
        WriteManifest(this.NewResultsDirectory(name), selection, headSha, ledgerCases, [sample]);
    }

    [Given("a results directory {string} whose manifest has selection {string}, headSha {string} and no cases, with a zero-result TRX")]
    public void GivenAnEmptyManifest(string name, string selection, string headSha)
    {
        var directory = this.NewResultsDirectory(name);
        WriteManifest(directory, selection, headSha, 0, []);
        WriteTrx(directory, []);
    }

    [Given("{string} holds a journal and a TRX containing exactly that test {string}")]
    public void GivenJournalAndTrx(string name, string outcome)
    {
        var sample = this.directoryCases[name];
        WriteJournal(this.directories[name], [sample]);
        WriteTrx(this.directories[name], [(sample, outcome)]);
    }

    [Given("{string} holds an empty journal and a TRX with 0 results whose run info names {string}")]
    public void GivenEmptyJournalAndZeroResultTrx(string name, string dll)
    {
        dll.Should().Be(AcceptanceDll);
        WriteJournal(this.directories[name], []);
        WriteTrx(this.directories[name], []);
    }

    [Given("{string} holds a TRX containing exactly that test {string} but no journal")]
    public void GivenTrxWithoutJournal(string name, string outcome)
    {
        WriteTrx(this.directories[name], [(this.directoryCases[name], outcome)]);
        File.Exists(Path.Combine(this.directories[name], JournalFile)).Should().BeFalse();
    }

    [Given("a pull_request event file on the verifier's environment, with GITHUB_EVENT_NAME {string} and GITHUB_SHA {string}:")]
    public void GivenAPullRequestEvent(string eventName, string sha, string payload)
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        var path = fixture.WriteFile("event.json", payload);
        this.verifierEnvironment["GITHUB_EVENT_NAME"] = eventName;
        this.verifierEnvironment["GITHUB_EVENT_PATH"] = path;
        this.verifierEnvironment["GITHUB_SHA"] = sha;
    }

    [When("{string} runs over {string}")]
    public async Task WhenTheVerifierRuns(string command, string name)
    {
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        words[0].Should().Be("verify-acceptance-run.ps1");
        var info = NewStartInfo("pwsh", RepoRoot);
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/verify-acceptance-run.ps1"), "-ResultsDirectory", this.directories[name] }.Concat(words.Skip(1)))
        {
            info.ArgumentList.Add(arg);
        }

        // Only the scenario's own GITHUB_* values reach the verifier; a CI runner's pull_request event never does.
        foreach (var variable in GitHubVariables)
        {
            SetVariable(info, variable, this.verifierEnvironment.GetValueOrDefault(variable));
        }

        SetVariable(info, JournalVariable, null);
        var run = await RunAsync(info);
        this.output.WriteLine(run.Describe());
        var result = ParseLastJsonObject(run.Stdout);
        result.Should().NotBeNull("verify-acceptance-run.ps1 prints a RunVerification JSON object:\n{0}", run.Describe());
        this.verifierRuns[name] = new VerifierRun(run, result!.AsObject());
    }

    [Then("the run over {string} exits 0 with selection {string}, headSha {string}, ledgerCases {int} and trxResults {int}")]
    public void ThenTheRunPasses(string name, string selection, string headSha, int ledgerCases, int trxResults)
    {
        var (run, result) = this.verifierRuns[name];
        run.ExitCode.Should().Be(0, run.Describe());
        Strings(result["violations"]).Should().BeEmpty();
        ((bool?)result["passed"]).Should().BeTrue();
        ((string?)result["selection"]).Should().Be(selection);
        ((string?)result["headSha"]).Should().Be(headSha);
        ((int?)result["ledgerCases"]).Should().Be(ledgerCases);
        ((int?)result["trxResults"]).Should().Be(trxResults);
    }

    [Then("the run over {string} has empty missing, unexpected and duplicates for both case rows and TRX tests, and an empty failed")]
    public void ThenTheSetsAreEmpty(string name)
    {
        var (run, result) = this.verifierRuns[name];
        foreach (var set in new[] { "caseRows", "trxTests" })
        {
            result[set].Should().NotBeNull(run.Describe());
            foreach (var kind in new[] { "missing", "unexpected", "duplicates" })
            {
                Strings(result[set]![kind]).Should().BeEmpty("{0}.{1} of {2}", set, kind, name);
            }
        }

        Strings(result["failed"]).Should().BeEmpty();
    }

    [Then("the run over {string} exits non-zero with trxResults {int}")]
    public void ThenTheRunFailsWithResults(string name, int trxResults)
    {
        var (run, result) = this.verifierRuns[name];
        run.ExitCode.Should().NotBe(0, run.Describe());
        ((bool?)result["passed"]).Should().BeFalse();
        ((int?)result["trxResults"]).Should().Be(trxResults);
    }

    [Then("the run over {string} lists exactly {string} as missing from both the TRX tests and the case rows")]
    public void ThenTheCaseIsMissing(string name, string reference)
    {
        var (run, result) = this.verifierRuns[name];
        var sample = ResolveCase(reference);
        Strings(result["trxTests"]!["missing"]).Should().Equal([$"{sample.TestClass}::{sample.Case}"], run.Describe());
        Strings(result["caseRows"]!["missing"]).Should().Equal([$"{sample.Suite}/{sample.Case}"], run.Describe());
        Strings(result["trxTests"]!["unexpected"]).Should().BeEmpty();
        Strings(result["caseRows"]!["unexpected"]).Should().BeEmpty();
    }

    [Then("the run over {string} has a violation containing {string}")]
    public void ThenTheRunHasViolation(string name, string text)
    {
        var (run, result) = this.verifierRuns[name];
        Strings(result["violations"]).Should().Contain(v => v.Contains(text, StringComparison.Ordinal), run.Describe());
    }

    [Then("the run over {string} exits non-zero with the only violation naming {string} and {string}")]
    public void ThenTheOnlyViolationNames(string name, string first, string second)
    {
        var (run, result) = this.verifierRuns[name];
        run.ExitCode.Should().NotBe(0, run.Describe());
        var violation = Strings(result["violations"]).Should().ContainSingle(run.Describe()).Subject;
        violation.Should().StartWith("acceptance-expected.json: ").And.Contain(first).And.Contain(second);
    }

    [Then("the run over {string} exits non-zero with a violation naming the missing {string} and the {int} expected case row")]
    public void ThenTheJournalIsMissing(string name, string journal, int rows)
    {
        var (run, result) = this.verifierRuns[name];
        run.ExitCode.Should().NotBe(0, run.Describe());
        var path = Path.Combine(this.directories[name], journal);
        Strings(result["violations"]).Should().Contain(
            $"'{path}' is missing but the ci-only selection expects {rows} case row(s): set {JournalVariable} to it for the test run",
            run.Describe());
    }

    [Then("the run over {string} expected headSha {string}")]
    public void ThenTheExpectedHeadSha(string name, string sha) =>
        ((string?)this.verifierRuns[name].Result["expectedHeadSha"]).Should().Be(sha);

    [Then("this process's GITHUB_EVENT_NAME, GITHUB_EVENT_PATH and GITHUB_SHA are unchanged")]
    public void ThenOwnEnvironmentIsUnchanged()
    {
        foreach (var variable in GitHubVariables)
        {
            Environment.GetEnvironmentVariable(variable).Should().Be(this.ownEnvironment[variable], "{0} is set on the child only", variable);
        }
    }

    // ---------------- run-acceptance-selection.ps1 with a dotnet shim (service:local-fs) ----------------

    [Given("a scratch repository root holding the checked-out {string} and a {string} shim first on the child's PATH")]
    public void GivenAScratchRoot(string verifier, string tool)
    {
        tool.Should().Be("dotnet");
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        this.scratchRoot = fixture.Combine("repo");
        Directory.CreateDirectory(Path.Combine(this.scratchRoot, "scripts"));
        File.Copy(RepoPath(verifier), Path.Combine([this.scratchRoot, .. verifier.Split('/')]));
        this.shimBin = fixture.Combine("shim-bin");
        Directory.CreateDirectory(this.shimBin);
        File.WriteAllText(Path.Combine(this.shimBin, "dotnet.ps1"), ShimBody.Replace("\r\n", "\n", StringComparison.Ordinal), new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
        {
            var launcher = Path.Combine(this.shimBin, "dotnet");
            File.WriteAllText(launcher, "#!/bin/sh\nexec pwsh -NoProfile -File \"$(dirname \"$0\")/dotnet.ps1\" \"$@\"\n");
            File.SetUnixFileMode(launcher, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Given("a stale line in {string} under the scratch root")]
    public void GivenAStaleJournal(string relative)
    {
        var path = Path.Combine([this.scratchRoot!, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"suite\":\"stale\",\"case\":\"stale\",\"row\":null}\n");
    }

    [When("{string} runs against the scratch root")]
    public async Task WhenTheWrapperRuns(string command)
    {
        this.scratchRoot.Should().NotBeNull("the scenario provisions a scratch root first");
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        words[0].Should().Be("run-acceptance-selection.ps1");
        var log = Path.Combine(Path.GetDirectoryName(this.shimBin!)!, $"dotnet-shim-{++this.wrapperRunCount}.log");
        var info = NewStartInfo("pwsh", this.scratchRoot!);
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/run-acceptance-selection.ps1") }.Concat(words.Skip(1)).Concat(["-RepositoryRoot", this.scratchRoot!]))
        {
            info.ArgumentList.Add(arg);
        }

        SetVariable(info, "PATH", this.shimBin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        SetVariable(info, ShimLogVariable, log);
        SetVariable(info, JournalVariable, null);
        SetVariable(info, "GITHUB_EVENT_NAME", "push");
        SetVariable(info, "GITHUB_EVENT_PATH", null);
        SetVariable(info, "GITHUB_SHA", ShimSha);
        var run = await RunAsync(info);
        this.output.WriteLine(run.Describe());
        var calls = File.Exists(log)
            ? File.ReadAllLines(log).Where(l => l.Length > 0).Select(l => JsonNode.Parse(l)!.AsObject()).ToList()
            : null;
        this.wrapper = new WrapperRun(run, log, calls);
    }

    [Then("the wrapper exits 0 and the shim log shows {string}, then {string}, then {string}")]
    public void ThenTheWrapperCallsInOrder(string first, string second, string third)
    {
        var (run, _, calls) = this.wrapper!;
        run.ExitCode.Should().Be(0, run.Describe());
        run.Stdout.Should().Contain("verified");
        calls.Should().NotBeNull("the shim logs every dotnet call");
        calls!.Select(c => Argv(c)[0]).Should().Equal([first, second, third], run.Describe());
    }

    [Then("the {string} call names {string}")]
    public void ThenTheCallNames(string verb, string argument) => Argv(this.Call(verb)).Should().Contain(argument);

    [Then("the {string} call ends in {string}, the built {string}, {string}")]
    public void ThenTheRunCallEndsIn(string verb, string prefix, string dll, string suffix)
    {
        var argv = Argv(this.Call(verb));
        var joined = string.Join(' ', argv);
        joined.Should().MatchRegex($"{Regex.Escape(prefix)} \\S*{Regex.Escape(dll)} {Regex.Escape(suffix)}$");
        var assembly = argv[argv.IndexOf("--assembly") + 1];
        Path.IsPathRooted(assembly).Should().BeTrue("the wrapper passes the full path of the assembly it built");
        assembly.Replace('\\', '/').Should().StartWithEquivalentOf(this.scratchRoot!.Replace('\\', '/'), "the assembly is built under -RepositoryRoot");
    }

    [Then("the {string} call has OPANET_ACCEPTANCE_JOURNAL {string}, {string}, filter {string} and results directory {string}")]
    public void ThenTheTestCall(string verb, string journal, string flag, string filter, string results)
    {
        var call = this.Call(verb);
        var argv = Argv(call);
        ((string?)call["journal"]).Should().Be(journal);
        argv.Should().Contain(flag);
        argv[argv.IndexOf("--filter") + 1].Should().Be(filter);
        argv[argv.IndexOf("--results-directory") + 1].Should().Be(results);
    }

    [Then("only the {string} call saw OPANET_ACCEPTANCE_JOURNAL")]
    public void ThenOnlyTheTestCallSawTheJournal(string verb)
    {
        foreach (var call in this.wrapper!.Calls!.Where(c => Argv(c)[0] != verb))
        {
            ((string?)call["journal"]).Should().BeNullOrEmpty("{0} runs without the journal variable", Argv(call)[0]);
        }
    }

    [Then("the stale journal line was gone before the {string} call")]
    public void ThenTheStaleLineWasGone(string verb)
    {
        ((bool?)this.Call(verb)["staleJournal"]).Should().BeFalse("the wrapper recreates TestResults/<selection> before any call");
        var journal = Path.Combine(this.scratchRoot!, "TestResults", "off-gate", JournalFile);
        (File.Exists(journal) ? File.ReadAllText(journal) : string.Empty).Should().NotContain("stale");
    }

    [Then("every call passes {string}")]
    public void ThenEveryCallPasses(string option)
    {
        var parts = option.Split(' ');
        foreach (var call in this.wrapper!.Calls!)
        {
            var argv = Argv(call);
            argv.IndexOf(parts[0]).Should().BeGreaterThanOrEqualTo(0, "{0} passes {1}", argv[0], parts[0]);
            argv[argv.IndexOf(parts[0]) + 1].Should().Be(parts[1]);
        }
    }

    [Then("the {string} path, with backslashes normalized to {string}, ends in {string}")]
    public void ThenTheAssemblyPathEndsIn(string option, string separator, string suffix)
    {
        var argv = Argv(this.Call("run"));
        argv[argv.IndexOf(option) + 1].Replace("\\", separator, StringComparison.Ordinal).Should().EndWith(suffix);
    }

    [Then("the wrapper exits non-zero with a parameter validation error naming {string}")]
    public void ThenTheWrapperFailsValidation(string parameter)
    {
        var run = this.wrapper!.Run;
        run.ExitCode.Should().NotBe(0, run.Describe());
        (run.Stdout + run.Stderr).Should().Contain(parameter).And.MatchRegex("(?i)validat|does not belong to the set");
    }

    [Then("the shim log has no line")]
    public void ThenTheShimLogIsEmpty()
    {
        File.Exists(this.wrapper!.Log).Should().BeFalse("parameter validation fails before any dotnet call");
        this.wrapper.Calls.Should().BeNull();
    }

    // ---------------- suiterun expected over the checkout (service:local-fs) ----------------

    [Given("the built {string} and {string} of this configuration and the checked-out suites")]
    public void GivenTheBuiltAssemblies(string generated, string suiterun)
    {
        File.Exists(GeneratedAssemblyPath()).Should().BeTrue("{0} is built in {1} by this project's build-order reference", generated, BuildConfiguration);
        File.Exists(SuiterunPath()).Should().BeTrue("{0} is built in {1} by this project's build-order reference", suiterun, BuildConfiguration);
        Directory.GetFiles(RepoPath("tests/bdd/suites"), "*.yml").Should().NotBeEmpty();
        this.suitesHash = HashSuites();
    }

    [When("{string} runs as a child process with GITHUB_EVENT_NAME, GITHUB_EVENT_PATH and GITHUB_SHA removed from its environment")]
    public async Task WhenSuiterunExpectedRuns(string command)
    {
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        words[0].Should().Be("suiterun");
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        var outIndex = words.IndexOf("--out");
        this.expectedOut = fixture.Combine(words[outIndex + 1]);
        words[outIndex + 1] = this.expectedOut;

        var info = NewStartInfo(DotnetCommand(), RepoRoot);
        info.ArgumentList.Add(SuiterunPath());
        foreach (var arg in words.Skip(1).Concat(["--assembly", GeneratedAssemblyPath()]))
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var variable in GitHubVariables)
        {
            SetVariable(info, variable, null);
        }

        this.expectedRun = await RunAsync(info);
        this.output.WriteLine(this.expectedRun.Describe());
    }

    [Then("it exits 0 and {string} has schema {string} and selection {string}")]
    public void ThenTheManifestIsWritten(string file, string schema, string selection)
    {
        this.expectedRun!.ExitCode.Should().Be(0, this.expectedRun.Describe());
        Path.GetFileName(this.expectedOut).Should().Be(file);
        var manifest = this.Manifest();
        ((string?)manifest["schema"]).Should().Be(schema);
        ((string?)manifest["selection"]).Should().Be(selection);
    }

    [Then("the headSha of {string} is {string} of the checkout")]
    public async Task ThenTheHeadShaIsGitHead(string file, string command)
    {
        command.Should().Be("git rev-parse HEAD");
        var info = NewStartInfo("git", RepoRoot);
        foreach (var arg in new[] { "-C", RepoRoot, "rev-parse", "HEAD" })
        {
            info.ArgumentList.Add(arg);
        }

        var git = await RunAsync(info);
        git.ExitCode.Should().Be(0, git.Describe());
        var head = git.Stdout.Trim();
        head.Should().MatchRegex("^[0-9a-f]{40}$");
        ((string?)this.Manifest()["headSha"]).Should().Be(head, "{0} is stamped with the D-12 workstation head", file);
    }

    // With no active off-gate case (FUZ-019 is pending under stage-pg-18) both sides are empty; once one activates, an empty manifest fails here.
    [Then("the expectedTrxTests of {string} equal the generated methods of the built assembly carrying {string} and {string}")]
    public void ThenTheTestsEqualTheGeneratedMethods(string file, string active, string selection) =>
        this.ManifestTests().Order(StringComparer.Ordinal)
            .Should().Equal(SelectedMethods(active, selection), "{0} lists exactly the generated {1} {2} methods", file, active, selection);

    [Then("the expectedTrxTests of {string} are not empty and equal the generated methods of the built assembly carrying {string} and {string}")]
    public void ThenTheTestsAreNonEmptyGeneratedMethods(string file, string active, string selection)
    {
        var expected = SelectedMethods(active, selection);
        expected.Should().NotBeEmpty("the built assembly generates {0} {1} methods, so the projection is observable", active, selection);
        this.ManifestTests().Order(StringComparer.Ordinal)
            .Should().Equal(expected, "{0} lists exactly the generated {1} {2} methods", file, active, selection);
    }

    [Then("no generated method carrying {string} without {string} is in {string}, and the built assembly has at least one {string} method")]
    public void ThenInactiveMethodsAreExcluded(string selection, string active, string file, string anySelection)
    {
        var methods = GeneratedMethods();
        methods.Should().Contain(m => m.Categories.Contains(anySelection), "the built assembly generates the {0} cases", anySelection);
        var inactive = methods.Where(m => m.Categories.Contains(selection) && !m.Categories.Contains(active))
            .Select(m => $"{m.TestClass}::{m.DisplayName}");
        this.ManifestTests().Should().NotIntersectWith(inactive, "{0} carries only active cases", file);
    }

    [Then("the ledgerCases of {string} equal its distinct suite and catalog id pairs")]
    public void ThenLedgerCasesMatchRows(string file) =>
        ((int?)this.Manifest()["ledgerCases"]).Should().Be(this.DistinctCasePairs(), file);

    [Then("the ledgerCases of {string} are positive and equal its distinct suite and catalog id pairs")]
    public void ThenLedgerCasesArePositiveAndMatchRows(string file)
    {
        var ledgerCases = (int?)this.Manifest()["ledgerCases"];
        ledgerCases.Should().BePositive("{0} selects at least one active ledger case", file);
        ledgerCases.Should().Be(this.DistinctCasePairs(), file);
    }

    [Then("the expectedCaseRows of {string} are as many as its expectedTrxTests")]
    public void ThenRowsMatchTests(string file) =>
        this.Manifest()["expectedCaseRows"]!.AsArray().Should().HaveCount(this.ManifestTests().Count, "each expanded row of {0} is one generated method", file);

    [Then("the checked-out suites are unchanged")]
    public void ThenTheSuitesAreUnchanged() => HashSuites().Should().Be(this.suitesHash, "suiterun expected reads the checkout only");

    // ---------------- helpers ----------------

    // "Suite_<nn>.<catalog id>": the case of tests/bdd/suites/<nn>-*.yml whose tags start with the catalog id.
    private static SampleCase ResolveCase(string reference)
    {
        var match = Regex.Match(reference, @"^Suite_(\d+)\.([A-Z]+-\d+)$");
        match.Success.Should().BeTrue("{0} is Suite_<nn>.<catalog id>", reference);
        var file = Directory.GetFiles(RepoPath("tests/bdd/suites"), $"{match.Groups[1].Value}-*.yml").Should().ContainSingle().Subject;
        var lines = File.ReadAllLines(file);
        var suite = lines.Select(l => Regex.Match(l, @"^suite:\s*(\S+)")).First(m => m.Success).Groups[1].Value;
        var tagLine = Array.FindIndex(lines, l => Regex.IsMatch(l, $@"^\s+tags:\s*\[{Regex.Escape(match.Groups[2].Value)},"));
        tagLine.Should().BeGreaterThan(0, "{0} declares {1}", file, match.Groups[2].Value);
        var name = Enumerable.Range(0, tagLine).Reverse()
            .Select(i => Regex.Match(lines[i], @"^\s+- name:\s*(\S+)"))
            .First(m => m.Success).Groups[1].Value;
        var pascal = string.Concat(suite.Split('-').Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        return new SampleCase(match.Groups[2].Value, suite, name, $"{GeneratedNamespace}.Suite_{pascal}");
    }

    private static void WriteManifest(string directory, string selection, string headSha, int ledgerCases, IReadOnlyList<SampleCase> cases)
    {
        var manifest = new JsonObject
        {
            ["schema"] = ManifestSchema,
            ["selection"] = selection,
            ["headSha"] = headSha,
            ["ledgerCases"] = ledgerCases,
            ["expectedCaseRows"] = new JsonArray(cases.Select(c => (JsonNode)new JsonObject
            {
                ["catalogId"] = c.CatalogId,
                ["suite"] = c.Suite,
                ["case"] = c.Case,
                ["row"] = null,
                ["stage"] = "stage-h5",
            }).ToArray()),
            ["expectedTrxTests"] = new JsonArray(cases.Select(c => (JsonNode)new JsonObject
            {
                ["testClass"] = c.TestClass,
                ["displayName"] = c.Case,
            }).ToArray()),
        };
        File.WriteAllText(Path.Combine(directory, ExpectedFile), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void WriteJournal(string directory, IReadOnlyList<SampleCase> cases) =>
        File.WriteAllLines(
            Path.Combine(directory, JournalFile),
            cases.Select(c => new JsonObject { ["suite"] = c.Suite, ["case"] = c.Case, ["row"] = null }.ToJsonString()));

    private static void WriteTrx(string directory, IReadOnlyList<(SampleCase Case, string Outcome)> tests)
    {
        XNamespace ns = TrxNamespace;
        var storage = $"/repo/{BindingsDirectory}/OpaNet.Acceptance.MsTest/bin/release/net10.0/{AcceptanceDll.ToLowerInvariant()}";
        var rows = tests.Select(t => (t.Case, t.Outcome, Id: Guid.NewGuid().ToString())).ToList();
        var failed = rows.Count(r => r.Outcome == "Failed");
        var summary = new XElement(
            ns + "ResultSummary",
            new XAttribute("outcome", failed > 0 ? "Failed" : "Completed"),
            new XElement(
                ns + "Counters",
                new XAttribute("total", rows.Count),
                new XAttribute("executed", rows.Count),
                new XAttribute("passed", rows.Count(r => r.Outcome == "Passed")),
                new XAttribute("failed", failed),
                new XAttribute("error", 0),
                new XAttribute("notExecuted", 0)));
        if (rows.Count == 0)
        {
            // VSTest names the container in RunInfo when the filter matches nothing.
            summary.Add(new XElement(ns + "RunInfos", new XElement(ns + "RunInfo", new XElement(ns + "Text", $"No test matches the given testcase filter in {storage}"))));
        }

        new XDocument(new XElement(
            ns + "TestRun",
            new XAttribute("id", Guid.NewGuid()),
            new XAttribute("name", "selection-scoped-run-verification"),
            new XElement(ns + "Results", rows.Select(r => new XElement(
                ns + "UnitTestResult",
                new XAttribute("executionId", Guid.NewGuid()),
                new XAttribute("testId", r.Id),
                new XAttribute("testName", r.Case.Case),
                new XAttribute("outcome", r.Outcome)))),
            new XElement(ns + "TestDefinitions", rows.Select(r => new XElement(
                ns + "UnitTest",
                new XAttribute("name", r.Case.Case),
                new XAttribute("storage", storage),
                new XAttribute("id", r.Id),
                new XElement(
                    ns + "TestMethod",
                    new XAttribute("codeBase", storage),
                    new XAttribute("className", r.Case.TestClass),
                    new XAttribute("name", "M" + r.Id.Replace("-", string.Empty, StringComparison.Ordinal)))))),
            summary)).Save(Path.Combine(directory, TrxFile));
    }

    // The generated [TestMethod]s of the built assembly and their categories, read from attribute data in a collectible
    // context of the assembly's own folder, so nothing binds to this process's MSTest.
    private static List<GeneratedMethod> GeneratedMethods()
    {
        var path = GeneratedAssemblyPath();
        var context = new FolderLoadContext(path);
        try
        {
            Type[] types;
            try
            {
                types = context.LoadFromAssemblyPath(path).GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                types = exception.Types.OfType<Type>().ToArray();
            }

            var methods = new List<GeneratedMethod>();
            foreach (var type in types)
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var attributes = method.GetCustomAttributesData();
                    var testMethod = attributes.FirstOrDefault(a => a.AttributeType.FullName == TestMethodAttribute);
                    if (testMethod is null)
                    {
                        continue;
                    }

                    var displayName = testMethod.ConstructorArguments.Select(a => a.Value).OfType<string>().FirstOrDefault()
                        ?? testMethod.NamedArguments.Where(a => a.MemberName == "DisplayName").Select(a => a.TypedValue.Value).OfType<string>().FirstOrDefault()
                        ?? method.Name;
                    var categories = attributes.Where(a => a.AttributeType.FullName == TestCategoryAttribute)
                        .SelectMany(a => a.ConstructorArguments.Select(c => c.Value).OfType<string>())
                        .ToHashSet(StringComparer.Ordinal);
                    methods.Add(new GeneratedMethod(type.FullName!, displayName, categories));
                }
            }

            methods.Should().NotBeEmpty("{0} holds the generated suites", path);
            return methods;
        }
        finally
        {
            context.Unload();
        }
    }

    private static List<string> SelectedMethods(string active, string selection) =>
        GeneratedMethods()
            .Where(m => m.Categories.Contains(active) && m.Categories.Contains(selection))
            .Select(m => $"{m.TestClass}::{m.DisplayName}")
            .Order(StringComparer.Ordinal)
            .ToList();

    private static string GeneratedAssemblyPath() =>
        RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.MsTest/bin/{BuildConfiguration}/{TargetFramework}/{AcceptanceDll}");

    private static string SuiterunPath() =>
        RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");

    private static string HashSuites()
    {
        using var sha = SHA256.Create();
        foreach (var file in Directory.GetFiles(RepoPath("tests/bdd/suites"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = Encoding.UTF8.GetBytes(Path.GetRelativePath(RepoRoot, file).Replace('\\', '/'));
            sha.TransformBlock(name, 0, name.Length, null, 0);
            var content = File.ReadAllBytes(file);
            sha.TransformBlock(content, 0, content.Length, null, 0);
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!);
    }

    private static List<string> Argv(JsonObject call) => Strings(call["argv"]);

    private static void SetVariable(ProcessStartInfo info, string name, string? value)
    {
        if (value is null)
        {
            info.Environment.Remove(name);
        }
        else
        {
            info.Environment[name] = value;
        }
    }

    private static ProcessStartInfo NewStartInfo(string fileName, string workingDirectory) => new(fileName)
    {
        WorkingDirectory = workingDirectory,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";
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
        var lines = stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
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

    private static List<string> Strings(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => array.Select(n => (string)n!).ToList(),
        _ => [(string)node!],
    };

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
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

    private string NewResultsDirectory(string name)
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        this.directories[name] = fixture.Path;
        return fixture.Path;
    }

    private JsonObject Call(string verb)
    {
        this.wrapper.Should().NotBeNull();
        this.wrapper!.Calls.Should().NotBeNull(this.wrapper.Run.Describe());
        return this.wrapper.Calls!.Should().ContainSingle(c => Argv(c)[0] == verb).Subject;
    }

    private JsonObject Manifest()
    {
        File.Exists(this.expectedOut).Should().BeTrue(this.expectedRun?.Describe());
        return JsonNode.Parse(File.ReadAllText(this.expectedOut!))!.AsObject();
    }

    private int DistinctCasePairs() =>
        this.Manifest()["expectedCaseRows"]!.AsArray()
            .Select(r => $"{(string?)r!["suite"]}/{(string?)r["catalogId"]}")
            .Distinct(StringComparer.Ordinal)
            .Count();

    private List<string> ManifestTests() =>
        this.Manifest()["expectedTrxTests"]!.AsArray()
            .Select(t => $"{(string?)t!["testClass"]}::{(string?)t["displayName"]}")
            .ToList();

    /// <summary>Resolves an assembly's dependencies from its own folder; framework assemblies come from the default context.</summary>
    private sealed class FolderLoadContext(string mainAssemblyPath) : AssemblyLoadContext("selection-scoped-run-verification", isCollectible: true)
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);
        private readonly string directory = Path.GetDirectoryName(mainAssemblyPath)!;

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            if (path is null && assemblyName.Name is { } name && File.Exists(Path.Combine(this.directory, name + ".dll")))
            {
                path = Path.Combine(this.directory, name + ".dll");
            }

            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }

    private sealed record SampleCase(string CatalogId, string Suite, string Case, string TestClass);

    private sealed record GeneratedMethod(string TestClass, string DisplayName, HashSet<string> Categories);

    private sealed record VerifierRun(ProcessRun Run, JsonObject Result);

    private sealed record WrapperRun(ProcessRun Run, string Log, List<JsonObject>? Calls);

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.Stdout)}\n{Tail(this.Stderr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];
    }
}
