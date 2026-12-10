// -----------------------------------------------------------------------
// <copyright file="LoopbackHttpFixtureTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 5.1: <see cref="LoopbackHttpFixture"/> (service:loopback-http) - Kestrel in the test process on <c>127.0.0.1:0</c>,
/// the request journal, delays on a <see cref="FakeTimeProvider"/>, faults, TLS with a generated certificate, and the
/// port released on dispose.
/// </summary>
[TestClass]
public sealed class LoopbackHttpFixtureTests
{
    [TestMethod]
    public async Task StartAsync_BindsLoopbackOnAnOsAssignedPort_AndServesTheRoute()
    {
        await using var fixture = await Start(Route("GET", "/v1/x", new StubResponse(201, new Dictionary<string, string> { ["X-Stub"] = "yes" }, "hi"u8.ToArray())));
        using var client = Client(fixture);

        using var response = await client.GetAsync(new Uri(fixture.BaseAddress, "/v1/x"));

        fixture.BaseAddress.Host.Should().Be("127.0.0.1");
        fixture.Port.Should().BeGreaterThan(0);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.GetValues("X-Stub").Should().Equal("yes");
        (await response.Content.ReadAsStringAsync()).Should().Be("hi");
    }

    [TestMethod]
    public async Task Requests_AreJournaledInArrivalOrder_IncludingUnmatchedOnes()
    {
        await using var fixture = await Start(Route("GET", "/v1/x", new StubResponse()));
        using var client = Client(fixture);
        using var first = new HttpRequestMessage(HttpMethod.Get, new Uri(fixture.BaseAddress, "/v1/x?a=1"));
        first.Headers.Add("X-Trace", "one");
        (await client.SendAsync(first)).StatusCode.Should().Be(HttpStatusCode.OK, "a route without '?' matches any query");
        (await client.PostAsync(new Uri(fixture.BaseAddress, "/v1/x"), new StringContent("body"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var requests = fixture.Requests;

        requests.Select(r => (r.Method, r.Path, r.Query, r.Matched)).Should().Equal(("GET", "/v1/x", "?a=1", true), ("POST", "/v1/x", string.Empty, false));
        requests[0].Headers["X-Trace"].Should().Be("one");
        requests[0].Url.Should().Be(new Uri(fixture.BaseAddress, "/v1/x?a=1").ToString());
        Encoding.UTF8.GetString(requests[1].Body).Should().Be("body");
    }

    [TestMethod]
    public async Task Sequence_RepeatsItsLastResponse_AndReplaceRoutesStartsOver()
    {
        await using var fixture = await Start(Route(null, "/s", new StubResponse(500), new StubResponse(200)));
        using var client = Client(fixture);
        var uri = new Uri(fixture.BaseAddress, "/s");

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await client.GetAsync(uri)).StatusCode);
        }

        fixture.ReplaceRoutes([Route(null, "/s", new StubResponse(204), new StubResponse(202))]);
        statuses.Add((await client.GetAsync(uri)).StatusCode);

        statuses.Should().Equal(HttpStatusCode.InternalServerError, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NoContent);
    }

    [TestMethod]
    public async Task Delay_WaitsOnTheFakeTimeProvider_NotTheRealClock()
    {
        var time = new FakeTimeProvider();
        await using var fixture = await Start(time, Route("GET", "/slow", new StubResponse(Delay: TimeSpan.FromHours(1))));
        using var client = Client(fixture);

        var pending = client.GetAsync(new Uri(fixture.BaseAddress, "/slow"));
        await WaitUntil(() => fixture.Requests.Count == 1);
        pending.IsCompleted.Should().BeFalse("an hour of fake time has not passed");
        while (!pending.IsCompleted)
        {
            time.Advance(TimeSpan.FromHours(1));
            await Task.WhenAny(pending, Task.Delay(10));
        }

        (await pending).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    [DataRow(StubFault.Reset, 64)]
    [DataRow(StubFault.Truncated, 64)]
    [DataRow(StubFault.Truncated, 1)]
    [DataRow(StubFault.Truncated, 0)]
    public async Task Fault_FailsTheClientRequest(StubFault fault, int bodyLength)
    {
        await using var fixture = await Start(Route("GET", "/f", new StubResponse(Body: new byte[bodyLength], Fault: fault)));
        using var client = Client(fixture);

        var act = () => client.GetAsync(new Uri(fixture.BaseAddress, "/f"));

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [TestMethod]
    public async Task TimeoutFault_NeverAnswers_AndRecordsTheClientGivingUp()
    {
        await using var fixture = await Start(Route("GET", "/t", new StubResponse(Fault: StubFault.Timeout)));
        using var client = Client(fixture);
        using var cancel = new CancellationTokenSource();

        var pending = client.GetAsync(new Uri(fixture.BaseAddress, "/t"), cancel.Token);
        await WaitUntil(() => fixture.Requests.Count == 1);
        await cancel.CancelAsync();

        await ((Func<Task>)(() => pending)).Should().ThrowAsync<TaskCanceledException>();
        await WaitUntil(() => fixture.ActiveRequests == 0);
        fixture.Requests.Single().Cancelled.Should().BeTrue();
    }

    [TestMethod]
    public async Task Tls_ServesTheGeneratedCertificate_ToThePinnedClientHandler_ForAnyUrl()
    {
        using var certificate = LoopbackHttpFixture.CreateCertificate();
        await using var fixture = await LoopbackHttpFixture.StartAsync(new LoopbackHttpOptions
        {
            Routes = [Route("GET", "/v1/data", new StubResponse(Body: "{}"u8.ToArray()))],
            Certificate = certificate,
        });
        using var client = new HttpClient(fixture.CreateClientHandler(), disposeHandler: false);

        using var response = await client.GetAsync(new Uri("https://policy.example/v1/data"));

        fixture.BaseAddress.Scheme.Should().Be("https");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        fixture.Requests.Single().Url.Should().Be("https://policy.example/v1/data", "the Host header keeps the authority the caller used");
        await fixture.DisposeAsync();
        certificate.Handle.Should().NotBe(IntPtr.Zero, "the caller owns a certificate it passes in; the fixture does not dispose it");
    }

    [TestMethod]
    public async Task OverlappingRequests_AreJournaledAndServedInArrivalOrder_NotBodyCompletionOrder()
    {
        await using var fixture = await Start(Route("POST", "/u", new StubResponse(201), new StubResponse(202)));
        using var client = Client(fixture);
        var uri = new Uri(fixture.BaseAddress, "/u");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var slow = client.PostAsync(uri, new HeldContent("first-"u8.ToArray(), "upload"u8.ToArray(), release.Task));
        await WaitUntil(() => fixture.Requests.Count == 1);
        fixture.Requests[0].Body.Should().BeEmpty("the slow upload's body has not fully arrived");
        using var fast = await client.PostAsync(uri, new StringContent("second"));
        release.SetResult();
        using var slowResponse = await slow;

        slowResponse.StatusCode.Should().Be(HttpStatusCode.Created, "the slow upload arrived first, so it takes the first response");
        fast.StatusCode.Should().Be(HttpStatusCode.Accepted);
        fixture.Requests.Select(r => Encoding.UTF8.GetString(r.Body)).Should().Equal("first-upload", "second");
    }

    [TestMethod]
    public async Task DisposeAsync_CancelsWaitingRequests_AndReleasesThePort()
    {
        var fixture = await Start(Route("GET", "/t", new StubResponse(Fault: StubFault.Timeout)));
        using var client = Client(fixture);
        var pending = client.GetAsync(new Uri(fixture.BaseAddress, "/t"));
        await WaitUntil(() => fixture.Requests.Count == 1);

        await fixture.DisposeAsync();

        fixture.ActiveRequests.Should().Be(0);
        fixture.Requests.Single().Cancelled.Should().BeTrue();
        await ((Func<Task>)(() => pending)).Should().ThrowAsync<HttpRequestException>();
        await AssertRefusedAsync(fixture.Port);
    }

    /// <summary>Asserts that nothing listens on <paramref name="port"/> of 127.0.0.1 any more.</summary>
    internal static async Task AssertRefusedAsync(int port)
    {
        using var probe = new TcpClient();
        var act = () => probe.ConnectAsync(IPAddress.Loopback, port);
        (await act.Should().ThrowAsync<SocketException>()).Which.SocketErrorCode.Should().Be(SocketError.ConnectionRefused);
    }

    /// <summary>Polls <paramref name="condition"/> for up to ten seconds.</summary>
    internal static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        condition().Should().BeTrue("the condition should hold within ten seconds");
    }

    private static StubRoute Route(string? method, string path, params StubResponse[] responses) => new(method, path, responses);

    private static Task<LoopbackHttpFixture> Start(params StubRoute[] routes) => Start(new FakeTimeProvider(), routes);

    private static Task<LoopbackHttpFixture> Start(TimeProvider time, params StubRoute[] routes) =>
        LoopbackHttpFixture.StartAsync(new LoopbackHttpOptions { Routes = routes, TimeProvider = time });

    private static HttpClient Client(LoopbackHttpFixture fixture) => new(fixture.CreateClientHandler(), disposeHandler: false);

    // A chunked body that sends its head, then holds the rest until released.
    private sealed class HeldContent(byte[] head, byte[] tail, Task release) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(head);
            await stream.FlushAsync();
            await release;
            await stream.WriteAsync(tail);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }
}
