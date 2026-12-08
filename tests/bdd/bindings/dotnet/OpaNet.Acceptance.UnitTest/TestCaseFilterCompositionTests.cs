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
/// gives the default, a filter with a <c>TestCategory</c> predicate replaces it, and any other filter is ANDed with
/// it. Runs on the gate: the only prerequisite is the <c>dotnet</c> host already running the tests (not ci-only, HC-9).
/// </summary>
[TestClass]
public sealed class TestCaseFilterCompositionTests
{
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestDefault = "TestCategory!=ci-only";
    private const string MsTestDefault = "TestCategory=active&TestCategory=gate";
    private const string GateFilter = "FullyQualifiedName!~CloudVsrDiscovery&FullyQualifiedName!~PostUpdateOperation";

    [TestMethod]
    [DataRow(UnitTestProject, UnitTestDefault)]
    [DataRow(MsTestProject, MsTestDefault)]
    public void NoFilter_AppliesTheProjectDefault(string project, string expected)
    {
        EvaluateFilter(project, commandLineFilter: null).Should().Be(expected);
    }

    [TestMethod]
    [DataRow(UnitTestProject, GateFilter, "(" + GateFilter + ")&" + UnitTestDefault)]
    [DataRow(MsTestProject, GateFilter, "(" + GateFilter + ")&" + MsTestDefault)]
    [DataRow(UnitTestProject, "FullyQualifiedName!~TestCategory", "(FullyQualifiedName!~TestCategory)&" + UnitTestDefault)]
    [DataRow(MsTestProject, "FullyQualifiedName!~TestCategory", "(FullyQualifiedName!~TestCategory)&" + MsTestDefault)]
    [DataRow(UnitTestProject, @"Name=a\|TestCategory=ci-only", @"(Name=a\|TestCategory=ci-only)&" + UnitTestDefault)]
    [DataRow(UnitTestProject, "Name~TestCategory|Name~Other", "(Name~TestCategory|Name~Other)&" + UnitTestDefault)]
    public void FilterWithoutCategoryPredicate_IsAndedWithTheDefault(string project, string filter, string expected)
    {
        EvaluateFilter(project, filter).Should().Be(expected);
    }

    [TestMethod]
    [DataRow(UnitTestProject, "TestCategory=ci-only")]
    [DataRow(UnitTestProject, "testcategory=ci-only")]
    [DataRow(UnitTestProject, "(TestCategory=ci-only)")]
    [DataRow(UnitTestProject, "FullyQualifiedName~Driver&TestCategory!=slow")]
    [DataRow(MsTestProject, "TestCategory=active&TestCategory=ci-only")]
    [DataRow(MsTestProject, "TestCategory=active&TestCategory=off-gate")]
    [DataRow(MsTestProject, "TestCategory=stage-h1&TestCategory=gate")]
    [DataRow(MsTestProject, "Name~par-002|TestCategory~REGO")]
    public void FilterWithCategoryPredicate_ReplacesTheDefault(string project, string filter)
    {
        EvaluateFilter(project, filter).Should().Be(filter);
    }

    private static string EvaluateFilter(string project, string? commandLineFilter)
    {
        var projectFile = Path.Combine(FindBindingsDirectory(), project, project + ".csproj");
        File.Exists(projectFile).Should().BeTrue($"the acceptance project {projectFile} exists");

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("msbuild");
        start.ArgumentList.Add(projectFile);
        start.ArgumentList.Add("-nologo");
        start.ArgumentList.Add("-getProperty:VSTestTestCaseFilter");
        if (commandLineFilter is not null)
        {
            start.ArgumentList.Add("-property:VSTestTestCaseFilter=" + commandLineFilter);
        }

        using var process = Process.Start(start)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit(TimeSpan.FromMinutes(2)).Should().BeTrue("dotnet msbuild evaluates a project in seconds");
        process.ExitCode.Should().Be(0, "dotnet msbuild evaluated {0}: {1}{2}", projectFile, stdout, stderr.Result);
        return stdout.Trim();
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
