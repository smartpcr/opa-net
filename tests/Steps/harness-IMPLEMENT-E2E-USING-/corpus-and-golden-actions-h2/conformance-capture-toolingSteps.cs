// -----------------------------------------------------------------------
// <copyright file="conformance-capture-toolingSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Conformance;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>conformance-capture-tooling.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Corpus
/// and Golden Actions H2", Stage 3.1 Conformance Capture Tooling). <see cref="HarnessBaselineCapture"/>,
/// <see cref="TestInventory"/> and <see cref="GoldenComparer"/> run in-process; the inventory samples are emitted with
/// <see cref="AssemblyBuilder"/> so MSTest never discovers them. The replay's TRX check and the build.yml
/// <c>Test verify-packages script</c> step run Pester 5 in a child <c>pwsh</c> from a <see cref="TempDirFixture"/>.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class ConformanceCaptureToolingSteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_conformance_capture_tooling";
    private const string FsRootVariable = "OPANET_E2E_FS_ROOT";
    private const string ReplayTests = "scripts/tests/replay-baseline-capture.Tests.ps1";
    private const string ZeroTestCase = "fails a run that executed nothing, with testsExecuted 0";
    private const string TrxCheckCase = "Test-CaptureTrx." + ZeroTestCase;
    private const string ReplayZeroTestCase = "replay-baseline-capture.ps1 against a fixture repository." + ZeroTestCase;
    private const string NonAncestorCase =
        "replay-baseline-capture.ps1 against a fixture repository.fails a capture commit that is not an ancestor of main, without replaying it";

    private static readonly TimeSpan FilteredPesterTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StepTimeout = TimeSpan.FromMinutes(20);
    private static readonly Regex BaselineLog = new(@"^baseline\.(?<file>[^ ]+) bytes=(?<bytes>\d+) sha256=(?<sha>[0-9a-f]{64})$", RegexOptions.CultureInvariant);
    private static readonly Regex ScriptPath = new(@"(?<![\w/.-])scripts/tests/[A-Za-z0-9_.-]+\.ps1\b", RegexOptions.CultureInvariant);

    // A probe run beside the repo's Pester file: it writes a VSTest capture.trx with 0 executed tests under TestDrive:,
    // runs the replay's TRX check on it and hands the result back to the step as JSON. Its It name ends with the repo
    // cases' name so the one FullName filter selects all three.
    private const string ProbeTests = """
        BeforeAll {
            . (Join-Path $env:OPANET_E2E_REPO_ROOT 'scripts' 'lib' 'BaselineReplay.ps1')
        }

        Describe 'e2e probe' {
            It 'probe: fails a run that executed nothing, with testsExecuted 0' {
                $directory = Join-Path $TestDrive 'trx'
                New-Item -ItemType Directory -Path $directory | Out-Null
                $trx = Join-Path $directory 'capture.trx'
                Set-Content -LiteralPath $trx -Value @'
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun id="00000000-0000-0000-0000-000000000001" name="sample" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results></Results>
          <TestDefinitions></TestDefinitions>
          <ResultSummary outcome="Completed">
            <Counters total="0" executed="0" passed="0" failed="0" error="0" notExecuted="0" />
          </ResultSummary>
        </TestRun>
        '@
                $result = Test-CaptureTrx $directory @('OpaNet.Conformance.HarnessBaselineCapture.CaptureConformanceBaselines')
                $verdict = if ($result.Passed) { 'pass' } else { 'fail' }
                [ordered]@{
                    testDrive     = (Get-PSDrive TestDrive).Root
                    trx           = $trx
                    verdict       = $verdict
                    testsExecuted = $result.TestsExecuted
                    problems      = @($result.Problems)
                } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $env:OPANET_E2E_PROBE_OUT -Encoding utf8
                $result.Passed | Should -BeFalse
            }
        }
        """;

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];

    private string? previousCaptureVariable;
    private string? captureVariableName;
    private bool captureVariableCleared;
    private string captureLog = string.Empty;
    private Exception? captureFailure;
    private TempDirFixture? scratch;

    private Assembly? sampleBefore;
    private Assembly? sampleAfter;
    private string? infrastructureClass;
    private string? renamedTest;
    private string? renamedTo;
    private string inventoryBefore = string.Empty;
    private string inventoryAfter = string.Empty;
    private IReadOnlyList<string> missing = [];
    private IReadOnlyList<string> added = [];

    private byte[] expected = [];
    private byte[] actual = [];
    private GoldenComparison? comparison;

    private string? probeFile;
    private string? probeOut;
    private string? pesterOut;
    private RunResult? pesterRun;

    private string buildYml = string.Empty;
    private string? invokePesterLine;
    private List<string> stepScripts = [];
    private string? stepDirectory;
    private RunResult? stepRun;

    public ConformanceCaptureToolingSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    [AfterScenario]
    public void RestoreScenarioState()
    {
        if (this.captureVariableCleared)
        {
            Environment.SetEnvironmentVariable(this.captureVariableName!, this.previousCaptureVariable);
            this.captureVariableCleared = false;
        }

        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Capture tooling is deterministic ----------------

    // Stage 3.2 moved the runner into OpaNet.Conformance.Core; the capture stays in the test assembly and still covers
    // every moved type (architecture 9.5).
    [Given("the moved conformance runner in {string}, captured from {string}, with {string} unset")]
    public void GivenTheMovedConformanceRunner(string runnerAssemblyName, string captureAssemblyName, string variable)
    {
        typeof(ConformanceRunner).Assembly.GetName().Name.Should().Be(runnerAssemblyName, "Stage 3.2 moved the runner");
        typeof(HarnessBaselineCapture).Assembly.GetName().Name.Should().Be(captureAssemblyName, "the capture stays with the tests");
        typeof(HarnessBaselineCapture).Assembly.Should().NotBeSameAs(typeof(ConformanceRunner).Assembly);
        HarnessBaselineCapture.CaptureDirectoryVariable.Should().Be(variable);
        HarnessBaselineCapture.MovedTypes.Should().OnlyContain(t => t.Assembly == typeof(ConformanceRunner).Assembly);
        ConformanceCorpus.Cases.Should().NotBeEmpty("the corpus is embedded");

        // The gate never sets it; clear it for the scenario so a developer shell cannot redirect the capture.
        this.captureVariableName = variable;
        this.previousCaptureVariable = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, null);
        this.captureVariableCleared = true;
    }

    [When("CaptureConformanceBaselines runs on the gate")]
    public void WhenCaptureConformanceBaselinesRuns()
    {
        var context = new LogTestContext();
        var capture = new HarnessBaselineCapture { TestContext = context };
        try
        {
            capture.CaptureConformanceBaselines();
        }
        catch (Exception ex)
        {
            this.captureFailure = ex;
        }

        this.captureLog = context.Log;
        this.output.WriteLine(this.captureLog.TrimEnd());
    }

    [Then("it passes and logs each of the three baseline files with a non-zero size, written into a temp directory")]
    public void ThenItPassesAndLogsEachBaselineFile()
    {
        this.captureFailure.Should().BeNull("CaptureConformanceBaselines must pass: {0}", this.captureFailure?.Message);
        var logged = this.LoggedBaselines();
        logged.Keys.Should().BeEquivalentTo(HarnessBaselineCapture.Files);
        logged.Values.Should().OnlyContain(entry => entry.Bytes > 0);
        HarnessBaselineCapture.Files.Should().Equal(
            HarnessBaselineCapture.OutcomesFile, HarnessBaselineCapture.ApiFile, HarnessBaselineCapture.InventoryFile);
        this.captureLog.Split('\n').Should().Contain("baseline.directory=<temp>", "with the variable unset the capture writes into a TempDirFixture");
    }

    [Then("the three baseline files exist, are non-empty and are byte-equal across its two internal runs")]
    public void ThenTheBaselineFilesAreByteEqual()
    {
        // CaptureConformanceBaselines logs a file only after its two internal runs compared byte-equal; it deletes its
        // own TempDirFixture, so the files are written twice more here, compared, and matched against its logged hashes.
        this.scratch = this.NewFixture();
        var first = this.scratch.Combine("first");
        var second = this.scratch.Combine("second");
        HarnessBaselineCapture.WriteBaselines(first);
        HarnessBaselineCapture.WriteBaselines(second);

        var logged = this.LoggedBaselines();
        foreach (var file in HarnessBaselineCapture.Files)
        {
            var a = Path.Combine(first, file);
            var b = Path.Combine(second, file);
            File.Exists(a).Should().BeTrue($"{file} is written");
            File.Exists(b).Should().BeTrue($"{file} is written");
            var bytes = File.ReadAllBytes(a);
            bytes.Should().NotBeEmpty($"{file} is non-empty");
            var result = GoldenComparer.Compare(bytes, File.ReadAllBytes(b), []);
            result.Match.Should().BeTrue($"{file} must be byte-equal across two runs: {result.Diff}");
            bytes.Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, $"{file} is UTF-8 without a BOM");
            bytes.Should().NotContain((byte)'\r', $"{file} uses \\n line ends");

            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            logged[file].Bytes.Should().Be(bytes.Length, $"{file} has the size the capture logged");
            logged[file].Sha256.Should().Be(sha, $"{file} has the content the capture logged");
            this.output.WriteLine($"{file}: {bytes.Length} bytes, sha256 {sha}");
        }
    }

    [Then("the moved-test inventory leaves out the infrastructure class {string}")]
    public void ThenTheInventoryLeavesOutInfrastructure(string className)
    {
        var inventory = File.ReadAllText(Path.Combine(this.scratch!.Combine("first"), HarnessBaselineCapture.InventoryFile));
        var lines = inventory.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().NotBeEmpty("the conformance tests are inventoried");
        lines.Should().NotContain(l => l.StartsWith(className + ".", StringComparison.Ordinal));
        TestInventory.InfrastructureTypes(typeof(HarnessBaselineCapture).Assembly)
            .Select(t => t.FullName).Should().Contain(className);
    }

    // ---------------- Inventory excludes infrastructure and catches a renamed test ----------------

    [Given("in-memory sample types where the test class {string} carries BaselineInfrastructure")]
    public void GivenInMemorySampleTypes(string infrastructure)
    {
        this.infrastructureClass = infrastructure;
    }

    [Given("the test method {string} is renamed to {string} between two descriptions")]
    public void GivenTheTestMethodIsRenamed(string test, string newName)
    {
        this.renamedTest = test;
        this.renamedTo = newName;
        var dot = test.LastIndexOf('.');
        var testClass = test[..dot];
        var method = test[(dot + 1)..];

        this.sampleBefore = EmitSample("Sample.Before", this.infrastructureClass!, testClass, ["Alpha", method]);
        this.sampleAfter = EmitSample("Sample.After", this.infrastructureClass!, testClass, ["Alpha", newName]);

        foreach (var sample in new[] { this.sampleBefore, this.sampleAfter })
        {
            var infra = sample.GetType(this.infrastructureClass!, throwOnError: true)!;
            infra.IsDefined(typeof(TestClassAttribute), inherit: false).Should().BeTrue();
            infra.IsDefined(typeof(BaselineInfrastructureAttribute), inherit: false).Should().BeTrue();
            infra.GetMethods().Should().Contain(m => m.IsDefined(typeof(TestMethodAttribute), false), "the marked class has a real test");
            TestInventory.InfrastructureTypes(sample).Select(t => t.FullName).Should().Equal(this.infrastructureClass);
        }
    }

    [When("TestInventory.Describe and the containment rule run")]
    public void WhenTestInventoryDescribeRuns()
    {
        this.inventoryBefore = TestInventory.Describe(this.sampleBefore!.GetTypes());
        this.inventoryAfter = TestInventory.Describe(this.sampleAfter!);
        this.missing = TestInventory.Missing(this.inventoryBefore, this.inventoryAfter);
        this.added = TestInventory.Added(this.inventoryBefore, this.inventoryAfter);
        this.output.WriteLine("before:\n" + this.inventoryBefore + "after:\n" + this.inventoryAfter);
        this.output.WriteLine("missing: " + string.Join(", ", this.missing) + "; added: " + string.Join(", ", this.added));
    }

    [Then("{string} is absent from both descriptions")]
    public void ThenIsAbsentFromBoth(string className)
    {
        this.inventoryBefore.Should().NotBeEmpty();
        this.inventoryAfter.Should().NotBeEmpty();
        foreach (var inventory in new[] { this.inventoryBefore, this.inventoryAfter })
        {
            inventory.Should().NotContain(className + ".");
            inventory.Should().EndWith("\n");
        }
    }

    [Then("the renamed test {string} is reported missing")]
    public void ThenTheRenamedTestIsMissing(string test)
    {
        test.Should().Be(this.renamedTest);
        this.inventoryBefore.Split('\n').Should().Contain(test);
        this.missing.Should().Contain(test);
        var renamed = test[..(test.LastIndexOf('.') + 1)] + this.renamedTo;
        this.added.Should().Equal(new[] { renamed }, "the new name is reported as added, informationally");
    }

    [Then("no other test is reported missing")]
    public void ThenNoOtherTestIsMissing()
    {
        this.missing.Should().Equal(new[] { this.renamedTest! });
    }

    // ---------------- GoldenComparer reports a diff without throwing ----------------

    [Given("expected {string} and actual {string}")]
    public void GivenExpectedAndActual(string expectedText, string actualText)
    {
        this.expected = Encoding.UTF8.GetBytes(Unescape(expectedText));
        this.actual = Encoding.UTF8.GetBytes(Unescape(actualText));
        this.expected.Should().Equal("a\nb\n"u8.ToArray());
        this.actual.Should().Equal("a\r\nb\n"u8.ToArray());
    }

    [When("GoldenComparer.Compare runs with no normalizer")]
    public void WhenCompareRunsWithNoNormalizer()
    {
        var compare = () => this.comparison = GoldenComparer.Compare(this.expected, this.actual, []);
        compare.Should().NotThrow();
    }

    [When("GoldenComparer.Compare runs with normalize {string}")]
    public void WhenCompareRunsWithNormalize(string normalizer)
    {
        var normalization = normalizer switch
        {
            "eol" => GoldenNormalization.Newlines,
            _ => throw new ArgumentOutOfRangeException(nameof(normalizer), normalizer, "unknown normalizer"),
        };
        var compare = () => this.comparison = GoldenComparer.Compare(this.expected, this.actual, [normalization]);
        compare.Should().NotThrow();
    }

    [Then("it returns match false with a diff naming line 1")]
    public void ThenItReturnsMatchFalse()
    {
        this.comparison.Should().NotBeNull();
        this.output.WriteLine(this.comparison!.Diff);
        this.comparison.Match.Should().BeFalse();
        this.comparison.Diff.Should().Contain("first difference at byte 1 (line 1, column 2)");
        this.comparison.Diff.Should().Contain("expected 4 bytes, actual 5 bytes");
        this.comparison.Diff.Should().Contain("actual:   \"a\\r\\nb\\n\"");
    }

    [Then("it returns match true with an empty diff")]
    public void ThenItReturnsMatchTrue()
    {
        this.comparison.Should().NotBeNull();
        this.comparison!.Match.Should().BeTrue();
        this.comparison.Diff.Should().BeEmpty();
    }

    // ---------------- Replay rejects a run that executed nothing ----------------

    [Given("a sample {string} with 0 executed tests under TestDrive:")]
    public void GivenASampleTrxUnderTestDrive(string trxName)
    {
        trxName.Should().Be("capture.trx");
        var repoTests = File.ReadAllText(Path.Combine(RepoRoot, ReplayTests));
        repoTests.Should().Contain("It '" + ZeroTestCase + "'", "the replay's Pester file pins the zero-test case");
        repoTests.Should().Contain("Write-SampleTrx (Join-Path $Trx 'capture.trx') -Tests @()");
        repoTests.Should().Contain("$script:Trx = Join-Path $TestDrive");

        var fixture = this.NewFixture();
        this.probeFile = fixture.WriteFile("probe.Tests.ps1", ProbeTests);
        this.probeOut = fixture.Combine("probe.json");
        this.pesterOut = fixture.Combine("pester.json");
    }

    [When("the Pester test runs the replay's TRX check")]
    public async Task WhenThePesterTestRuns()
    {
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            Import-Module Pester -MinimumVersion 5.0
            $configuration = New-PesterConfiguration
            $configuration.Run.Path = @('{{Quote(Path.Combine(RepoRoot, ReplayTests))}}', '{{Quote(this.probeFile!)}}')
            $configuration.Run.PassThru = $true
            $configuration.Filter.FullName = @('*{{ZeroTestCase}}')
            $configuration.Output.Verbosity = 'Detailed'
            $result = Invoke-Pester -Configuration $configuration
            @($result.Tests | Where-Object { $_.Result -ne 'NotRun' } | ForEach-Object { [ordered]@{ path = $_.ExpandedPath; result = [string] $_.Result } }) |
                ConvertTo-Json -AsArray | Set-Content -LiteralPath '{{Quote(this.pesterOut!)}}' -Encoding utf8
            exit $result.FailedCount
            """;
        this.pesterRun = await RunPwshAsync(script, Path.GetDirectoryName(this.probeFile!)!, this.probeOut, FilteredPesterTimeout);
        this.output.WriteLine(this.pesterRun.Combined);
    }

    [Then("the verdict is {string} with testsExecuted {int}")]
    public void ThenTheVerdictIs(string verdict, int testsExecuted)
    {
        var run = this.pesterRun ?? throw new InvalidOperationException("Pester has not run.");
        run.ExitCode.Should().Be(0, run.Combined);
        var tests = ReadPesterTests(this.pesterOut!);
        tests.Should().HaveCount(3, "the repo's two zero-test cases and the probe run");
        tests.Should().OnlyContain(t => t.Result == "Passed", run.Combined);
        tests.Select(t => t.Path).Should().Contain(TrxCheckCase);

        File.Exists(this.probeOut).Should().BeTrue("the probe records the TRX check's result");
        using var probe = JsonDocument.Parse(File.ReadAllText(this.probeOut!));
        var root = probe.RootElement;
        root.GetProperty("verdict").GetString().Should().Be(verdict);
        root.GetProperty("testsExecuted").GetInt32().Should().Be(testsExecuted);
        root.GetProperty("problems").EnumerateArray().Select(p => p.GetString()).Should().Contain("capture.trx reports 0 executed tests");
        var testDrive = root.GetProperty("testDrive").GetString()!;
        root.GetProperty("trx").GetString().Should().StartWith(testDrive, "the sample capture.trx lives under TestDrive:");
        Directory.Exists(testDrive).Should().BeFalse("Pester removes TestDrive: after the run");
    }

    [Then("the replay script's own zero-test case fails its verdict with testsExecuted 0")]
    public void ThenTheReplayScriptsZeroTestCasePasses()
    {
        var tests = ReadPesterTests(this.pesterOut!);
        tests.Should().Contain(t => t.Path == ReplayZeroTestCase && t.Result == "Passed",
            "the fixture-repository case asserts verdict 'fail' and testsExecuted 0 from replay-baseline-capture.ps1");
    }

    // ---------------- The gate runs the replay's Pester file ----------------

    [Given("build.yml after this stage")]
    public void GivenBuildYml()
    {
        using var stream = typeof(ConformanceCaptureToolingSteps).Assembly.GetManifestResourceStream("workflows/build.yml")
            ?? throw new InvalidOperationException("workflows/build.yml is not embedded.");
        using var reader = new StreamReader(stream);
        this.buildYml = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
        this.buildYml.Should().Contain("  build-and-test:\n");
        File.ReadAllText(Path.Combine(RepoRoot, ".github", "workflows", "build.yml")).Replace("\r\n", "\n", StringComparison.Ordinal)
            .Should().Be(this.buildYml, "the embedded build.yml is the checkout's");
    }

    [When("the {string} Release leg runs the {string} step")]
    public async Task WhenTheLegRunsTheStep(string os, string stepName)
    {
        var job = JobBlock(this.buildYml, "build-and-test");
        Regex.Match(job, @"(?m)^\s+os:\s*\[(?<v>[^\]]*)\]").Groups["v"].Value.Split(',').Select(v => v.Trim()).Should().Contain(os);
        Regex.Match(job, @"(?m)^\s+configuration:\s*\[(?<v>[^\]]*)\]").Groups["v"].Value.Split(',').Select(v => v.Trim()).Should().Contain("Release");

        var step = StepBlock(job, stepName);
        var condition = Regex.Match(step, @"(?m)^\s+if:\s*(?<c>.+)$").Groups["c"].Value.Trim();
        EvaluateMatrixCondition(condition, new Dictionary<string, string> { ["os"] = os, ["configuration"] = "Release" })
            .Should().BeTrue($"'{condition}' selects the {os} Release leg");
        foreach (var other in new[] { ("windows-latest", "Release"), (os, "Debug") })
        {
            EvaluateMatrixCondition(condition, new Dictionary<string, string> { ["os"] = other.Item1, ["configuration"] = other.Item2 })
                .Should().BeFalse($"the step runs on the {os} Release leg only");
        }

        Regex.IsMatch(step, @"(?m)^\s+shell:\s*pwsh\s*$").Should().BeTrue("the step runs under pwsh");
        var run = RunBlock(step);
        this.invokePesterLine = run.Single(l => l.TrimStart().StartsWith("Invoke-Pester ", StringComparison.Ordinal));
        this.stepScripts = ScriptPath.Matches(this.invokePesterLine).Select(m => m.Value).ToList();

        // The step's run block, verbatim but for its repo-relative script paths, from a TempDirFixture so -CI writes
        // testResults.xml there instead of into the checkout.
        var fixture = this.NewFixture();
        this.stepDirectory = fixture.Path;
        var script = new StringBuilder("$ErrorActionPreference = 'Stop'\n");
        foreach (var line in run)
        {
            script.Append(ScriptPath.Replace(line, m => "'" + Quote(Path.Combine(RepoRoot, m.Value)) + "'")).Append('\n');
        }

        script.Append("if ((Test-Path -LiteralPath variable:\\LASTEXITCODE)) { exit $LASTEXITCODE }\n");
        this.output.WriteLine(script.ToString());
        this.stepRun = await RunPwshAsync(script.ToString(), this.stepDirectory, null, StepTimeout);
        this.output.WriteLine(this.stepRun.StdOut.Length > 4000 ? this.stepRun.StdOut[^4000..] : this.stepRun.StdOut);
    }

    [Then("its Invoke-Pester call includes {string}")]
    public void ThenItsInvokePesterCallIncludes(string testFile)
    {
        this.invokePesterLine.Should().NotBeNull();
        this.stepScripts.Should().Contain(testFile);
        this.stepScripts.Should().OnlyContain(s => File.Exists(Path.Combine(RepoRoot, s)));
        Regex.IsMatch(this.invokePesterLine!, @"\s-CI\s*$").Should().BeTrue("the step fails on any test failure");
    }

    [Then("the step passes with 0 failed tests")]
    public void ThenTheStepPasses()
    {
        var run = this.stepRun ?? throw new InvalidOperationException("The step has not run.");
        run.ExitCode.Should().Be(0, run.Combined.Length > 8000 ? run.Combined[^8000..] : run.Combined);
        var results = XDocument.Load(Path.Combine(this.stepDirectory!, "testResults.xml")).Root!;
        int Count(string name) => int.Parse(results.Attribute(name)?.Value ?? "0", CultureInfo.InvariantCulture);
        Count("total").Should().BeGreaterThan(0);
        Count("failures").Should().Be(0);
        Count("errors").Should().Be(0);
        Count("not-run").Should().Be(0);
        Count("skipped").Should().Be(0);

        var cases = results.Descendants("test-case").ToList();
        cases.Should().HaveCount(Count("total"));
        cases.Should().OnlyContain(c => (string?)c.Attribute("result") == "Success");
        this.output.WriteLine($"testResults.xml: {cases.Count} test cases, 0 failed");
    }

    [Then("the passing tests include the non-ancestor case on the TestDrive: fixture repository")]
    public void ThenThePassingTestsIncludeTheNonAncestorCase()
    {
        var results = XDocument.Load(Path.Combine(this.stepDirectory!, "testResults.xml")).Root!;
        var cases = results.Descendants("test-case").Where(c => (string?)c.Attribute("name") == NonAncestorCase).ToList();
        cases.Should().ContainSingle();
        ((string?)cases[0].Attribute("executed")).Should().Be("True");
        ((string?)cases[0].Attribute("result")).Should().Be("Success");
        results.Descendants("test-suite").Should().Contain(s =>
            ((string?)s.Attribute("name") ?? string.Empty).EndsWith("replay-baseline-capture.Tests.ps1", StringComparison.OrdinalIgnoreCase));
    }

    // ---------------- helpers ----------------

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable(FsRootVariable);
        var fixture = string.IsNullOrWhiteSpace(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.disposables.Add(fixture);
        return fixture;
    }

    private Dictionary<string, (long Bytes, string Sha256)> LoggedBaselines()
    {
        var logged = new Dictionary<string, (long, string)>(StringComparer.Ordinal);
        foreach (var line in this.captureLog.Split('\n'))
        {
            var match = BaselineLog.Match(line.TrimEnd('\r'));
            if (match.Success)
            {
                logged[match.Groups["file"].Value] = (long.Parse(match.Groups["bytes"].Value, CultureInfo.InvariantCulture), match.Groups["sha"].Value);
            }
        }

        return logged;
    }

    // Emits, in memory, a [TestClass] infrastructure class marked [BaselineInfrastructure] and a [TestClass] with the
    // given [TestMethod]s; collectible, so nothing outlives the scenario and MSTest never sees the types.
    private static Assembly EmitSample(string assemblyName, string infrastructure, string testClass, IEnumerable<string> methods)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.RunAndCollect);
        var module = assembly.DefineDynamicModule(assemblyName);
        var testClassAttribute = new CustomAttributeBuilder(typeof(TestClassAttribute).GetConstructor(Type.EmptyTypes)!, []);
        var testMethodAttribute = new CustomAttributeBuilder(typeof(TestMethodAttribute).GetConstructor(Type.EmptyTypes)!, []);
        var markerAttribute = new CustomAttributeBuilder(typeof(BaselineInfrastructureAttribute).GetConstructor(Type.EmptyTypes)!, []);

        void Define(string name, IEnumerable<string> testMethods, bool marked)
        {
            var type = module.DefineType(name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            type.SetCustomAttribute(testClassAttribute);
            if (marked)
            {
                type.SetCustomAttribute(markerAttribute);
            }

            type.DefineDefaultConstructor(MethodAttributes.Public);
            foreach (var method in testMethods)
            {
                var builder = type.DefineMethod(method, MethodAttributes.Public, typeof(void), Type.EmptyTypes);
                builder.SetCustomAttribute(testMethodAttribute);
                builder.GetILGenerator().Emit(OpCodes.Ret);
            }

            type.CreateType();
        }

        Define(infrastructure, ["Capture"], marked: true);
        Define(testClass, methods, marked: false);
        return assembly;
    }

    private static string Unescape(string text) =>
        Regex.Replace(text, @"\\(.)", m => m.Groups[1].Value switch
        {
            "n" => "\n",
            "r" => "\r",
            "t" => "\t",
            var other => other,
        });

    private static string Quote(string text) => text.Replace("'", "''", StringComparison.Ordinal);

    private static List<(string Path, string Result)> ReadPesterTests(string path)
    {
        File.Exists(path).Should().BeTrue("Pester's PassThru result is written");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.EnumerateArray()
            .Select(t => (t.GetProperty("path").GetString()!, t.GetProperty("result").GetString()!))
            .ToList();
    }

    // The lines of a top-level job, up to the next job.
    private static string JobBlock(string yaml, string job)
    {
        var match = Regex.Match(yaml, $@"(?ms)^  {Regex.Escape(job)}:\n(?<body>.*?)(?=^  [A-Za-z0-9_-]+:\n|\z)");
        match.Success.Should().BeTrue($"build.yml has the {job} job");
        return match.Groups["body"].Value;
    }

    // The lines of a step, from its "- name:" line up to the next step of the same indentation.
    private static string StepBlock(string job, string name)
    {
        var match = Regex.Match(job, $@"(?ms)^(?<indent> +)- name: {Regex.Escape(name)}\n(?<body>.*?)(?=^\k<indent>- |\z)");
        match.Success.Should().BeTrue($"the job has the '{name}' step");
        return match.Groups["body"].Value;
    }

    // The literal block of "run: |", with its indentation removed.
    private static List<string> RunBlock(string step)
    {
        var lines = step.Split('\n');
        var start = Array.FindIndex(lines, l => Regex.IsMatch(l, @"^\s+run:\s*\|\s*$"));
        start.Should().BeGreaterThanOrEqualTo(0, "the step has a run: | block");
        var body = lines.Skip(start + 1).TakeWhile(l => l.Trim().Length == 0 || l.StartsWith(new string(' ', 10), StringComparison.Ordinal))
            .Where(l => l.Trim().Length > 0).ToList();
        var indent = body.Min(l => l.Length - l.TrimStart().Length);
        return body.Select(l => l[indent..]).ToList();
    }

    // A conjunction of matrix.<key> == '<value>' clauses, the only shape the Release-only steps use.
    private static bool EvaluateMatrixCondition(string condition, IReadOnlyDictionary<string, string> leg)
    {
        var clauses = condition.Split("&&", StringSplitOptions.TrimEntries);
        clauses.Should().NotBeEmpty();
        return clauses.All(clause =>
        {
            var match = Regex.Match(clause, @"^matrix\.(?<key>\w+)\s*==\s*'(?<value>[^']*)'$");
            match.Success.Should().BeTrue($"'{clause}' is a matrix equality");
            return leg[match.Groups["key"].Value] == match.Groups["value"].Value;
        });
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("OpaNet.sln not found above " + AppContext.BaseDirectory);
    }

    private static string? FindOnPath(string name)
    {
        var names = OperatingSystem.IsWindows() ? new[] { name + ".exe" } : [name];
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => names.Select(n => Path.Combine(dir.Trim('"'), n)))
            .FirstOrDefault(File.Exists);
    }

    private static async Task<RunResult> RunPwshAsync(string script, string workingDirectory, string? probeOut, TimeSpan timeout)
    {
        var shell = FindOnPath("pwsh");
        shell.Should().NotBeNull("pwsh with Pester 5 is required (it ships on the GitHub-hosted images)");
        var scriptPath = Path.Combine(workingDirectory, $"run-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(scriptPath, script, new UTF8Encoding(false));

        var info = new ProcessStartInfo(shell!)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath })
        {
            info.ArgumentList.Add(argument);
        }

        // The test host inherits MSBuild and VSTest variables from `dotnet test`; the child starts from a clean slate.
        foreach (var key in info.Environment.Keys.ToList())
        {
            if (key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase))
            {
                info.Environment.Remove(key);
            }
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["OPANET_E2E_REPO_ROOT"] = RepoRoot;
        if (probeOut is not null)
        {
            info.Environment["OPANET_E2E_PROBE_OUT"] = probeOut;
        }

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"pwsh {scriptPath} did not finish within {timeout}.");
        }

        return new RunResult(process.ExitCode, await stdout, await stderr);
    }

    private sealed record RunResult(int ExitCode, string StdOut, string StdErr)
    {
        public string Combined => this.StdOut + Environment.NewLine + this.StdErr;
    }

    /// <summary>A <see cref="TestContext"/> that keeps the log in memory.</summary>
    private sealed class LogTestContext : TestContext
    {
        private readonly StringBuilder log = new();
        private readonly Dictionary<string, object?> properties = new(StringComparer.Ordinal);

        public string Log => this.log.ToString();

        public override IDictionary Properties => this.properties;

        public override void AddResultFile(string fileName)
        {
        }

        public override void Write(string? message) => this.log.Append(message);

        public override void Write(string format, params object?[] args) => this.log.AppendFormat(CultureInfo.InvariantCulture, format, args);

        public override void WriteLine(string? message) => this.log.Append(message).Append('\n');

        public override void WriteLine(string format, params object?[] args) =>
            this.log.AppendFormat(CultureInfo.InvariantCulture, format, args).Append('\n');
    }
}
