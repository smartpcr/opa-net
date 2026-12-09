// -----------------------------------------------------------------------
// <copyright file="GeneratedSuitesRewriteTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Reflection;
using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// Proves the BddSuiteMsTest3Compatibility copies under <c>obj/&lt;cfg&gt;/net10.0/BddSuite.MsTest3/</c> equal the
/// generator's <c>BddSuite/*.g.cs</c> after exactly the three literal rewrites of AD-14, byte for byte, on every OS (D-15:
/// MSBuild on Unix used to turn the <c>\</c> of a <c>\"</c> escape into <c>/</c>): the two MSTest 3 rewrites and the
/// <c>BddSuiteRun.</c> to <c>ObservedSuiteRun.</c> redirect that gives generated runs their case identity (D-18).
/// </summary>
[TestClass]
public sealed class GeneratedSuitesRewriteTests
{
    private const string MsTest4DisplayName = ".TestMethod(DisplayName = ";
    private const string MsTest3DisplayName = ".TestMethod(";
    private const string MsTest4Property = "context.Properties.TryGetValue(name, out var value) ? value as string : null";
    private const string MsTest3Property = "context.Properties.Contains(name) ? context.Properties[name] as string : null";
    private const string UpstreamRun = "global::Bdd.Suite.Testing.BddSuiteRun.";
    private const string ObservedRun = "global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    [TestMethod]
    public void EveryMsTest3Copy_EqualsItsSourceAfterTheThreeRewrites()
    {
        var (sourceDirectory, copyDirectory) = Directories();
        var sources = RequireGeneratedFiles(sourceDirectory);
        var copies = RequireGeneratedFiles(copyDirectory);

        copies.Select(Path.GetFileName).Should().BeEquivalentTo(
            sources.Select(Path.GetFileName),
            "{0} holds one rewritten copy of each file in {1}",
            copyDirectory,
            sourceDirectory);

        foreach (var source in sources)
        {
            var copy = Path.Combine(copyDirectory, Path.GetFileName(source));
            var expected = Utf8NoBom.GetBytes(Rewrite(File.ReadAllText(source)));

            File.ReadAllBytes(copy).SequenceEqual(expected).Should().BeTrue(
                "{0} must equal {1} after the three AD-14 rewrites, byte for byte",
                copy,
                source);
        }
    }

    [TestMethod]
    public void NoMsTest3Copy_CallsTheUpstreamSuiteRun()
    {
        var (sourceDirectory, copyDirectory) = Directories();
        var copies = RequireGeneratedFiles(copyDirectory);

        RequireGeneratedFiles(sourceDirectory).Should().Contain(
            source => File.ReadAllText(source).Contains(UpstreamRun, StringComparison.Ordinal),
            "the generator calls {0}, which the third rewrite redirects; none found in {1}",
            UpstreamRun,
            sourceDirectory);
        copies.Should().NotContain(
            copy => File.ReadAllText(copy).Contains(UpstreamRun, StringComparison.Ordinal),
            "every generated run goes through ObservedSuiteRun, so case.begin gets its ActionRequest.Ref (D-18)");
        copies.Should().Contain(copy => File.ReadAllText(copy).Contains(ObservedRun, StringComparison.Ordinal));
    }

    [TestMethod]
    public void TheMsTest3Copies_ContainEscapedQuotes()
    {
        var (_, copyDirectory) = Directories();
        var copies = RequireGeneratedFiles(copyDirectory);

        copies.Should().Contain(
            copy => File.ReadAllText(copy).Contains("\\\"", StringComparison.Ordinal),
            "the byte comparison must cover the \\\" escapes MSBuild on Unix used to rewrite (D-15); none found in {0}",
            copyDirectory);
    }

    private static string Rewrite(string text) =>
        text.Replace(MsTest4DisplayName, MsTest3DisplayName, StringComparison.Ordinal)
            .Replace(MsTest4Property, MsTest3Property, StringComparison.Ordinal)
            .Replace(UpstreamRun, ObservedRun, StringComparison.Ordinal);

    private static (string Source, string Copy) Directories()
    {
        var configuration = typeof(GeneratedSuitesRewriteTests).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
        configuration.Should().NotBeNullOrWhiteSpace("the test assembly records the configuration it was built in");

        var intermediate = Path.Combine(
            AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory),
            "tests",
            "bdd",
            "bindings",
            "dotnet",
            "OpaNet.Acceptance.MsTest",
            "obj",
            configuration!,
            "net10.0");
        return (Path.Combine(intermediate, "BddSuite"), Path.Combine(intermediate, "BddSuite.MsTest3"));
    }

    private static string[] RequireGeneratedFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            Assert.Fail($"{directory} does not exist; build OpaNet.Acceptance.MsTest in this configuration first");
        }

        var files = Directory.GetFiles(directory, "*.g.cs").OrderBy(path => path, StringComparer.Ordinal).ToArray();
        if (files.Length == 0)
        {
            Assert.Fail($"{directory} holds no *.g.cs file; build OpaNet.Acceptance.MsTest in this configuration first");
        }

        return files;
    }
}
