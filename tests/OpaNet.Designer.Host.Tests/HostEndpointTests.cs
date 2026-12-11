// -----------------------------------------------------------------------
// <copyright file="HostEndpointTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Designer;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;

/// <summary>Stage 7.1 host basics: <c>/healthz</c>, loopback binding (D11) and the static designer bundle.</summary>
[TestClass]
public sealed class HostEndpointTests
{
    private const string IndexHtml = "<!doctype html><html><body><div id=\"root\"></div></body></html>";

    [TestMethod]
    public async Task Healthz_ReportsThePinnedOpaCapabilities()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/healthz");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("opaCapabilities").GetString().Should().Be("1.23.0");
        body.RootElement.GetProperty("status").GetString().Should().Be("ok");
        body.RootElement.GetProperty("version").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [TestMethod]
    public async Task DefaultConfiguration_BindsLoopbackOnly()
    {
        await using var factory = new DesignerHostFactory();

        var urls = factory.Services.GetRequiredService<IConfiguration>()[WebHostDefaults.ServerUrlsKey];

        urls.Should().Be(Program.DefaultUrls);
        new Uri(urls!).Host.Should().Be("127.0.0.1");
    }

    [TestMethod]
    public async Task DesignerAssets_AreServedWithTheSpaFallback()
    {
        using var webRoot = new TempDirFixture();
        webRoot.WriteFile("index.html", IndexHtml);
        webRoot.WriteFile("assets/app.js", "console.log('designer');\n");
        await using var factory = new DesignerHostFactory(webRootPath: webRoot.Path);
        using var client = factory.CreateClient();

        using var root = await client.GetAsync("/");
        using var script = await client.GetAsync("/assets/app.js");
        using var clientRoute = await client.GetAsync("/workspaces/w1");

        root.StatusCode.Should().Be(HttpStatusCode.OK);
        (await root.Content.ReadAsStringAsync()).Should().Be(IndexHtml);
        script.StatusCode.Should().Be(HttpStatusCode.OK);
        script.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
        clientRoute.StatusCode.Should().Be(HttpStatusCode.OK);
        (await clientRoute.Content.ReadAsStringAsync()).Should().Be(IndexHtml);
    }
}
