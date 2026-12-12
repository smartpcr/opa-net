// -----------------------------------------------------------------------
// <copyright file="CliDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 4.2: <c>cli.run</c> over <c>CliApp.Run(args, CliRunContext)</c> in the product load context: the capture
/// shape, an in-memory and a workspace file view, exit codes as data, the injected <c>env</c>, <c>stdin</c>,
/// <c>services</c> and <c>customBuiltins</c>, and the parameters it refuses.
/// </summary>
[TestClass]
public sealed class CliDriverTests
{
    private const string Policy = "package p\n\nallow if true\n";

    [TestMethod]
    public void Run_InMemoryView_EvaluatesTheModuleWithExactlyTheCatalogKeys()
    {
        var (run, context) = Begin();
        var request = FakeActionRequest.For("cli.run", "args: [eval, --format, json, -d, p.rego, data.p.allow]", run);

        var capture = new CliDriver(context, ServiceSeams.Default())
            .Run(StepReader.For(request), new Dictionary<string, string> { ["p.rego"] = Policy });

        capture.Keys.Should().Equal(CaptureBuilder.For("cli.run").Keys);
        capture.Value("stderr").Should().Be(string.Empty);
        capture.Value("exitCode").Should().Be(0L);
        ExpressionValue(capture).Should().Be(true);
    }

    [TestMethod]
    public void Run_Workspace_ChecksTheFileThroughThePhysicalView()
    {
        using var temp = new TempDirFixture();
        File.WriteAllText(Path.Combine(temp.Path, "policy.rego"), Policy);
        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });

        var capture = Step(run, "args: [check, policy.rego]");

        capture.Value("exitCode").Should().Be(0L);
        capture.Value("stderr").Should().Be(string.Empty);
    }

    [TestMethod]
    public void Run_Cwd_ResolvesFilesBelowTheWorkspace()
    {
        using var temp = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        File.WriteAllText(Path.Combine(temp.Path, "src", "policy.rego"), Policy);
        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });

        Step(run, "args: [check, policy.rego]\ncwd: src").Value("exitCode").Should().Be(0L);
        var missing = () => Step(run, "args: [check, policy.rego]\ncwd: nowhere");

        missing.Should().Throw<ActionException>().Which.Message.Should().Contain("'cwd'").And.Contain("is not a folder");
    }

    // A failing command is data: the exit code and stderr are captured, and stdout that is not JSON leaves json null.
    [TestMethod]
    public void Run_FailingCommand_IsCapturedNotThrown()
    {
        var (run, _) = Begin();

        var capture = Step(run, "args: [check, missing.rego]");

        capture.Value("exitCode").Should().NotBe(0L);
        ((string)capture.Value("stderr")!).Should().NotBeEmpty();
        capture.Value("json").Should().BeNull();
    }

    // opa check --format json writes its report to stderr; stderrJson parses it, as json parses stdout.
    [TestMethod]
    public void Run_CheckJsonReport_IsParsedFromStderr()
    {
        var (run, context) = Begin();
        var request = FakeActionRequest.For("cli.run", "args: [check, --format, json, bad.rego]", run);

        var capture = new CliDriver(context, ServiceSeams.Default())
            .Run(StepReader.For(request), new Dictionary<string, string> { ["bad.rego"] = "package b\n\np if { x > 1 }\n" });

        capture.Value("exitCode").Should().Be(1L);
        capture.Value("json").Should().BeNull();
        var errors = (List<object?>)((OrderedMap)capture.Value("stderrJson")!).Value("errors")!;
        ((OrderedMap)errors[0]!).Value("code").Should().Be("rego_unsafe_var_error");
    }

    [TestMethod]
    public void Run_NonStringEnvValue_FailsTheStep()
    {
        var (run, _) = Begin();

        var act = () => Step(run, "args: [version]\nenv: { PORT: 8181 }");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("'env.PORT' must be a string");
    }

    [TestMethod]
    public void Run_HandsEnvStdinServicesAndBuiltinsToTheProduct()
    {
        var (run, context) = Begin();
        var product = new RecordingProduct();
        var request = FakeActionRequest.For(
            "cli.run",
            "args: [version]\nstdin: hello\nenv: { OPANET_PROBE: ctx }\nservices: { timeProvider: fake }\n"
                + "customBuiltins:\n  - { name: test.echo, decl: { args: [], result: boolean }, behavior: throw }",
            run);

        var capture = new CliDriver(context, ServiceSeams.Default(), product).Run(StepReader.For(request));

        var spec = product.Cli!;
        spec.Args.Should().Equal("version");
        spec.Stdin.Should().Be("hello");
        spec.Environment.Should().Equal(new Dictionary<string, string> { ["OPANET_PROBE"] = "ctx" });
        spec.WorkingDirectory.Should().BeNull();
        spec.Seams.TimeProvider.Should().NotBeSameAs(TimeProvider.System);
        spec.TestBuiltins!.Select(b => b.Name).Should().Equal("test.echo");
        spec.Probe.Should().NotBeNull();
        capture.Value("json").Should().BeOfType<OrderedMap>();
    }

    // services.http names an httpstub running in this case; the product gets a handler that reaches it. The CLI has no
    // http.send yet (PG-12), so the request goes through the handler the product receives, as http.send will.
    [TestMethod]
    [DataRow("probe")]
    [DataRow("{ stub: probe }")]
    public async Task Run_ServicesHttpNamesARunningStub_HandsTheProductAHandlerThatReachesIt(string http)
    {
        var run = FakeActionRequest.NewRun();
        OpaNetActions.CaseBegin(FakeActionRequest.For("case.begin", string.Empty, run));
        OpaNetActions.HttpStubStart(FakeActionRequest.For("httpstub.start", "name: probe\nroutes: [ { method: GET, path: /x, status: 202, body: hit } ]", run));
        var product = new RecordingProduct();
        var request = FakeActionRequest.For("cli.run", $"args: [version]\nservices: {{ http: {http} }}", run);

        new CliDriver(run.For(request), ServiceSeams.Default(), product).Run(StepReader.For(request));

        using (var client = new HttpClient(product.Cli!.Seams.Http!, disposeHandler: false))
        {
            using var response = await client.GetAsync(new Uri("http://svc.test/x"));
            response.StatusCode.Should().Be(System.Net.HttpStatusCode.Accepted);
            (await response.Content.ReadAsStringAsync()).Should().Be("hit");
        }

        var seen = (OrderedMap)OpaNetActions.HttpStubRequests(FakeActionRequest.For("httpstub.requests", "name: probe", run))!;
        seen.Value("count").Should().Be(1L);
        var end = (OrderedMap)OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run))!;
        ((IEnumerable<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Run_ServicesHttpNamesNoRunningStub_FailsTheStep()
    {
        var (run, _) = Begin();

        var act = () => Step(run, "args: [version]\nservices: { http: probe }");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("no httpstub named 'probe' is running in this case");
    }

    // D-17 (b): through the real handler, the custom builtin is registered and declared, so the compiler types it.
    [TestMethod]
    [DataRow("[eval, --format, json, 'test.echo()']")]
    [DataRow("[eval, --capabilities=caps.json, --format, json, 'test.echo()']")]
    public void Run_CustomBuiltin_IsDeclaredToTheCompiler(string args)
    {
        var (run, context) = Begin();
        var request = FakeActionRequest.For(
            "cli.run",
            $"args: {args}\ncustomBuiltins:\n  - {{ name: test.echo, decl: {{ args: [], result: boolean }}, behavior: return, returns: true }}",
            run);
        var files = new Dictionary<string, string> { ["caps.json"] = """{"builtins":[{"name":"eq","decl":{"type":"function","args":[{"type":"any"},{"type":"any"}],"result":{"type":"boolean"}}}]}""" };

        var capture = new CliDriver(context, ServiceSeams.Default()).Run(StepReader.For(request), files);

        capture.Value("stderr").Should().Be(string.Empty);
        capture.Value("exitCode").Should().Be(0L);
        ExpressionValue(capture).Should().Be(true);
    }

    // A capabilities value the product rejects is not rewritten: the product reports it. 'supported' is the harness's
    // name for an absent flag, not a value opanet accepts.
    [TestMethod]
    [DataRow("nowhere.json")]
    [DataRow("supported")]
    public void Run_CustomBuiltinWithAMissingCapabilitiesFile_LeavesTheErrorToTheProduct(string capabilities)
    {
        var (run, _) = Begin();

        var capture = Step(run, $"args: [eval, --capabilities, {capabilities}, 'test.echo()']\n"
            + "customBuiltins:\n  - { name: test.echo, decl: { args: [], result: boolean }, behavior: return, returns: true }");

        capture.Value("exitCode").Should().NotBe(0L);
        ((string)capture.Value("stderr")!).Should().Contain($"capabilities file '{capabilities}' was not found");
    }

    // Declaring a test builtin must not change how opanet resolves --capabilities: a query that does not call it gets
    // the product's own outcome, accepted or rejected, for every form the CLI resolves (Commands.LoadCapabilities).
    [TestMethod]
    [DataRow("--capabilities, supported")]
    [DataRow("--capabilities, nowhere.json")]
    [DataRow("--capabilities=caps.json")]
    [DataRow("--capabilities, v1.23.0")]
    [DataRow("--capabilities, vv1.23.0")]
    [DataRow("--capabilities=1.23.0")]
    public void Run_CustomBuiltin_KeepsTheProductsCapabilitiesOutcome(string capabilities)
    {
        var files = new Dictionary<string, string> { ["caps.json"] = """{"builtins":[]}""" };
        var args = $"args: [eval, {capabilities}, --format, json, 'true']";
        const string Builtins = "\ncustomBuiltins:\n  - { name: test.echo, decl: { args: [], result: boolean }, behavior: return, returns: true }";

        var plain = RunWith(args, files);
        var declared = RunWith(args + Builtins, files);

        declared.Value("exitCode").Should().Be(plain.Value("exitCode"));
        declared.Value("stdout").Should().Be(plain.Value("stdout"));
        declared.Value("stderr").Should().Be(plain.Value("stderr"));
    }

    // case.end owns the workspace: after a passing, a failing and a writing command, nothing holds a file open.
    [TestMethod]
    public void CaseEnd_AfterRuns_DeletesTheWorkspace()
    {
        using var root = new TempDirFixture();
        var run = FakeActionRequest.NewRun(root.Path);
        OpaNetActions.CaseBegin(FakeActionRequest.For("case.begin", string.Empty, run));
        var workspace = ((OrderedMap)OpaNetActions.FixtureWorkspace(FakeActionRequest.For("fixture.workspace", string.Empty, run))!).Text("path")!;
        Directory.CreateDirectory(Path.Combine(workspace, "policy"));
        File.WriteAllText(Path.Combine(workspace, "policy", "p.rego"), Policy);
        File.WriteAllText(Path.Combine(workspace, "broken.rego"), "package b\n\np if {\n");

        Step(run, "args: [check, policy/p.rego]").Value("exitCode").Should().Be(0L);
        Step(run, "args: [check, broken.rego]").Value("exitCode").Should().NotBe(0L);
        Step(run, "args: [build, -b, policy, -o, out.tar.gz]").Value("exitCode").Should().Be(0L);
        Step(run, "args: [eval, -b, out.tar.gz, --format, json, data.p.allow]").Value("exitCode").Should().Be(0L);
        foreach (var file in Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories))
        {
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
            }
        }

        var end = (OrderedMap)OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run))!;

        Directory.Exists(workspace).Should().BeFalse();
        ((IEnumerable<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    // A whole-string '${row.x}' substitution types its value; the command line still gets the text.
    [TestMethod]
    public void Run_ScalarArgs_AreTheirInvariantText()
    {
        var (run, context) = Begin();
        var product = new RecordingProduct();
        var request = FakeActionRequest.For("cli.run", "args: [parse, --rego-version, 1, 2.5, true]", run);

        new CliDriver(context, ServiceSeams.Default(), product).Run(StepReader.For(request));

        product.Cli!.Args.Should().Equal("parse", "--rego-version", "1", "2.5", "true");
    }

    [TestMethod]
    public void Run_WithoutArgs_FailsTheStep()
    {
        var (run, _) = Begin();

        var act = () => Step(run, "stdin: x");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("missing required parameter(s) 'args'");
    }

    private static object? ExpressionValue(OrderedMap capture)
    {
        var json = (OrderedMap)capture.Value("json")!;
        var result = (OrderedMap)((IList<object?>)json.Value("result")!)[0]!;
        var expression = (OrderedMap)((IList<object?>)result.Value("expressions")!)[0]!;
        return expression.Value("value");
    }

    private static (AcceptanceRun Run, AcceptanceCase Case) Begin()
    {
        var run = FakeActionRequest.NewRun();
        return (run, run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run))));
    }

    private static OrderedMap Step(AcceptanceRun run, string yaml) =>
        (OrderedMap)OpaNetActions.CliRun(FakeActionRequest.For("cli.run", yaml, run))!;

    private static OrderedMap RunWith(string yaml, Dictionary<string, string> files)
    {
        var (run, context) = Begin();
        return new CliDriver(context, ServiceSeams.Default()).Run(StepReader.For(FakeActionRequest.For("cli.run", yaml, run)), files);
    }

    private sealed class RecordingProduct : IProductHost
    {
        public CliSpec? Cli { get; private set; }

        public ParseOutcome Parse(ParseSpec spec) => throw new NotSupportedException();

        public FormatOutcome Format(FormatSpec spec) => throw new NotSupportedException();

        public CompileOutcome Compile(CompileSpec spec) => throw new NotSupportedException();

        public EngineBuildOutcome BuildEngine(EngineSpec spec) => throw new NotSupportedException();

        public CliOutcome RunCli(CliSpec spec)
        {
            this.Cli = spec;
            return new CliOutcome(0, "{\"version\":\"0\"}", string.Empty);
        }

        public BundlePackOutcome PackBundle(BundlePackSpec spec) => throw new NotSupportedException();

        public BundleFilesOutcome WriteBundleFiles(BundleFilesSpec spec) => throw new NotSupportedException();

        public BundleReadOutcome ReadBundle(BundleReadSpec spec) => throw new NotSupportedException();

        public IProductStore CreateStore(string dataJson) => throw new NotSupportedException();

        public ConformanceRunOutcome RunConformance(ConformanceRunSpec spec) => throw new NotSupportedException();

        public IProductDesignerHost StartDesignerHost(DesignerHostSpec spec) => throw new NotSupportedException();

        public FuzzRunOutcome RunFuzz(FuzzRunSpec spec) => throw new NotSupportedException();

        public IReadOnlyList<string> FuzzTargetNames => throw new NotSupportedException();

        public IReadOnlyList<FuzzProgram> GenerateFuzzPrograms(int seed, int count) => throw new NotSupportedException();
    }
}
