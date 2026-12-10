// -----------------------------------------------------------------------
// <copyright file="cli-and-bundle-driversSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.cli_bundle_and_key_actions_h3;

using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>cli-and-bundle-drivers.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "CLI, Bundle
/// and Key Actions H3", Stage 4.2 CLI and Bundle Drivers). The real <c>case.begin</c>, <c>case.end</c>,
/// <c>fixture.workspace</c>, <c>cli.run</c>, <c>bundle.write</c>, <c>bundle.read</c> and <c>bundle.sign</c> handlers, and
/// <c>CliDriver</c> over an in-memory file view, run in-process through <see cref="AcceptanceBinding"/>, loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder, against an <c>AcceptanceRun</c> whose case workspaces are
/// <see cref="TempDirFixture"/> directories (under <c>OPANET_E2E_FS_ROOT</c> when set, else the OS temp directory). Every
/// capture is checked against the catalog's shape. The ledger scenario runs the real <c>LedgerCommand</c> behind
/// <c>suiterun ledger check</c> over the checkout, read-only. Only BCL types cross the load-context boundary.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class CliAndBundleDriversSteps
{
    private const string FeatureTitle = "cli_bundle_and_key_actions_h3_cli_and_bundle_drivers";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly ScenarioContext scenarioContext;
    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, string> memoryFiles = new(StringComparer.Ordinal);

    private object? run;
    private string? caseName;
    private bool caseOpen;
    private string? workspace;
    private object? caseEnd;

    private string? cliYaml;
    private object? cliCapture;

    private string? bundleWriteYaml;
    private object? written;
    private object? read;

    private string? signYaml;
    private Exception? signFailure;
    private object? signCapture;

    private string? ledgerOutput;
    private string? ledgerError;
    private int ledgerExit = -1;
    private List<(string Suite, IList Tags, IList Steps, string Name)> repoCases = [];
    private string[] suiteFiles = [];
    private object? stageLedger;

    public CliAndBundleDriversSteps(ScenarioContext scenarioContext) => this.scenarioContext = scenarioContext;

    [AfterScenario]
    public void Cleanup()
    {
        try
        {
            // A scenario that stops before its own case.end still ends the case, so the run deletes the workspace.
            if (this.caseOpen)
            {
                this.caseEnd = this.EndCase();
                if (this.scenarioContext.TestError is null)
                {
                    this.ThenNoLeaksAndNoWorkspace();
                }
            }
        }
        finally
        {
            foreach (var disposable in Enumerable.Reverse(this.disposables))
            {
                disposable.Dispose();
            }

            this.disposables.Clear();
        }
    }

    // ---------------- Shared ----------------

    [Given(@"^a case begun without a workspace$")]
    public void GivenACaseWithoutAWorkspace() => this.BeginCase("cli-memory");

    [Given(@"^a case begun with a fixture\.workspace$")]
    public void GivenACaseWithAWorkspace()
    {
        this.BeginCase("cli-bundle");
        this.workspace = this.NewWorkspace();
    }

    [Given(@"^cli\.run of ""([^""]+)""$")]
    public void GivenCliRunOf(string commandLine) =>
        this.cliYaml = "args: [" + string.Join(", ", commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(AcceptanceBinding.Quote)) + "]";

    [Then(@"^the cli\.run capture has exitCode (\d+) and an empty stderr$")]
    public void ThenTheCliCaptureExits(long exitCode)
    {
        AcceptanceBinding.Call(this.cliCapture!, "Value", "stderr").Should().Be(string.Empty, "the command reports nothing on stderr");
        AcceptanceBinding.Call(this.cliCapture!, "Value", "exitCode").Should().Be(exitCode, "stdout: {0}", AcceptanceBinding.Call(this.cliCapture!, "Value", "stdout"));
    }

    [When(@"^case\.end runs$")]
    public void WhenCaseEndRuns() => this.caseEnd = this.EndCase();

    [Then(@"^case\.end reports no leaked resources and the workspace no longer exists$")]
    public void ThenNoLeaksAndNoWorkspace()
    {
        Strings(AcceptanceBinding.Call(this.caseEnd!, "Value", "leaks")).Should().BeEmpty("case.end reports no leaked resources");
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "the case has ended");
        if (this.workspace is not null)
        {
            Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the case workspace; nothing holds a file open");
        }
    }

    // ---------------- Scenario: cli.run evaluates in memory ----------------

    [Given(@"^an in-memory file view holding module ""([^""]+)"" with ""(.*)""$")]
    public void GivenAnInMemoryModule(string path, string text) => this.memoryFiles[path] = Unescape(text);

    [When(@"^cli\.run runs over the in-memory file view$")]
    public void WhenCliRunRunsInMemory()
    {
        // The handler passes no files to a case without a workspace, so the driver is driven directly with the view's
        // files, as CliDriverTests does; the request, case and product load context are the handler's own.
        this.memoryFiles.Should().NotBeEmpty();
        var request = AcceptanceBinding.FakeRequest("cli.run", this.cliYaml!, this.run!, this.caseName!);
        var context = AcceptanceBinding.Call(this.run!, "For", request)!;
        AcceptanceBinding.Get(context, "Workspace").Should().BeNull("a case without a workspace runs over an InMemoryFileSystemView");
        var seams = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.ServiceSeams", "Default")!;
        var driver = AcceptanceBinding.New("OpaNet.Acceptance.Drivers.CliDriver", context, seams);
        var step = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", request)!;
        this.cliCapture = AcceptanceBinding.Call(driver, "Run", step, new Dictionary<string, string>(this.memoryFiles, StringComparer.Ordinal))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", "cli.run", this.cliCapture);
    }

    [Then(@"^the cli\.run capture's json\.result\[0\]\.expressions\[0\]\.value is (true|false)$")]
    public void ThenTheExpressionValue(bool expected)
    {
        var json = Json(AcceptanceBinding.Call(this.cliCapture!, "Value", "json"), "json");
        json.Should().NotBeNull("stdout is one JSON document: {0}", AcceptanceBinding.Call(this.cliCapture!, "Value", "stdout"));
        json!["result"]![0]!["expressions"]![0]!["value"]!.GetValue<bool>().Should().Be(expected);

        // The capture's json is stdout parsed, not something the driver made up.
        JsonNode.DeepEquals(json, JsonNode.Parse((string)AcceptanceBinding.Call(this.cliCapture!, "Value", "stdout")!)).Should().BeTrue();
    }

    // ---------------- Scenario: cli.run with files reads the workspace ----------------

    [Given(@"^the workspace holds ""([^""]+)"" with ""(.*)""$")]
    public void GivenTheWorkspaceHolds(string path, string text)
    {
        var full = Path.Combine(this.workspace!, path);
        File.WriteAllText(full, Unescape(text));
    }

    [When(@"^cli\.run runs through its handler$")]
    public void WhenCliRunRunsThroughItsHandler() => this.cliCapture = this.Step("cli.run", this.cliYaml!);

    // ---------------- Scenario: Bundle round trip on disk ----------------

    [Given(@"^bundle\.write of modules ""([^""]+)"" and ""([^""]+)"" and data (\{.*\}) to ""([^""]+)""$")]
    public void GivenBundleWrite(string first, string second, string data, string output)
    {
        JsonNode.Parse(data).Should().NotBeNull();
        this.bundleWriteYaml =
            $"output: {AcceptanceBinding.Quote(output)}\n" +
            "files:\n" +
            $"  {AcceptanceBinding.Quote(first)}: {AcceptanceBinding.Quote(Module(first))}\n" +
            $"  {AcceptanceBinding.Quote(second)}: {AcceptanceBinding.Quote(Module(second))}\n" +
            $"  data.json: {data}\n" +
            "  .manifest: { revision: r1, roots: [authz], rego_version: 1 }";
    }

    [When(@"^bundle\.write runs$")]
    public void WhenBundleWriteRuns() => this.written = this.Step("bundle.write", this.bundleWriteYaml!);

    [When(@"^bundle\.read of ""([^""]+)"" runs$")]
    public void WhenBundleReadRuns(string path) => this.read = this.Step("bundle.read", $"path: {AcceptanceBinding.Quote(path)}");

    [Then(@"^bundle\.write wrote ""([^""]+)"" in the workspace with entries ""([^""]+)""$")]
    public void ThenBundleWriteWrote(string output, string entries)
    {
        var path = (string)AcceptanceBinding.Call(this.written!, "Value", "path")!;
        path.Should().Be(Path.Combine(this.workspace!, output));
        File.Exists(path).Should().BeTrue("BundleWriter wrote the archive on disk");
        Strings(AcceptanceBinding.Call(this.written!, "Value", "entries")).Should().Equal(List(entries));
    }

    [Then(@"^the bundle\.read capture is ok with modules ""([^""]+)"" and data (\{.*\})$")]
    public void ThenBundleReadIsOk(string modules, string data)
    {
        AcceptanceBinding.Call(this.read!, "Value", "ok").Should().Be(true, "error: {0}", Json(AcceptanceBinding.Call(this.read!, "Value", "error"), "error"));
        ((IEnumerable<string>)AcceptanceBinding.Get(this.read!, "Keys")!).Should().NotContain("error", "a read that succeeds has no error key");
        Strings(AcceptanceBinding.Call(this.read!, "Value", "modules")).Should().BeEquivalentTo(List(modules), "the read lists the module paths written");
        JsonNode.DeepEquals(Json(AcceptanceBinding.Call(this.read!, "Value", "data"), "data"), JsonNode.Parse(data)).Should().BeTrue("the read returns the data written");
        var manifest = Json(AcceptanceBinding.Call(this.read!, "Value", "manifest"), "manifest")!;
        manifest["revision"]!.GetValue<string>().Should().Be("r1");
        Strings(AcceptanceBinding.Call(this.read!, "Value", "warnings")).Should().BeEmpty();
    }

    // ---------------- Scenario: Signing fails loudly until PG-21 ----------------

    [Given(@"^a bundle\.sign step of ""([^""]+)"" with signing key ""([^""]+)""$")]
    public void GivenABundleSignStep(string path, string key) =>
        this.signYaml = $"path: {AcceptanceBinding.Quote(path)}\nsigningKey: {AcceptanceBinding.Quote(key)}";

    [When(@"^bundle\.sign runs$")]
    public void WhenBundleSignRuns()
    {
        try
        {
            this.signCapture = AcceptanceBinding.Handler("bundle.sign", AcceptanceBinding.FakeRequest("bundle.sign", this.signYaml!, this.run!, this.caseName!));
        }
        catch (Exception exception)
        {
            this.signFailure = exception;
        }
    }

    [Then(@"^the step fails with ActionException\.Failed carrying ""([^""]+)""$")]
    public void ThenTheStepFails(string message)
    {
        this.signFailure.Should().NotBeNull("bundle.sign fails until PG-21 (R-12)");
        AcceptanceBinding.IsActionException(this.signFailure!).Should().BeTrue("the failure is an ActionException, not a crash: {0}", this.signFailure);
        AcceptanceBinding.Get(this.signFailure!, "Reason").Should().Be(AcceptanceBinding.FailedReason, "the failure is ActionException.Failed");
        this.signFailure!.Message.Should().Be(message);
    }

    [Then(@"^no capture is produced and the workspace is still empty$")]
    public void ThenNoCapture()
    {
        this.signCapture.Should().BeNull("a failed step publishes nothing; never a fabricated { ok: false }");
        Directory.EnumerateFileSystemEntries(this.workspace!).Should().BeEmpty("bundle.sign writes no .signatures.json");
    }

    // ---------------- Scenario: The environment read check waits in PG-13 ----------------

    [Given(@"^the checked-out suites and ""([^""]+)""$")]
    public void GivenTheCheckedOutSuites(string stages)
    {
        var suites = Path.Combine(AcceptanceBinding.RepoRoot, "tests", "bdd", "suites");
        this.suiteFiles = [.. Directory.GetFiles(suites, "*.yml").Order(StringComparer.Ordinal)];
        this.suiteFiles.Should().NotBeEmpty();
        this.repoCases = [];
        foreach (var file in this.suiteFiles)
        {
            var root = AcceptanceBinding.Get(AcceptanceBinding.CallStatic("Bdd.Suite.Model.SuiteDocument", "Load", File.ReadAllText(file))!, "Value")!;
            foreach (var test in (IEnumerable)AcceptanceBinding.Call(root, "List", "tests")!)
            {
                this.repoCases.Add((
                    Path.GetFileName(file),
                    (IList)AcceptanceBinding.Call(test!, "List", "tags")!,
                    AcceptanceBinding.Call(test!, "List", "steps") as IList ?? Array.Empty<object>(),
                    (string)AcceptanceBinding.Call(test!, "Text", "name")!));
            }
        }

        this.stageLedger = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", Path.Combine(AcceptanceBinding.RepoRoot, stages.Replace('/', Path.DirectorySeparatorChar)))!;
    }

    [When(@"^""([^""]+)"" runs over the checked-out repository$")]
    public void WhenLedgerCheckRuns(string command)
    {
        command.Should().Be("suiterun ledger check");
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);
        this.ledgerExit = (int)AcceptanceBinding.CallStatic(
            "OpaNet.Acceptance.Ledger.LedgerCommand", "Run", new[] { "check", "--repo", AcceptanceBinding.RepoRoot }, (TextWriter)output, (TextWriter)error)!;
        this.ledgerOutput = output.ToString();
        this.ledgerError = error.ToString();
    }

    [Then(@"^the ledger check exits (\d+) with no errors$")]
    public void ThenTheLedgerCheckExits(int exit)
    {
        this.ledgerExit.Should().Be(exit, "{0}{1}", this.ledgerOutput, this.ledgerError);
        this.ledgerError.Should().BeEmpty();
        this.ledgerOutput.Should().Contain($"ledger check: {this.repoCases.Count} case(s) in {this.suiteFiles.Length} suite(s), 0 error(s)");
    }

    [Then(@"^BLT-038 carries a cli\.run step with env (\w+) = ""([^""]*)"" and one cli\.run step without env$")]
    public void ThenBlt038CarriesTheEnvSteps(string variable, string value)
    {
        var steps = this.Blt038().Steps.Cast<object>().Where(s => (AcceptanceBinding.Call(s, "Text", "action") as string) == "cli.run").ToList();
        steps.Should().HaveCount(2, "BLT-038 carries ES-4.02's two observable cli.run steps (D-21 (c))");

        var withEnv = steps.Where(s => AcceptanceBinding.Call(s, "Map", "env") is not null).ToList();
        withEnv.Should().ContainSingle();
        var env = AcceptanceBinding.Call(withEnv[0], "Map", "env")!;
        ((IEnumerable<string>)AcceptanceBinding.Get(env, "Keys")!).Should().Equal(variable);
        AcceptanceBinding.Call(env, "Value", variable).Should().Be(value);
        steps.Where(s => AcceptanceBinding.Call(s, "Map", "env") is null).Should().ContainSingle("the second run omits env");

        // Both run the same command that reads the variable.
        var commands = steps.Select(s => string.Join(' ', Strings(AcceptanceBinding.Call(s, "List", "args")))).Distinct().ToList();
        commands.Should().ContainSingle().Which.Should().Contain($"opa.runtime().env.{variable}");
    }

    [Then(@"^BLT-038 is still ""([^""]+)"" under ""([^""]+)""$")]
    public void ThenBlt038IsStillPending(string status, string stage)
    {
        var tags = Strings(this.Blt038().Tags);
        tags.Should().Contain(status).And.Contain(stage).And.NotContain("active");
        tags.Where(t => t.StartsWith("stage-", StringComparison.Ordinal)).Should().Equal(stage);
        var entry = this.Stage(stage);
        Strings(AcceptanceBinding.Get(entry, "Cases")).Should().Contain("BLT-038");
        AcceptanceBinding.Get(entry, "Status").Should().Be("open", "{0} is not closed while BLT-038 waits in it", stage);
    }

    [Then(@"^""([^""]+)"" owes (\d+), which still equals the number of cases carrying its tag$")]
    public void ThenTheStageOwes(string stage, int owes)
    {
        AcceptanceBinding.Get(this.Stage(stage), "Owes").Should().Be(owes, "the BLT-038 steps changed no tag (D-21 (c))");
        this.repoCases.Count(c => Strings(c.Tags).Contains(stage)).Should().Be(owes, "{0} owes the cases tagged with it", stage);
    }

    // ---------------- Helpers ----------------

    private static string Unescape(string text) => text.Replace("\\n", "\n", StringComparison.Ordinal);

    private static List<string> List(string text) => [.. text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];

    private static List<string> Strings(object? value) => value is IEnumerable items and not string ? items.Cast<object?>().Select(i => i?.ToString() ?? string.Empty).ToList() : [];

    // "authz/allow.rego" is "package authz\nallow if input.allow\n": one rule per module, named after the file.
    private static string Module(string path)
    {
        var package = Path.GetDirectoryName(path)!.Replace('\\', '/').Replace('/', '.');
        var rule = Path.GetFileNameWithoutExtension(path);
        Regex.IsMatch(rule, "^[a-z_]+$").Should().BeTrue("{0} names a rule", rule);
        return $"package {package}\n{rule} if input.{rule}\n";
    }

    private static JsonNode? Json(object? value, string name) =>
        value is null ? null : JsonNode.Parse((string)AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.JsonText", "Write", value, name)!);

    private (string Suite, IList Tags, IList Steps, string Name) Blt038()
    {
        var matches = this.repoCases.Where(c => Strings(c.Tags).Contains("BLT-038")).ToList();
        matches.Should().ContainSingle("one case carries BLT-038");
        matches[0].Suite.Should().Be("04-built-in-functions.yml");
        return matches[0];
    }

    private object Stage(string id) =>
        AcceptanceBinding.Call(this.stageLedger!, "Find", id) ?? throw new InvalidOperationException($"{id} is not in the stage ledger.");

    /// <summary>Starts a run whose case workspaces follow OPANET_E2E_FS_ROOT; fake cases never reach the acceptance journal.</summary>
    private void BeginCase(string name)
    {
        var variable = AcceptanceBinding.FsRootVariable;
        var value = Environment.GetEnvironmentVariable(variable);
        this.run = AcceptanceBinding.StartRun(n => n == variable ? value : null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");

        this.caseName = name;
        var begun = AcceptanceBinding.Handler("case.begin", AcceptanceBinding.FakeRequest("case.begin", string.Empty, this.run, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
        this.caseOpen = true;
    }

    private object EndCase()
    {
        this.caseOpen = false;
        return AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run!, this.caseName!))!;
    }

    /// <summary>Runs <paramref name="action"/> through the real handler and checks its capture against the catalog.</summary>
    private object Step(string action, string yaml)
    {
        var capture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!))!;
        var problems = Strings(AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", action, capture));

        // BundleDriver.Read by design leaves 'error' out of a read that succeeds, so 'ifCapture: read.error' skips (FUZ-005).
        if (action == "bundle.read" && AcceptanceBinding.Call(capture, "Value", "ok") is true)
        {
            problems.Remove("missing key 'error'");
        }

        problems.Should().BeEmpty("the capture of '{0}' matches actions.catalog.yaml", action);
        return capture;
    }

    private string NewWorkspace()
    {
        var path = (string)AcceptanceBinding.Call(this.Step("fixture.workspace", string.Empty), "Text", "path")!;
        Directory.Exists(path).Should().BeTrue();
        var root = AcceptanceBinding.Get(this.run!, "FsRoot") as string ?? Path.Combine(Path.GetTempPath(), TempDirFixture.RootDirectoryName);
        path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, PathComparison)
            .Should().BeTrue("{0} is a TempDirFixture under {1}", path, root);

        // Safety net only: if case.end never runs, the scenario still removes the directory.
        this.disposables.Add(new AcceptanceBinding.DeleteDirectory(path));
        return path;
    }
}
