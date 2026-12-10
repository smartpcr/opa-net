// -----------------------------------------------------------------------
// <copyright file="HttpStubDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 5.1: <see cref="HttpStubDriver"/> through the <c>httpstub.*</c> handlers - parameters, error results, the
/// catalog's capture shape, the request journal, and the port released through <c>case.end</c>.
/// </summary>
[TestClass]
public sealed class HttpStubDriverTests
{
    private static readonly Dictionary<string, Func<ActionRequest, object?>> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = OpaNetActions.CaseBegin,
        ["case.end"] = OpaNetActions.CaseEnd,
        ["fixture.workspace"] = OpaNetActions.FixtureWorkspace,
        ["httpstub.start"] = OpaNetActions.HttpStubStart,
        ["httpstub.requests"] = OpaNetActions.HttpStubRequests,
        ["httpstub.update"] = OpaNetActions.HttpStubUpdate,
        ["engine.build"] = OpaNetActions.EngineBuild,
    };

    private TempDirFixture root = null!;
    private AcceptanceRun run = null!;

    [TestInitialize]
    public void Initialize()
    {
        this.root = new TempDirFixture();
        this.run = new AcceptanceRun(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "packages"), this.root.Path);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (!this.run.Cases.IsEmpty)
        {
            this.Step("case.end");
        }

        this.root.Dispose();
    }

    [TestMethod]
    public async Task Start_BindsLoopbackOnAnOsAssignedPort_JournalsRequests_AndCaseEndReleasesThePort()
    {
        this.Step("case.begin");
        var started = this.Step("httpstub.start", "routes: [ { method: GET, path: /v1/x, json: { a: 1 } } ]");
        var url = new Uri((string)started.Value("url")!);

        started.Value("name").Should().Be("stub");
        url.Host.Should().Be("127.0.0.1");
        url.Port.Should().BeGreaterThan(0, "the port was not configured; the OS assigned it");
        using (var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }))
        {
            for (var i = 1; i <= 2; i++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, "/v1/x"));
                request.Headers.Add("X-Call", i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                using var response = await client.SendAsync(request);
                response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
                (await response.Content.ReadAsStringAsync()).Should().Be("{\"a\":1}");
            }
        }

        var seen = this.Step("httpstub.requests");
        seen.Value("count").Should().Be(2L);
        var requests = ((List<object?>)seen.Value("requests")!).Cast<OrderedMap>().ToList();
        requests.Select(r => (r.Value("method"), r.Value("path"), ((OrderedMap)r.Value("headers")!).Value("X-Call")))
            .Should().Equal(("GET", "/v1/x", "1"), ("GET", "/v1/x", "2"));

        var end = this.Step("case.end");

        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
        await LoopbackHttpFixtureTests.AssertRefusedAsync(url.Port);
    }

    [TestMethod]
    public async Task Update_ReplacesTheRoutes_AndRequestsFiltersByPath()
    {
        this.Step("case.begin");
        var url = new Uri((string)this.Step("httpstub.start", "name: api\nroutes: [ { path: /a, sequence: [ { status: 503 }, { body: ok } ] } ]").Value("url")!);
        var handler = HttpStubDriver.ClientHandler(this.run.Cases.Values.Single(), "api")!;
        using var client = new HttpClient(handler, disposeHandler: false);

        var statuses = new List<HttpStatusCode> { (await client.GetAsync("http://bundles.example/a")).StatusCode, (await client.GetAsync("http://bundles.example/a")).StatusCode };
        this.Step("httpstub.update", "name: api\nroutes: [ { path: /a, status: '418' } ]").Value("ok").Should().Be(true);
        statuses.Add((await client.GetAsync("http://bundles.example/a")).StatusCode);
        statuses.Add((await client.GetAsync("http://bundles.example/b")).StatusCode);

        statuses.Should().Equal(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, (HttpStatusCode)418, HttpStatusCode.NotFound);
        var filtered = this.Step("httpstub.requests", "name: api\npath: /a");
        filtered.Value("count").Should().Be(3L);
        var first = ((List<object?>)filtered.Value("requests")!).Cast<OrderedMap>().First();
        first.Value("url").Should().Be("http://bundles.example/a", "services.http sends any URL to the stub and keeps its authority");
        first.Value("matched").Should().Be(true);
        HttpStubDriver.ClientHandler(this.run.Cases.Values.Single(), "other").Should().BeNull();
        url.Port.Should().BeGreaterThan(0);
    }

    // The only path from httpstub.start into the product: engine.build resolves services.http by name in this case and
    // hands the stub's handler to the engine's BuiltinServices. The product has no http.send yet (PG-12), so the request
    // goes through the handler the built engine holds, the one http.send will use. builtinPackages names all four
    // because the builder always registers them and a narrower list is refused.
    [TestMethod]
    public async Task EngineBuild_ServicesHttpStub_HandsTheEngineAHandlerThatReachesTheStub()
    {
        this.Step("case.begin");
        this.Step("httpstub.start", "routes: [ { method: GET, path: /x, status: 202, json: { a: 1 } } ]");

        this.Step("engine.build", "builtinPackages: [net, crypto, jsonschema, graphql]\nservices: { http: stub }").Value("ok").Should().Be(true);
        var engine = ((EngineEntry)this.run.Cases.Values.Single().Items[EngineEntry.KeyOf("default")]).Engine!;
        using (var client = new HttpClient(engine.ServicesHttp!, disposeHandler: false))
        {
            using var response = await client.GetAsync(new Uri("http://svc.test/x"));
            response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            (await response.Content.ReadAsStringAsync()).Should().Be("{\"a\":1}");
        }

        var requests = ((List<object?>)this.Step("httpstub.requests").Value("requests")!).Cast<OrderedMap>().ToList();
        requests.Should().ContainSingle().Which.Value("url").Should().Be("http://svc.test/x");
        ((List<object?>)this.Step("case.end").Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public async Task Tls_ServesTheWorkspaceCertificate()
    {
        this.Step("case.begin");
        var workspace = this.Step("fixture.workspace").Value("path") as string;
        WriteCertificate(workspace!);

        var url = (string)this.Step("httpstub.start", "tls: { cert: server.crt, key: server.key }\nroutes: [ { path: /x } ]").Value("url")!;
        using var client = new HttpClient(HttpStubDriver.ClientHandler(this.run.Cases.Values.Single(), "stub")!, disposeHandler: false);

        url.Should().StartWith("https://127.0.0.1:");
        (await client.GetAsync(new Uri(url + "/x"))).StatusCode.Should().Be(HttpStatusCode.OK);
        var entry = HttpStubDriver.EntryOf(this.run.Cases.Values.Single(), "stub")!;
        entry.Certificate!.Handle.Should().NotBe(IntPtr.Zero);

        ((List<object?>)this.Step("case.end").Value("leaks")!).Should().BeEmpty();

        entry.IsDisposed.Should().BeTrue();
        entry.Certificate.Handle.Should().Be(IntPtr.Zero, "the stub owns the certificate it loaded from 'tls' and releases it at case end");
        await LoopbackHttpFixtureTests.AssertRefusedAsync(new Uri(url).Port);
    }

    [TestMethod]
    public async Task Start_RefusedByTheResourceStack_RollsBackItsRegistration()
    {
        this.Step("case.begin");
        var certificates = Directory.CreateDirectory(Path.Combine(this.root.Path, "certs")).FullName;
        WriteCertificate(certificates);
        var context = this.run.Cases.Values.Single();
        await context.Resources.DisposeAllAsync();

        var tls = $"tls: {{ cert: '{Path.Combine(certificates, "server.crt")}', key: '{Path.Combine(certificates, "server.key")}' }}";
        this.Failing("httpstub.start", tls + "\nroutes: [ { path: /x } ]")
            .Message.Should().Contain("registered after the case's cleanup began");

        context.Items.Keys.Should().NotContain(k => k.StartsWith(HttpStubDriver.ItemPrefix, StringComparison.Ordinal), "the refused stub is not left behind");
        HttpStubDriver.EntryOf(context, "stub").Should().BeNull();
    }

    [TestMethod]
    public async Task Entry_DisposeAsync_ReleasesThePortAndTheCertificateItOwns()
    {
        var certificate = LoopbackHttpFixture.CreateCertificate();
        var fixture = await LoopbackHttpFixture.StartAsync(new LoopbackHttpOptions { Certificate = certificate });
        var entry = new HttpStubEntry("x", fixture, new Microsoft.Extensions.Time.Testing.FakeTimeProvider(), certificate);

        await entry.DisposeAsync();
        await entry.DisposeAsync();

        entry.IsDisposed.Should().BeTrue();
        certificate.Handle.Should().Be(IntPtr.Zero);
        await LoopbackHttpFixtureTests.AssertRefusedAsync(fixture.Port);
    }

    [TestMethod]
    [DataRow("routes: [ { path: /x, echoPath: true } ]", "parameter 'routes[0]' has unknown key(s) 'echoPath'")]
    [DataRow("routes: [ { path: x } ]", "parameter 'routes[0].path' must be a string starting with '/'")]
    [DataRow("routes: [ { path: /x, body: a, json: 1 } ]", "gives both 'body' and 'json'")]
    [DataRow("routes: [ { path: /x, status: 200, sequence: [ {} ] } ]", "gives 'sequence' and response keys")]
    [DataRow("routes: [ { path: /x, sequence: [] } ]", "'routes[0].sequence' must be a non-empty list")]
    [DataRow("routes: [ { path: /x, sequence: [ { path: /y } ] } ]", "'routes[0].sequence[0]' has unknown key(s) 'path'")]
    [DataRow("routes: [ { path: /x, status: 99 } ]", "'routes[0].status' is '99'")]
    [DataRow("routes: [ { path: /x, delayMs: -1 } ]", "'routes[0].delayMs' is '-1'")]
    [DataRow("routes: [ { path: /x, fault: hang } ]", "expected one of reset, timeout, truncated")]
    [DataRow("routes: [ { path: /x, fault: reset, abort: true } ]", "gives both 'abort' and 'fault'")]
    [DataRow("routes: [ { path: /x, headers: { X-A: [1] } } ]", "'routes[0].headers.X-A' is List")]
    [DataRow("routes: [ 1 ]", "'routes[0]' must be a route object")]
    [DataRow("tls: { cert: a.crt, key: a.key, clientCa: ca.crt }\nroutes: []", "parameter 'tls' has unknown key(s) 'clientCa'")]
    [DataRow("tls: { cert: /no/such.crt, key: /no/such.key }\nroutes: []", "parameter 'tls.cert'")]
    [DataRow("port: 8080\nroutes: []", "unknown parameter(s) 'port'")]
    public void Start_RejectsABadParameter(string yaml, string message)
    {
        this.Step("case.begin");

        this.Failing("httpstub.start", yaml).Message.Should().StartWith("httpstub.start:").And.Contain(message);
        this.run.Cases.Values.Single().Resources.Count.Should().Be(0);
    }

    [TestMethod]
    public void UnknownOrDuplicateStub_FailsTheStep()
    {
        this.Step("case.begin");
        this.Failing("httpstub.requests", "name: api").Message.Should().Contain("no httpstub named 'api' is running in this case");
        this.Failing("httpstub.update", "name: api\nroutes: []").Message.Should().Contain("no httpstub named 'api'");

        this.Step("httpstub.start", "name: api\nroutes: []");

        this.Failing("httpstub.start", "name: api\nroutes: []").Message.Should().Contain("an httpstub named 'api' is already running");
        this.run.Cases.Values.Single().Resources.Names.Should().Equal("httpstub api");
    }

    [TestMethod]
    public void Start_OutsideACase_Fails()
    {
        this.Failing("httpstub.start", "routes: []").Message.Should().StartWith("httpstub.start:");
    }

    private static void WriteCertificate(string workspace)
    {
        using var certificate = LoopbackHttpFixture.CreateCertificate();
        File.WriteAllText(Path.Combine(workspace, "server.crt"), certificate.ExportCertificatePem());
        using var key = certificate.GetECDsaPrivateKey()!;
        File.WriteAllText(Path.Combine(workspace, "server.key"), key.ExportPkcs8PrivateKeyPem());
    }

    private OrderedMap Step(string action, string yaml = "")
    {
        var capture = (OrderedMap)Handlers[action](FakeActionRequest.For(action, yaml, this.run))!;
        CatalogShape.AssertMatches(action, capture);
        return capture;
    }

    private ActionException Failing(string action, string yaml)
    {
        var act = () => Handlers[action](FakeActionRequest.For(action, yaml, this.run));
        var failure = act.Should().Throw<ActionException>().Which;
        failure.Reason.Should().Be("action");
        return failure;
    }
}
