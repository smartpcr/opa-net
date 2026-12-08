// -----------------------------------------------------------------------
// <copyright file="HeadShaTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Cli.Ledger;

/// <summary>
/// Stage 1.5, decision D-12: <see cref="HeadSha.Resolve"/> over an injected environment, file reader and git delegate
/// (in-process). On a <c>pull_request</c> run the head comes from the event payload, never the merge commit.
/// </summary>
[TestClass]
public sealed class HeadShaTests
{
    private const string EventPath = "/e.json";

    [TestMethod]
    public void PullRequestRun_ReturnsTheHeadFromTheEventFile_NotTheMergeCommit()
    {
        var env = PullRequestEnvironment();

        var sha = HeadSha.Resolve(
            Lookup(env),
            path => path == EventPath ? """{"pull_request":{"head":{"sha":"hhh111"}}}""" : null,
            () => "mmm000");

        sha.Should().Be("hhh111");
    }

    [TestMethod]
    [DataRow("{}")]
    [DataRow("""{"pull_request":{"head":{}}}""")]
    [DataRow("""{"pull_request":{"head":{"sha":""}}}""")]
    [DataRow("not json")]
    public void PullRequestRun_WithoutTheHeadField_ThrowsNamingTheEventFile(string payload)
    {
        var act = () => HeadSha.Resolve(Lookup(PullRequestEnvironment()), _ => payload, () => "mmm000");

        act.Should().Throw<InvalidOperationException>().WithMessage("*/e.json*");
    }

    [TestMethod]
    public void PullRequestRun_WithoutTheEventFile_ThrowsNamingTheEventFile()
    {
        var act = () => HeadSha.Resolve(Lookup(PullRequestEnvironment()), _ => null, () => "mmm000");

        act.Should().Throw<InvalidOperationException>().WithMessage("*/e.json*");
    }

    [TestMethod]
    public void PullRequestRun_WithoutTheEventPath_Throws()
    {
        var env = new Dictionary<string, string> { [HeadSha.EventNameVariable] = "pull_request", [HeadSha.ShaVariable] = "mmm000" };

        var act = () => HeadSha.Resolve(Lookup(env), _ => "{}", () => "mmm000");

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{HeadSha.EventPathVariable}*");
    }

    [TestMethod]
    public void PushRun_ReturnsGitHubSha_WithoutReadingTheEventFile()
    {
        var reads = 0;
        var env = new Dictionary<string, string>
        {
            [HeadSha.EventNameVariable] = "push",
            [HeadSha.ShaVariable] = "ppp222",
            [HeadSha.EventPathVariable] = EventPath,
        };

        var sha = HeadSha.Resolve(Lookup(env), _ => { reads++; return "{}"; }, () => "www333");

        sha.Should().Be("ppp222");
        reads.Should().Be(0);
    }

    [TestMethod]
    public void Workstation_ReturnsGitHead_WithoutReadingTheEventFile()
    {
        var reads = 0;

        var sha = HeadSha.Resolve(Lookup([]), _ => { reads++; return "{}"; }, () => "www333");

        sha.Should().Be("www333");
        reads.Should().Be(0);
    }

    [TestMethod]
    public void NoSource_ReturnsNull_WithoutReadingTheEventFile()
    {
        var reads = 0;

        var sha = HeadSha.Resolve(Lookup([]), _ => { reads++; return "{}"; }, () => null);

        sha.Should().BeNull();
        reads.Should().Be(0);
    }

    private static Dictionary<string, string> PullRequestEnvironment() => new()
    {
        [HeadSha.EventNameVariable] = "pull_request",
        [HeadSha.ShaVariable] = "mmm000",
        [HeadSha.EventPathVariable] = EventPath,
    };

    private static Func<string, string?> Lookup(Dictionary<string, string> env) =>
        name => env.TryGetValue(name, out var value) ? value : null;
}
