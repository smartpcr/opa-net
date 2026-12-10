// -----------------------------------------------------------------------
// <copyright file="loopback-http-fixture-and-stub-driverSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.Collections;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>loopback-http-fixture-and-stub-driver.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Network Host Telemetry and Store Actions H4", Stage 5.1 Loopback HTTP Fixture and Stub Driver). The real
/// <c>case.*</c> and <c>httpstub.*</c> handlers run in-process through <see cref="AcceptanceBinding"/>, loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder, so each stub is a real <c>LoopbackHttpFixture</c> (Kestrel on
/// <c>127.0.0.1:0</c>) that a real <see cref="HttpClient"/> reaches over loopback. Harness objects live in the binding's
/// load context and are read by reflection. <c>TestHygieneTests</c> is loaded from <c>OpaNet.Syntax.Tests</c>' output
/// folder and scans the checkout read-only.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class LoopbackHttpFixtureAndStubDriverSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_loopback_http_fixture_and_stub_driver";

    /// <summary>Bounds every handler call and HTTP exchange, so a hung stub fails the step instead of the run.</summary>
    private static readonly TimeSpan StepBudget = TimeSpan.FromSeconds(60);

    /// <summary>The <c>OpaNetActions</c> method behind each <c>httpstub.*</c> action (case.* go through <see cref="AcceptanceBinding.Handler"/>).</summary>
    private static readonly Dictionary<string, string> StubHandlers = new(StringComparer.Ordinal)
    {
        ["httpstub.start"] = "HttpStubStart",
        ["httpstub.requests"] = "HttpStubRequests",
        ["httpstub.update"] = "HttpStubUpdate",
    };

    private readonly IReqnrollOutputHelper output;

    private object? run;
    private string? caseName;
    private string? startYaml;
    private Uri? url;
    private object? entry;
    private object? requestsCapture;
    private object? endCapture;
    private List<(HttpStatusCode Status, string Body)> responses = [];
    private List<(string Method, Exception? Error)> hygieneOutcomes = [];

    public LoopbackHttpFixtureAndStubDriverSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private int Port => this.url!.Port;

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still stops its stubs and releases their ports.</summary>
    [AfterScenario]
    public void EndOpenCases()
    {
        if (this.run is not null && this.caseName is not null && ((IDictionary)AcceptanceBinding.Get(this.run, "Cases")!).Count > 0)
        {
            AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run, this.caseName));
        }
    }

    // ---------------- shared: run, case, stub and case.end ----------------

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action)
    {
        action.Should().Be("case.begin");
        this.run = AcceptanceBinding.StartRun(_ => null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        this.caseName = name;
        var begun = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
    }

    [Given("an {string} step with the one route {string} and no port anywhere in its parameters")]
    public void GivenAStartStep(string action, string route)
    {
        action.Should().Be("httpstub.start");
        this.startYaml = RouteYaml(route, json: null);
        this.startYaml.Should().NotContainEquivalentOf("port", "no step configures the port; the OS assigns it");
    }

    [Given("a stub started by {string} with the route {string} answering json {string}")]
    public void GivenAStubStarted(string action, string route, string json)
    {
        action.Should().Be("httpstub.start");
        this.startYaml = RouteYaml(route, json);
        this.WhenActionRuns(action);
    }

    [When("{string} runs")]
    public void WhenActionRuns(string action)
    {
        switch (action)
        {
            case "httpstub.start":
                var started = this.Step(action, this.startYaml!);
                AcceptanceBinding.Call(started, "Value", "name").Should().Be("stub");
                this.url = new Uri((string)AcceptanceBinding.Call(started, "Value", "url")!);
                this.entry = this.StubEntry("stub");
                this.output.WriteLine($"httpstub.start captured url {this.url}");
                break;
            case "httpstub.requests":
                this.requestsCapture = this.Step(action, string.Empty);
                break;
            case "case.end":
                this.endCapture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, this.caseName!))!;
                AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, this.endCapture);
                break;
            default:
                throw new InvalidOperationException($"No scenario of this feature runs '{action}'.");
        }
    }

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        action.Should().Be("case.end");
        this.WhenActionRuns(action);
        Strings(AcceptanceBinding.Call(this.endCapture!, "Value", "leaks")).Should().BeEmpty("nothing is still running at case end (HC-11)");
        this.ThenTheRunHoldsNoLiveCase();
    }

    [Then("the run holds no live case")]
    public void ThenTheRunHoldsNoLiveCase() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");

    // ---------------- Scenario: Stub binds only loopback on an OS-assigned port ----------------

    [Then("the captured url is {string} on host {string} with a non-zero port")]
    public void ThenTheCapturedUrl(string scheme, string host)
    {
        this.url!.Scheme.Should().Be(scheme);
        this.url.Host.Should().Be(host);
        this.url.HostNameType.Should().Be(UriHostNameType.IPv4);
        IPAddress.IsLoopback(IPAddress.Parse(this.url.Host)).Should().BeTrue();
        this.url.IsDefaultPort.Should().BeFalse("the url carries the port the OS assigned");
        this.Port.Should().BeInRange(1, IPEndPoint.MaxPort);
    }

    [Then("that port is the one the OS assigned to the stub's LoopbackHttpFixture")]
    public void ThenThePortIsTheFixturePort()
    {
        var fixture = AcceptanceBinding.Get(this.entry!, "Fixture")!;
        fixture.GetType().FullName.Should().Be("OpaNet.TestFixtures.LoopbackHttpFixture");
        AcceptanceBinding.Get(fixture, "Port").Should().Be(this.Port);
        ((Uri)AcceptanceBinding.Get(fixture, "BaseAddress")!).GetLeftPart(UriPartial.Authority)
            .Should().Be(this.url!.GetLeftPart(UriPartial.Authority), "the captured url is the address read back from the server");
    }

    [Then("the only TCP listener on that port is bound to {string}")]
    public void ThenTheOnlyListenerIsLoopback(string address)
    {
        var listeners = this.ListenersOnPort();
        listeners.Should().NotBeEmpty("the stub is listening on port {0}", this.Port);
        listeners.Select(l => l.Address).Should().AllBeEquivalentTo(IPAddress.Parse(address), "the fixture binds 127.0.0.1 only, never a wildcard or external address");
    }

    [Then("an {string} step that configures {string} fails naming the unknown parameter {string}")]
    public void ThenAStepConfiguringThePortFails(string action, string parameter, string named)
    {
        action.Should().Be("httpstub.start");
        var yaml = $"name: pinned\n{parameter}: 8080\nroutes: []";
        var act = () => this.Step(action, yaml);
        var failure = act.Should().Throw<Exception>().Which;
        AcceptanceBinding.IsActionException(failure).Should().BeTrue("{0} is refused as a step failure, not a crash: {1}", action, failure);
        failure.Message.Should().StartWith($"{action}:").And.Contain($"unknown parameter(s) '{named}'");
        this.StubEntryOrNull("pinned").Should().BeNull("a refused start leaves no stub behind");
    }

    // ---------------- Scenario: Requests are journaled ----------------

    [When("an HttpClient sends two {string} requests to {string} with header {string} set to {string} and then {string}")]
    public async Task WhenAnHttpClientSendsTwoRequests(string method, string path, string header, string first, string second)
    {
        using var budget = new CancellationTokenSource(StepBudget);
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, UseCookies = false });
        foreach (var value in new[] { first, second })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(this.url!, path));
            request.Headers.Add(header, value);
            using var response = await client.SendAsync(request, budget.Token);
            this.responses.Add((response.StatusCode, await response.Content.ReadAsStringAsync(budget.Token)));
        }
    }

    [Then("each request was answered {int} with body {string}")]
    public void ThenEachRequestWasAnswered(int status, string body) =>
        this.responses.Should().HaveCount(2).And.AllBeEquivalentTo(((HttpStatusCode)status, body));

    [Then("the capture has count {int} and returns both requests in order with method {string}, path {string} and header {string} {string} then {string}")]
    public void ThenTheJournalReturnsBothInOrder(int count, string method, string path, string header, string first, string second)
    {
        AcceptanceBinding.Call(this.requestsCapture!, "Value", "count").Should().Be((long)count);
        Requests(this.requestsCapture!)
            .Select(r => (AcceptanceBinding.Call(r, "Value", "method"), AcceptanceBinding.Call(r, "Value", "path"), Header(r, header)))
            .Should().Equal([(method, path, first), (method, path, second)], "the journal keeps arrival order with method, path and headers");
    }

    [Then("each journaled request carries the stub's authority as its {string} header and is marked matched")]
    public void ThenEachRequestCarriesTheAuthority(string header)
    {
        foreach (var request in Requests(this.requestsCapture!))
        {
            Header(request, header).Should().Be(this.url!.Authority);
            AcceptanceBinding.Call(request, "Value", "matched").Should().Be(true);
            AcceptanceBinding.Call(request, "Value", "cancelled").Should().Be(false);
        }
    }

    [Then("{string} with path {string} returns the same {int} requests and with path {string} returns none")]
    public void ThenFilteringByPath(string action, string path, int count, string other)
    {
        action.Should().Be("httpstub.requests");
        var filtered = this.Step(action, $"path: {path}");
        AcceptanceBinding.Call(filtered, "Value", "count").Should().Be((long)count);
        Requests(filtered).Select(r => Header(r, "X-Call"))
            .Should().Equal(Requests(this.requestsCapture!).Select(r => Header(r, "X-Call")));
        AcceptanceBinding.Call(this.Step(action, $"path: {other}"), "Value", "count").Should().Be(0L);
    }

    // ---------------- Scenario: Port is released at case end ----------------

    [Given("a new TCP connection to its port is accepted")]
    public async Task GivenANewConnectionIsAccepted()
    {
        using var budget = new CancellationTokenSource(StepBudget);
        using var probe = new TcpClient();
        await probe.ConnectAsync(IPAddress.Loopback, this.Port, budget.Token);
        probe.Connected.Should().BeTrue("the stub accepts connections while the case runs");
    }

    [Then("the {string} capture reports disposed {int} and leaks empty")]
    public void ThenTheCaseEndCaptureReports(string action, int disposed)
    {
        action.Should().Be("case.end");
        AcceptanceBinding.Call(this.endCapture!, "Value", "disposed").Should().Be((long)disposed, "the stub is the one resource on the case's ResourceStack");
        Strings(AcceptanceBinding.Call(this.endCapture!, "Value", "leaks")).Should().BeEmpty();
    }

    [Then("the stub's LoopbackHttpFixture is disposed")]
    public void ThenTheStubIsDisposed() =>
        AcceptanceBinding.Get(this.entry!, "IsDisposed").Should().Be(true, "case.end disposed the stub's entry, which stopped its server");

    [Then("a new TCP connection to its port is refused")]
    public async Task ThenANewConnectionIsRefused()
    {
        using var budget = new CancellationTokenSource(StepBudget);
        using var probe = new TcpClient();
        var act = async () => await probe.ConnectAsync(IPAddress.Loopback, this.Port, budget.Token);
        (await act.Should().ThrowAsync<SocketException>()).Which.SocketErrorCode.Should().Be(SocketError.ConnectionRefused);
    }

    [Then("no TCP listener remains on that port")]
    public void ThenNoListenerRemains() =>
        this.ListenersOnPort().Should().BeEmpty("case.end released port {0}", this.Port);

    // ---------------- Scenario: Socket binding is allowed only in the fixture ----------------

    [Given("the checked-out test sources that HygieneScanner reads, including {string} and {string}")]
    public void GivenTheCheckedOutSources(string fixture, string driver)
    {
        var files = HygieneScanner.SourceFiles(AcceptanceBinding.RepoRoot);
        files.Should().Contain([fixture, driver, "tests/Steps/harness-IMPLEMENT-E2E-USING-/network-host-telemetry-and-store-actions-h4/loopback-http-fixture-and-stub-driverSteps.cs"]);
        File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, fixture)).Should().Contain("IPAddress.Loopback, 0", "the fixture binds 127.0.0.1:0");
    }

    [When("TestHygieneTests runs every test method in-process from the built {string}")]
    public void WhenTestHygieneTestsRuns(string project)
    {
        var type = SyntaxTests.Load(project).GetTypes().Where(t => t.Name == "TestHygieneTests").Should().ContainSingle().Subject;
        this.hygieneOutcomes = RunTestClass(type);
        this.output.WriteLine($"TestHygieneTests ran {this.hygieneOutcomes.Count} test(s)");
    }

    [Then("every TestHygieneTests test method passes, including {string}")]
    public void ThenEveryHygieneTestPasses(string method)
    {
        this.hygieneOutcomes.Select(o => o.Method).Should().Contain([method, "EveryTestProject_IsHygienic", "EveryAllowListEntry_StillMatchesAFinding"]);
        this.hygieneOutcomes.Where(o => o.Error is not null)
            .Select(o => $"{o.Method}: {o.Error!.GetType().Name}: {o.Error.Message}")
            .Should().BeEmpty("TestHygieneTests passes on the checkout");
    }

    [Then("the committed allow-list's only {string} entry is {string}")]
    public void ThenTheOnlyAllowListEntry(string rule, string path)
    {
        rule.Should().Be(HygieneRules.SocketBind);
        AllowList().Where(e => e.Rule == rule).Select(e => e.Path).Should().Equal(path);
    }

    [Then("a strict HygieneScanner.Scan of the checkout finds {string} only in {string}")]
    public void ThenTheScanFindsTheBindOnlyInTheFixture(string rule, string path) =>
        HygieneScanner.Scan(AcceptanceBinding.RepoRoot, HygieneOptions.Strict)
            .Where(f => f.Rule == rule).Select(f => f.Path).Distinct().Should().Equal([path], "no other test source binds a socket");

    [Then("the probe source below is a {string} finding the allow-list excuses only at {string}")]
    public void ThenTheProbeIsExcusedOnlyInTheFixture(string rule, string path, string probe)
    {
        var options = new HygieneOptions { Allow = AllowList() };
        var elsewhere = "tests/OpaNet.E2E.Tests/BindProbe.cs";
        HygieneScanner.ScanSources([(elsewhere, probe)], HygieneOptions.Strict).Select(f => (f.Path, f.Rule)).Should().Equal([(elsewhere, rule)]);
        HygieneScanner.ScanSources([(elsewhere, probe)], options).Select(f => (f.Path, f.Rule))
            .Should().Equal([(elsewhere, rule)], "a bind outside the fixture is not excused");
        HygieneScanner.ScanSources([(path, probe)], options).Should().BeEmpty("the fixture is the one allow-listed bind");
    }

    // ---------------- helpers ----------------

    private static string RouteYaml(string route, string? json)
    {
        var parts = route.Split(' ', 2, StringSplitOptions.TrimEntries);
        parts.Should().HaveCount(2, "a route is '<METHOD> <path>'");
        var body = json is null ? string.Empty : $", json: {json}";
        return $"routes: [ {{ method: {parts[0]}, path: {parts[1]}{body} }} ]";
    }

    private static List<object> Requests(object capture) =>
        AcceptanceBinding.Call(capture, "Value", "requests").Should().BeAssignableTo<IEnumerable>().Which.Cast<object>().ToList();

    private static object? Header(object request, string name) =>
        AcceptanceBinding.Call(AcceptanceBinding.Call(request, "Value", "headers")!, "Value", name);

    private static List<string> Strings(object? list) =>
        list.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Select(item => item.Should().BeOfType<string>().Which).ToList();

    private static IReadOnlyList<HygieneAllowEntry> AllowList() =>
        HygieneScanner.ParseAllowList(File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, HygieneScanner.AllowListPath)));

    /// <summary>Runs each [TestMethod] (and DataRow) of an MSTest class on a fresh instance, as MSTest does.</summary>
    private static List<(string Method, Exception? Error)> RunTestClass(Type type)
    {
        type.GetCustomAttribute<TestClassAttribute>().Should().NotBeNull("{0} is an MSTest class sharing this process's MSTest framework", type.Name);
        var outcomes = new List<(string, Exception?)>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<TestMethodAttribute>() is not null)
            .OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            var rows = method.GetParameters().Length == 0 ? [[]] : method.GetCustomAttributes<DataRowAttribute>().Select(r => r.Data).ToArray();
            foreach (var row in rows)
            {
                Exception? error = null;
                try
                {
                    var instance = Activator.CreateInstance(type)!;
                    type.GetProperty("TestContext", BindingFlags.Public | BindingFlags.Instance)?.SetValue(instance, new LogTestContext());
                    method.Invoke(instance, row);
                }
                catch (TargetInvocationException exception) when (exception.InnerException is not null)
                {
                    error = exception.InnerException;
                }

                outcomes.Add((method.Name, error));
            }
        }

        return outcomes;
    }

    private List<IPEndPoint> ListenersOnPort() =>
        [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l => l.Port == this.Port)];

    private object StubEntry(string name) =>
        this.StubEntryOrNull(name) ?? throw new InvalidOperationException($"httpstub '{name}' is not in the case's items.");

    private object? StubEntryOrNull(string name)
    {
        var context = ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;
        var entry = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Drivers.HttpStubDriver", "EntryOf", context, name);
        entry?.GetType().FullName.Should().Be("OpaNet.Acceptance.Drivers.HttpStubEntry");
        return entry;
    }

    /// <summary>
    /// Runs an <c>httpstub.*</c> handler, which must be implemented, under <see cref="StepBudget"/> and checks its capture
    /// against the catalog. The wait is bounded here, so a handler that ignores its token fails the step.
    /// </summary>
    private object Step(string action, string yaml)
    {
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        var budget = new CancellationTokenSource(StepBudget);
        var request = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, this.run!, this.caseName!, budget.Token)!;
        var handler = Task.Run(() => AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", StubHandlers[action], request));
        var finished = Task.WhenAny(handler, Task.Delay(StepBudget + StepBudget)).GetAwaiter().GetResult() == handler;
        _ = handler.ContinueWith(_ => budget.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        finished.Should().BeTrue("{0} finished within its step budget", action);
        var capture = handler.GetAwaiter().GetResult()!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, capture);
        return capture;
    }

    /// <summary><c>OpaNet.Syntax.Tests</c>, loaded once per test run from its own output folder.</summary>
    private static class SyntaxTests
    {
        private static readonly Dictionary<string, Assembly> Loaded = new(StringComparer.Ordinal);

        public static Assembly Load(string project)
        {
            lock (Loaded)
            {
                if (!Loaded.TryGetValue(project, out var assembly))
                {
                    var configuration = typeof(LoopbackHttpFixtureAndStubDriverSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
                    var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
                    var path = Path.Combine(AcceptanceBinding.RepoRoot, "tests", project, "bin", configuration, targetFramework, $"{project}.dll");
                    File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference", project, configuration);
                    assembly = new SharedMsTestLoadContext(path).LoadFromAssemblyName(new AssemblyName(project));
                    Loaded[project] = assembly;
                }

                return assembly;
            }
        }
    }

    /// <summary>Resolves from the test project's deps.json, sharing only MSTest's framework so its attributes and TestContext match.</summary>
    private sealed class SharedMsTestLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Syntax.Tests.LoopbackHttpFixtureAndStubDriver")
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name?.StartsWith("Microsoft.VisualStudio.TestPlatform.TestFramework", StringComparison.Ordinal) == true)
            {
                return null;
            }

            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }

    /// <summary>A <see cref="TestContext"/> that keeps the log in memory.</summary>
    private sealed class LogTestContext : TestContext
    {
        private readonly StringBuilder log = new();
        private readonly Dictionary<string, object?> properties = new(StringComparer.Ordinal);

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
