// -----------------------------------------------------------------------
// <copyright file="TestCaseFilterCompositionTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Evaluates <c>VSTestTestCaseFilter</c> of both acceptance projects the way <c>dotnet test --filter</c> sets it (a
/// global property), against the rules of <c>tests/bdd/bindings/dotnet/AcceptanceTestCaseFilter.targets</c>: no filter
/// gives the default, a filter with a positive <c>TestCategory</c> predicate (<c>=</c> or <c>~</c>) replaces it, and
/// any other filter, including a category exclusion (<c>!=</c> or <c>!~</c>), is ANDed with it. Runs on the gate: the only prerequisite is the <c>dotnet</c> host already running the tests (not ci-only, HC-9).
/// </summary>
[TestClass]
public sealed class TestCaseFilterCompositionTests
{
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestDefault = "TestCategory!=ci-only";
    private const string MsTestDefault = "TestCategory=active&TestCategory=gate";
    private const string GateFilter = "FullyQualifiedName!~CloudVsrDiscovery&FullyQualifiedName!~PostUpdateOperation";

    private static readonly TimeSpan EvaluationDeadline = TimeSpan.FromMinutes(2);

    [TestMethod]
    [DataRow(UnitTestProject, UnitTestDefault)]
    [DataRow(MsTestProject, MsTestDefault)]
    public async Task NoFilter_AppliesTheProjectDefault(string project, string expected)
    {
        (await EvaluateFilterAsync(project, commandLineFilter: null)).Should().Be(expected);
    }

    [TestMethod]
    [DataRow(UnitTestProject, GateFilter, "(" + GateFilter + ")&" + UnitTestDefault)]
    [DataRow(MsTestProject, GateFilter, "(" + GateFilter + ")&" + MsTestDefault)]
    [DataRow(UnitTestProject, "FullyQualifiedName!~TestCategory", "(FullyQualifiedName!~TestCategory)&" + UnitTestDefault)]
    [DataRow(MsTestProject, "FullyQualifiedName!~TestCategory", "(FullyQualifiedName!~TestCategory)&" + MsTestDefault)]
    [DataRow(UnitTestProject, @"Name=a\|TestCategory=ci-only", @"(Name=a\|TestCategory=ci-only)&" + UnitTestDefault)]
    [DataRow(UnitTestProject, "Name~TestCategory|Name~Other", "(Name~TestCategory|Name~Other)&" + UnitTestDefault)]
    [DataRow(UnitTestProject, "FullyQualifiedName~Driver&TestCategory!=slow", "(FullyQualifiedName~Driver&TestCategory!=slow)&" + UnitTestDefault)]
    [DataRow(UnitTestProject, "TestCategory!=Integration", "(TestCategory!=Integration)&" + UnitTestDefault)]
    [DataRow(MsTestProject, "TestCategory!=slow", "(TestCategory!=slow)&" + MsTestDefault)]
    [DataRow(MsTestProject, "TestCategory !~ slow|(testcategory!=x)", "(TestCategory !~ slow|(testcategory!=x))&" + MsTestDefault)]
    public async Task FilterWithoutCategoryPredicate_IsAndedWithTheDefault(string project, string filter, string expected)
    {
        (await EvaluateFilterAsync(project, filter)).Should().Be(expected);
    }

    [TestMethod]
    [DataRow(UnitTestProject, "TestCategory=ci-only")]
    [DataRow(UnitTestProject, "testcategory=ci-only")]
    [DataRow(UnitTestProject, "(TestCategory=ci-only)")]
    [DataRow(UnitTestProject, "TestCategory=ci-only&TestCategory!=slow")]
    [DataRow(MsTestProject, "TestCategory=active&TestCategory=ci-only")]
    [DataRow(MsTestProject, "TestCategory=active&TestCategory=off-gate")]
    [DataRow(MsTestProject, "TestCategory=stage-h1&TestCategory=gate")]
    [DataRow(MsTestProject, "Name~par-002|TestCategory~REGO")]
    public async Task FilterWithCategoryPredicate_ReplacesTheDefault(string project, string filter)
    {
        (await EvaluateFilterAsync(project, filter)).Should().Be(filter);
    }

    private static async Task<string> EvaluateFilterAsync(string project, string? commandLineFilter)
    {
        var projectFile = Path.Combine(FindBindingsDirectory(), project, project + ".csproj");
        File.Exists(projectFile).Should().BeTrue($"the acceptance project {projectFile} exists");

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet");
        start.ArgumentList.Add("msbuild");
        start.ArgumentList.Add(projectFile);
        start.ArgumentList.Add("-nologo");
        start.ArgumentList.Add("-nodeReuse:false");
        start.ArgumentList.Add("-getProperty:VSTestTestCaseFilter");
        if (commandLineFilter is not null)
        {
            start.ArgumentList.Add("-property:VSTestTestCaseFilter=" + commandLineFilter);
        }

        var (exitCode, output, error) = await ChildProcess.RunAsync(start, EvaluationDeadline);
        exitCode.Should().Be(0, "dotnet msbuild evaluated {0}: {1}{2}", projectFile, output, error);
        return output.Trim();
    }
    private static string FindBindingsDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AcceptanceTestCaseFilter.targets")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            $"AcceptanceTestCaseFilter.targets not found above {AppContext.BaseDirectory}.");
    }
}
