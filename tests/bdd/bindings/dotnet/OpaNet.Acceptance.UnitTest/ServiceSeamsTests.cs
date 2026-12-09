// -----------------------------------------------------------------------
// <copyright file="ServiceSeamsTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Net;
using System.Net.Sockets;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NodaTime;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>
/// Stage 2.1: <see cref="ServiceSeams"/> turns a step's <c>services</c> into deterministic seams (ID-6, HC-8) and never
/// hands out the real clock, DNS or random source; case workspaces honour <c>OPANET_E2E_FS_ROOT</c> (F-11).
/// </summary>
[TestClass]
public sealed class ServiceSeamsTests
{
    [TestMethod]
    public async Task Clock_FixedInstant_NeverReadsTheRealClock()
    {
        var seams = Seams("clock: '2024-01-02T03:04:05Z'");
        var expected = Instant.FromUtc(2024, 1, 2, 3, 4, 5);

        var first = seams.Clock.GetCurrentInstant();
        await Task.Delay(TimeSpan.FromSeconds(1));
        var second = seams.Clock.GetCurrentInstant();

        first.Should().Be(expected);
        second.Should().Be(expected);
        seams.BuiltinServices.Clock.Should().BeSameAs(seams.Clock);
        seams.TimeProvider.GetUtcNow().Should().Be(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero));
    }

    [TestMethod]
    public void Clock_List_ReturnsEachInstantThenRepeatsTheLast()
    {
        var seams = Seams("clock: ['2024-01-01T00:00:00Z', '2024-01-01T00:00:01Z']");

        var reads = Enumerable.Range(0, 3).Select(_ => seams.Clock.GetCurrentInstant().ToUnixTimeSeconds()).ToArray();

        reads.Should().Equal(1704067200L, 1704067201L, 1704067201L);
    }

    [TestMethod]
    public void NoServices_UsesFixedDeterministicDefaults()
    {
        var seams = ServiceSeams.From(ServicesSpec.Parse(null, "engine.build.services"));
        var again = ServiceSeams.Default();

        seams.Clock.GetCurrentInstant().Should().Be(Instant.FromDateTimeOffset(ServiceSeams.DefaultInstant));
        seams.Clock.Should().BeOfType<ScriptedClock>();
        Enumerable.Range(0, 5).Select(_ => seams.Random.NextInt32(1000))
            .Should().Equal(Enumerable.Range(0, 5).Select(_ => again.Random.NextInt32(1000)));
        seams.DnsResolver.Should().BeNull();
        seams.Http.Should().BeNull();
        seams.PrintSink.Should().BeNull();
        seams.TimeProvider.GetUtcNow().Should().Be(ServiceSeams.DefaultInstant);
    }

    [TestMethod]
    public void Seed_MakesRandomnessRepeatable()
    {
        var a = Seams("seed: 7").Random;
        var b = Seams("seed: 7").Random;
        var c = Seams("seed: 8").Random;

        var first = Enumerable.Range(0, 8).Select(_ => a.NextInt32(1_000_000)).ToArray();

        first.Should().Equal(Enumerable.Range(0, 8).Select(_ => b.NextInt32(1_000_000)));
        first.Should().NotEqual(Enumerable.Range(0, 8).Select(_ => c.NextInt32(1_000_000)));
    }

    [TestMethod]
    public void Dns_AnswersFromTheMapOnly()
    {
        var seams = Seams("dns: { example.test: ['10.0.0.1', '::1'] }");

        seams.DnsResolver!.Resolve("EXAMPLE.test", CancellationToken.None).Should().Equal(IPAddress.Parse("10.0.0.1"), IPAddress.IPv6Loopback);
        var unknown = () => seams.DnsResolver.Resolve("other.test", CancellationToken.None);
        unknown.Should().Throw<SocketException>().Which.SocketErrorCode.Should().Be(SocketError.HostNotFound);
        seams.BuiltinServices.DnsResolver.Should().BeSameAs(seams.DnsResolver);
    }

    [TestMethod]
    public void PrintSink_CapturesLines()
    {
        var seams = Seams("printSink: true");

        seams.BuiltinServices.PrintSink!.Print(null, "hello");

        seams.PrintSink!.Lines.Should().Equal("hello");
    }

    [TestMethod]
    public void AdvanceTimeMs_MovesTheFakeTimeProvider()
    {
        var seams = Seams("timeProvider: fake\nadvanceTimeMs: 1500");

        seams.TimeProvider.GetUtcNow().Should().Be(ServiceSeams.DefaultInstant.AddMilliseconds(1500));
    }

    [TestMethod]
    public async Task Http_ScriptedRoutesAnswer_AndAnUnmatchedRequestFails()
    {
        var seams = Seams("http: { routes: [ { method: GET, path: /v1/x, status: 201, body: { ok: true } } ] }");
        using var client = new HttpClient(seams.Http!, disposeHandler: false);

        using var response = await client.GetAsync(new Uri("http://stub.test/v1/x"));
        var body = await response.Content.ReadAsStringAsync();
        var unmatched = () => client.GetAsync(new Uri("http://stub.test/other"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        body.Should().Be("{\"ok\":true}");
        await unmatched.Should().ThrowAsync<HttpRequestException>().WithMessage("*GET /other*");
    }

    [TestMethod]
    public void Http_StubName_ResolvesThroughTheCaseOrFails()
    {
        using var handler = new HttpClientHandler();
        var spec = Spec("http: api");

        ServiceSeams.From(spec, name => name == "api" ? handler : null).Http.Should().BeSameAs(handler);
        var missing = () => ServiceSeams.From(spec);
        missing.Should().Throw<ActionException>().WithMessage("*no httpstub named 'api'*");
    }

    [TestMethod]
    [DataRow("autoAdvance: true", "engine.build.services.autoAdvance: not supported*")]
    [DataRow("dns: { a.test: ['1.2.3.4'], sequence: true }", "engine.build.services.dns.sequence: *")]
    [DataRow("clock: yesterday", "engine.build.services.clock: 'yesterday' is not an ISO-8601 time*")]
    [DataRow("clock: '03:04:05'", "engine.build.services.clock: '03:04:05' is not an ISO-8601 time*")]
    [DataRow("clock: 'Jan 2'", "engine.build.services.clock: 'Jan 2' is not an ISO-8601 time*")]
    [DataRow("clock: '2024-01-02'", "engine.build.services.clock: '2024-01-02' is not an ISO-8601 time*")]
    [DataRow("clock: '2024-01-02T03:04:05'", "engine.build.services.clock: '2024-01-02T03:04:05' is not an ISO-8601 time*")]
    [DataRow("clock: ['2024-01-02T03:04:05Z', '2024-01-02 03:04:06Z']", "engine.build.services.clock[1]: *is not an ISO-8601 time*")]
    [DataRow("seed: 1.5", "engine.build.services.seed: Double '1.5' is not a 32-bit integer")]
    [DataRow("timeProvider: real", "engine.build.services.timeProvider: *")]
    [DataRow("http: { routes: [ { path: /x, delayMs: 5 } ] }", "engine.build.services.http.routes[0].delayMs: not supported*")]
    [DataRow("http: { routes: [ { method: 7, path: /x } ] }", "engine.build.services.http.routes[0].method: Int64 '7' is not an HTTP method*")]
    [DataRow("http: { routes: [ { method: '', path: /x } ] }", "engine.build.services.http.routes[0].method: *is not an HTTP method*")]
    [DataRow("http: { routes: [ { path: /x, headers: bad } ] }", "engine.build.services.http.routes[0].headers: String 'bad' is not a map*")]
    [DataRow("http: { routes: [ { path: /x, headers: [a] } ] }", "engine.build.services.http.routes[0].headers: *is not a map*")]
    [DataRow("http: { routes: [ { path: /x, headers: { X-A: 1 } } ] }", "engine.build.services.http.routes[0].headers.X-A: Int64 '1' is not a string header value")]
    public void UnknownKeysAndBadValues_FailTheStep(string yaml, string message)
    {
        var act = () => Spec(yaml);

        act.Should().Throw<ActionException>().WithMessage(message);
    }

    [TestMethod]
    public void Clock_OffsetAndFraction_AreNormalisedToUtc()
    {
        var spec = Spec("clock: ['2024-01-02T05:04:05.5+02:00', '2024-01-02T03:04:06Z']");

        spec.Clock.Should().Equal(
            new DateTimeOffset(2024, 1, 2, 3, 4, 5, 500, TimeSpan.Zero),
            new DateTimeOffset(2024, 1, 2, 3, 4, 6, TimeSpan.Zero));
        spec.Clock!.Select(c => c.Offset).Should().AllBeEquivalentTo(TimeSpan.Zero);
    }

    [TestMethod]
    public void Http_RouteMethodAndHeaders_AreParsedWhenWellTyped()
    {
        var route = Spec("http: { routes: [ { method: post, path: /x, headers: { X-A: a } } ] }").HttpRoutes!.Single();

        route.Method.Should().Be("POST");
        route.Headers.Should().ContainKey("x-a").WhoseValue.Should().Be("a");
    }

    [TestMethod]
    public void Workspace_RefusedAfterCleanupBegan_IsDeletedNotLeaked()
    {
        var root = Path.Combine(Path.GetTempPath(), "opanet-tests", "fs-root-" + Guid.NewGuid().ToString("N"));
        try
        {
            var environment = new Dictionary<string, string?> { [AcceptanceRun.FsRootVariable] = root };
            var run = AcceptanceRun.Start(new Dictionary<string, string>(), name => environment.GetValueOrDefault(name), AppContext.BaseDirectory);
            var context = run.Begin(CaseKey.From(FakeActionRequest.For("fs.write", run: run)));
            run.EndAsync(context.Key).GetAwaiter().GetResult();

            var late = () => run.CreateWorkspace(context);

            late.Should().Throw<ActionException>().WithMessage("*workspace not created*cleanup began*");
            Directory.Exists(root).Should().BeTrue();
            Directory.EnumerateFileSystemEntries(root).Should().BeEmpty("the refused workspace has no owner, so CreateWorkspace deletes it");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestMethod]
    public void Workspace_UnderFsRoot_IsDeletedWhenTheCaseEnds()
    {
        var root = Path.Combine(Path.GetTempPath(), "opanet-tests", "fs-root-" + Guid.NewGuid().ToString("N"));
        try
        {
            var environment = new Dictionary<string, string?> { [AcceptanceRun.FsRootVariable] = root };
            var run = AcceptanceRun.Start(new Dictionary<string, string>(), name => environment.GetValueOrDefault(name), AppContext.BaseDirectory);
            var request = FakeActionRequest.For("fs.write", run: run);
            var context = run.Begin(CaseKey.From(request));

            var workspace = run.CreateWorkspace(context);
            File.WriteAllText(workspace.Combine("a.rego"), "package a");

            run.FsRoot.Should().Be(Path.GetFullPath(root));
            workspace.Path.Should().StartWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar);
            Directory.Exists(workspace.Path).Should().BeTrue();

            run.EndAsync(context.Key).GetAwaiter().GetResult().Leaks.Should().BeEmpty();
            Directory.Exists(workspace.Path).Should().BeFalse();
            Directory.Exists(root).Should().BeTrue("the root belongs to whoever set OPANET_E2E_FS_ROOT");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Workspace_WithoutFsRoot_UsesTheSharedTempRoot()
    {
        var run = FakeActionRequest.NewRun();
        var context = run.Begin(CaseKey.From(FakeActionRequest.For("fs.write", run: run)));

        var workspace = run.CreateWorkspace(context);

        workspace.Path.Should().StartWith(Path.Combine(Path.GetTempPath(), OpaNet.TestFixtures.TempDirFixture.RootDirectoryName));
        run.EndAsync(context.Key).GetAwaiter().GetResult();
        Directory.Exists(workspace.Path).Should().BeFalse();
    }

    private static ServicesSpec Spec(string yaml) =>
        ServicesSpec.Parse((OrderedMap)SuiteDocument.Load(yaml).Value!, "engine.build.services");

    private static ServiceSeams Seams(string yaml) => ServiceSeams.From(Spec(yaml));
}
