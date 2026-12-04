// -----------------------------------------------------------------------
// <copyright file="TestFixturesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Reflection;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Behavior of the shared helpers in <c>OpaNet.TestFixtures</c>.
/// </summary>
[TestClass]
public sealed class TestFixturesTests
{
    [TestMethod]
    [TestCategory("service:local-fs")]
    public void TempDirFixture_CreatesDirectoryUnderOsTemp_AndDeletesItOnDispose()
    {
        string root;
        string file;
        using (var fixture = new TempDirFixture())
        {
            root = fixture.Path;
            file = fixture.WriteFile("a.rego", "package a\n");

            var expectedParent = Path.Combine(Path.GetTempPath(), TempDirFixture.RootDirectoryName);
            Path.GetDirectoryName(root).Should().Be(Path.TrimEndingDirectorySeparator(expectedParent));
            File.Exists(file).Should().BeTrue();
            File.ReadAllText(file).Should().Be("package a\n");
        }

        File.Exists(file).Should().BeFalse();
        Directory.Exists(root).Should().BeFalse();
    }

    [TestMethod]
    [TestCategory("service:local-fs")]
    public void TempDirFixture_RejectsPathsOutsideTheFixture()
    {
        using var fixture = new TempDirFixture();

        fixture.Invoking(f => f.Combine(Path.Combine("..", "escape.rego"))).Should().Throw<ArgumentException>();
        fixture.Invoking(f => f.Combine(Path.GetTempPath())).Should().Throw<ArgumentException>();
    }

    [TestMethod]
    public void EmbeddedResources_Open_MissingResource_ListsAvailableNames()
    {
        var act = () => EmbeddedResources.Open(Assembly.GetExecutingAssembly(), "does/not/exist");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*does/not/exist*workflows/build.yml*");
    }

    [TestMethod]
    public void SnapshotAssert_IgnoresLineEndingDifferences()
    {
        var act = () => SnapshotAssert.Matches("a\r\nb\r\n", "a\nb\n", "crlf");

        act.Should().NotThrow();
    }

    [TestMethod]
    public void SnapshotAssert_ReportsFirstDifferingLine()
    {
        var act = () => SnapshotAssert.Matches("a\nb\nc", "a\nx\nc", "sample");

        act.Should().Throw<AssertFailedException>()
            .WithMessage("*'sample'*line 2*expected: b*actual:   x*");
    }

    [TestMethod]
    public void SnapshotAssert_ReportsMissingTrailingLines()
    {
        var act = () => SnapshotAssert.Matches("a\nb", "a", "short");

        act.Should().Throw<AssertFailedException>().WithMessage("*line 2*<end of output>*");
    }

    [TestMethod]
    public void SnapshotAssert_MissingOutputLine_FailsEvenWhenSnapshotLineEqualsPlaceholder()
    {
        var act = () => SnapshotAssert.Matches("a\n<end of output>", "a", "missing-line");

        act.Should().Throw<AssertFailedException>().WithMessage("*'missing-line'*line 2*");
    }

    [TestMethod]
    public void SnapshotAssert_ExtraOutputLine_FailsEvenWhenOutputLineEqualsPlaceholder()
    {
        var act = () => SnapshotAssert.Matches("a", "a\n<end of snapshot>", "extra-line");

        act.Should().Throw<AssertFailedException>().WithMessage("*'extra-line'*line 2*");
    }
}
