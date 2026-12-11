// -----------------------------------------------------------------------
// <copyright file="WorkspaceApiTests.cs" company="Microsoft Corp.">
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

/// <summary>Stage 7.2 workspace endpoints over <see cref="FileSystemWorkspaceStore"/> (ETag, If-Match, confinement).</summary>
[TestClass]
public sealed class WorkspaceApiTests
{
    [TestMethod]
    public async Task Put_WithStaleETag_Returns412AndKeepsTheSecondWrite()
    {
        using var root = new TempDirFixture();
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();
        const string Url = "/api/v1/workspaces/w/files/authz.rego";

        using var first = await client.PutAsync(Url, Text("package authz\n\nallow := false\n"));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var etag1 = first.Headers.ETag!.Tag;

        using var second = await client.SendAsync(Put(Url, "package authz\n\nallow := true\n", etag1));
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        var etag2 = second.Headers.ETag!.Tag;
        etag2.Should().NotBe(etag1);

        using var stale = await client.SendAsync(Put(Url, "package authz\n\nallow := 42\n", etag1));
        stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        using var body = await EvalApiTests.ReadJsonAsync(stale);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_etag_mismatch");

        File.ReadAllText(root.Combine("w/authz.rego")).Should().Be("package authz\n\nallow := true\n");
        using var get = await client.GetAsync(Url);
        get.Headers.ETag!.Tag.Should().Be(etag2);
        (await get.Content.ReadAsStringAsync()).Should().Be("package authz\n\nallow := true\n");
    }

    [TestMethod]
    public async Task ListAndDelete_RoundTrip()
    {
        using var root = new TempDirFixture();
        root.WriteFile("w/lib/util.rego", "package lib\n");
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        (await client.GetStringAsync("/api/v1/workspaces")).Should().Contain("\"id\":\"w\"");
        (await client.GetStringAsync("/api/v1/workspaces/w/files")).Should().Contain("\"path\":\"lib/util.rego\"");

        using var stale = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/v1/workspaces/w/files/lib/util.rego")
        {
            Headers = { { "If-Match", "\"nope\"" } },
        });
        stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);

        using var deleted = await client.DeleteAsync("/api/v1/workspaces/w/files/lib/util.rego");
        deleted.StatusCode.Should().Be(HttpStatusCode.OK);
        File.Exists(root.Combine("w/lib/util.rego")).Should().BeFalse();
        (await client.GetAsync("/api/v1/workspaces/w/files/lib/util.rego")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task FileNameContainingPercent_RoundTripsThroughListGetPutDelete()
    {
        using var root = new TempDirFixture();
        root.WriteFile("w/a%41.rego", "package a\n");
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        (await client.GetStringAsync("/api/v1/workspaces/w/files")).Should().Contain("\"path\":\"a%41.rego\"");
        var url = "/api/v1/workspaces/w/files/" + Uri.EscapeDataString("a%41.rego");

        using var get = await client.GetAsync(url);
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        (await get.Content.ReadAsStringAsync()).Should().Be("package a\n");

        using var put = await client.SendAsync(Put(url, "package a\n\nallow := true\n", get.Headers.ETag!.Tag));
        put.StatusCode.Should().Be(HttpStatusCode.OK);
        File.ReadAllText(root.Combine("w/a%41.rego")).Should().Be("package a\n\nallow := true\n");
        File.Exists(root.Combine("w/aA.rego")).Should().BeFalse();

        using var deleted = await client.DeleteAsync(url);
        deleted.StatusCode.Should().Be(HttpStatusCode.OK);
        File.Exists(root.Combine("w/a%41.rego")).Should().BeFalse();
    }

    [TestMethod]
    [DataRow("/api/v1/workspaces/w/files/..%2Fescape.rego")]
    [DataRow("/api/v1/workspaces/w/files/a/..%2F..%2Fescape.rego")]
    [DataRow("/api/v1/workspaces/w/files/%2Fescape.rego")]
    [DataRow("/api/v1/workspaces/..%2Fw/files/escape.rego")]
    public async Task Put_PathOutsideRoot_Returns400AndCreatesNothing(string url)
    {
        using var parent = new TempDirFixture();
        var rootPath = Directory.CreateDirectory(Path.Combine(parent.Path, "root")).FullName;
        await using var factory = new DesignerHostFactory(settings: new Dictionary<string, string?> { [FileSystemWorkspaceStore.RootConfigurationKey] = rootPath });
        using var client = factory.CreateClient();

        using var response = await client.PutAsync(url, Text("package escape\n"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = await EvalApiTests.ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_invalid_path");
        Directory.EnumerateFiles(parent.Path, "escape.rego", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("con")]
    [DataRow("nul.rego")]
    [DataRow("Aux.tar.gz/lib.rego")]
    [DataRow("COM1.json")]
    [DataRow("lpt9/a.rego")]
    [DataRow("prn .rego")]
    public void ReservedWindowsDeviceName_IsRejectedAsFilePathAndWorkspaceId(string path)
    {
        var asPath = () => WorkspacePaths.NormalizeFilePath(path);
        asPath.Should().Throw<WorkspacePathException>().Which.Code.Should().Be("opanet_invalid_path");

        var id = path.Split('/')[0];
        var asId = () => WorkspacePaths.NormalizeWorkspaceId(id);
        asId.Should().Throw<WorkspacePathException>().Which.Code.Should().Be("opanet_invalid_path");
    }

    [TestMethod]
    [DataRow("console.rego")]
    [DataRow("com10.rego")]
    [DataRow("lpt.rego")]
    [DataRow("my.con")]
    public void NameMerelyResemblingADeviceName_IsAccepted(string path)
    {
        WorkspacePaths.NormalizeFilePath(path).Should().Be(path);
        WorkspacePaths.NormalizeWorkspaceId(path).Should().Be(path);
    }

    [TestMethod]
    public async Task Put_ReservedDeviceName_Returns400AndCreatesNothing()
    {
        using var root = new TempDirFixture();
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        using var response = await client.PutAsync("/api/v1/workspaces/w/files/nul.rego", Text("package nul\n"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = await EvalApiTests.ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_invalid_path");
        Directory.Exists(root.Combine("w")).Should().BeFalse();
    }

    [TestMethod]
    public async Task Put_UnderAParentThatIsAFile_Returns409AndKeepsTheFile()
    {
        using var root = new TempDirFixture();
        root.WriteFile("w/lib.rego", "package lib\n");
        await using var factory = CreateFactory(root);
        using var client = factory.CreateClient();

        using var response = await client.PutAsync("/api/v1/workspaces/w/files/lib.rego/x.rego", Text("package x\n"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var body = await EvalApiTests.ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_path_conflict");
        File.ReadAllText(root.Combine("w/lib.rego")).Should().Be("package lib\n");
    }

    [TestMethod]
    public async Task Store_RejectsSymlinkLeadingOutOfRoot()
    {
        using var parent = new TempDirFixture();
        var rootPath = Directory.CreateDirectory(Path.Combine(parent.Path, "root")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(parent.Path, "outside")).FullName;
        Directory.CreateDirectory(Path.Combine(rootPath, "w"));
        var link = Path.Combine(rootPath, "w", "link");
        if (OperatingSystem.IsWindows())
        {
            // Junctions need no symlink privilege and are reparse points with a LinkTarget, like symlinks.
            using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false })!;
            await mklink.WaitForExitAsync();
            mklink.ExitCode.Should().Be(0);
        }
        else
        {
            Directory.CreateSymbolicLink(link, outside);
        }

        try
        {
            var store = new FileSystemWorkspaceStore(rootPath);
            var act = () => store.WriteAsync("w", "link/escape.rego", "package escape\n", null, CancellationToken.None);

            (await act.Should().ThrowAsync<WorkspacePathException>()).Which.Code.Should().Be("opanet_invalid_path");
            File.Exists(Path.Combine(outside, "escape.rego")).Should().BeFalse();
        }
        finally
        {
            // Unlink before the fixture's recursive delete, which cannot traverse the junction.
            Directory.Delete(link);
        }
    }

    private static DesignerHostFactory CreateFactory(TempDirFixture root)
        => new(settings: new Dictionary<string, string?> { [FileSystemWorkspaceStore.RootConfigurationKey] = root.Path });

    private static StringContent Text(string content) => new(content, Encoding.UTF8, "text/plain");

    private static HttpRequestMessage Put(string url, string content, string ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = Text(content) };
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return request;
    }
}
