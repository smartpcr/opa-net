// -----------------------------------------------------------------------
// <copyright file="CliFileSystemTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli.Tests;

using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;

/// <summary>A12b: <c>fmt -w</c> and <c>build</c> against the local file system through <see cref="PhysicalFileSystemView"/>.</summary>
[TestClass]
public sealed class CliFileSystemTests
{
    private const string Unformatted = "package a\nallow if { input.x == 1\n  input.y == 2 }\n";

    [TestMethod]
    public void FmtWrite_RewritesTheFileAndIsIdempotent()
    {
        using var dir = new TempDirFixture();
        var path = dir.WriteFile("a.rego", Unformatted);
        var expected = Formatter.Format(Parser.Instance.Parse(SourceText.From(Unformatted, "a.rego"), new ParserOptions(RegoVersion.V2)));

        Run(dir, "fmt", "-w", "a.rego").Exit.Should().Be(ExitCodes.Ok);
        var first = File.ReadAllBytes(path);
        Run(dir, "fmt", "-w", "a.rego").Exit.Should().Be(ExitCodes.Ok);

        expected.Should().NotBe(Unformatted);
        File.ReadAllText(path).Should().Be(expected);
        File.ReadAllBytes(path).Should().Equal(first);
    }

    [TestMethod]
    public void Build_WritesABundleThatEvaluatesLikeTheSourceDirectory()
    {
        using var dir = new TempDirFixture();
        dir.WriteFile("policy/authz.rego", "package authz\n\nallow if input.user in data.authz.admins\n");
        dir.WriteFile("policy/authz/data.json", "{\"admins\": [\"alice\"]}");
        dir.WriteFile("input.json", "{\"user\": \"alice\"}");

        var build = Run(dir, "build", "-b", "policy/", "-o", "bundle.tar.gz");
        var fromBundle = Run(dir, "eval", "-b", "bundle.tar.gz", "-i", "input.json", "data.authz.allow");
        var fromSource = Run(dir, "eval", "-d", "policy/", "-i", "input.json", "data.authz.allow");

        build.Exit.Should().Be(ExitCodes.Ok, build.StdErr);
        File.Exists(dir.Combine("bundle.tar.gz")).Should().BeTrue();
        fromBundle.Exit.Should().Be(ExitCodes.Ok, fromBundle.StdErr);
        fromBundle.StdOut.Should().Be(fromSource.StdOut).And.Contain("\"value\": true");
        ReadManifest(dir.Combine("bundle.tar.gz")).GetProperty("rego_version").GetInt32().Should().Be(2);
    }

    private static JsonElement ReadManifest(string archive)
    {
        using var gzip = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.Name.TrimStart('/') == ".manifest")
            {
                return JsonDocument.Parse(entry.DataStream!).RootElement.Clone();
            }
        }

        throw new AssertFailedException("bundle has no .manifest");
    }

    private static (int Exit, string StdOut, string StdErr) Run(TempDirFixture dir, params string[] args)
    {
        var console = new StringConsole();
        var exit = CliApp.Run(args, console, new PhysicalFileSystemView(dir.Path));
        return (exit, console.StdOut, console.StdErr);
    }
}
