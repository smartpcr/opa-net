// -----------------------------------------------------------------------
// <copyright file="LocalRequestGuardTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Designer;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;

/// <summary>DNS-rebinding and cross-site protection of the unauthenticated host (<see cref="LocalRequestGuard"/>).</summary>
[TestClass]
public sealed class LocalRequestGuardTests
{
    private const string Url = "/api/v1/workspaces/w/files/authz.rego";

    [TestMethod]
    [DataRow("evil.example")]
    [DataRow("evil.example:5000")]
    [DataRow("127.0.0.1.evil.example")]
    public async Task ForeignHost_IsRefusedAndWritesNothing(string host)
    {
        using var root = new TempDirFixture();
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        using var put = await client.SendAsync(Request(HttpMethod.Put, Url, host: host));
        using var health = await client.SendAsync(Request(HttpMethod.Get, "/healthz", host: host));

        put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        health.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        File.Exists(root.Combine("w/authz.rego")).Should().BeFalse();
    }

    [TestMethod]
    [DataRow("localhost")]
    [DataRow("127.0.0.1:5000")]
    [DataRow("[::1]:5000")]
    public async Task LoopbackHost_IsAccepted(string host)
    {
        using var root = new TempDirFixture();
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        using var put = await client.SendAsync(Request(HttpMethod.Put, Url, host: host));

        put.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [TestMethod]
    public async Task ConfiguredAllowedHosts_ReplacesTheLoopbackDefault()
    {
        await using var factory = new DesignerHostFactory(settings: new Dictionary<string, string?> { ["AllowedHosts"] = "designer.lab" });
        using var client = factory.CreateClient();

        using var allowed = await client.SendAsync(Request(HttpMethod.Get, "/healthz", host: "designer.lab"));
        using var loopback = await client.SendAsync(Request(HttpMethod.Get, "/healthz", host: "localhost"));

        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
        loopback.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    [DataRow("PUT", "http://evil.example")]
    [DataRow("DELETE", "http://evil.example")]
    [DataRow("PUT", "null")]
    [DataRow("PUT", "https://localhost")]
    [DataRow("PUT", "http://localhost:5173")]
    public async Task MutationFromForeignOrigin_Returns403AndChangesNothing(string method, string origin)
    {
        using var root = new TempDirFixture();
        root.WriteFile("w/authz.rego", "package authz\n");
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Request(new HttpMethod(method), Url, origin: origin));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var body = await EvalApiTests.ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_foreign_origin");
        File.ReadAllText(root.Combine("w/authz.rego")).Should().Be("package authz\n");
    }

    [TestMethod]
    public async Task EvalFromForeignOrigin_Returns403()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/eval")
        {
            Content = new StringContent("{\"query\":\"true\"}", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Origin", "http://evil.example");

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [TestMethod]
    public async Task LspUpgradeFromForeignOrigin_IsRefused()
    {
        await using var factory = new DesignerHostFactory();
        var client = factory.Server.CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Origin = "http://evil.example";
        var uri = new UriBuilder(factory.Server.BaseAddress) { Scheme = "ws", Path = "lsp" }.Uri;

        var connect = () => client.ConnectAsync(uri, CancellationToken.None);

        (await connect.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("403");
    }

    [TestMethod]
    public async Task ReadFromForeignOrigin_IsLeftToTheBrowserSameOriginPolicy()
    {
        using var root = new TempDirFixture();
        root.WriteFile("w/authz.rego", "package authz\n");
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Request(HttpMethod.Get, Url, origin: "http://evil.example"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task MutationFromOwnOrigin_IsAccepted()
    {
        using var root = new TempDirFixture();
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Request(HttpMethod.Put, Url, origin: "http://localhost"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        File.ReadAllText(root.Combine("w/authz.rego")).Should().Be("package authz\n");
    }

    private static DesignerHostFactory CreateFactory(TempDirFixture root)
        => new(settings: new Dictionary<string, string?> { [FileSystemWorkspaceStore.RootConfigurationKey] = root.Path });

    private static HttpRequestMessage Request(HttpMethod method, string url, string? host = null, string? origin = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (method == HttpMethod.Put)
        {
            request.Content = new StringContent("package authz\n", Encoding.UTF8, "text/plain");
        }

        if (host is not null)
        {
            request.Headers.Host = host;
        }

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        return request;
    }
}
