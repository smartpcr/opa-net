// -----------------------------------------------------------------------
// <copyright file="CiOnlyFilterCanaryTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Proves the project filter <c>TestCategory!=ci-only</c> still applies on the gate (HC-9). The gate never sets
/// <c>OPANET_ACCEPTANCE_PROCESS</c>; only the <c>acceptance-process</c> job does, and it selects this class with
/// <c>--filter "TestCategory=ci-only"</c>. A gate filter that names no <c>TestCategory</c> (for example a
/// <c>FullyQualifiedName!~</c> exclusion) is ANDed with the default by the project, so it never selects this class.
/// If a plain or category-free <c>dotnet test OpaNet.sln</c> ever runs this test, the filter stopped working and the
/// gate fails here instead of silently running driver integration tests.
/// </summary>
[TestClass]
[TestCategory("ci-only")]
public sealed class CiOnlyFilterCanaryTests
{
    /// <summary>The environment variable only the <c>acceptance-process</c> job sets, to <c>1</c>.</summary>
    internal const string ProcessJobVariable = "OPANET_ACCEPTANCE_PROCESS";

    [TestMethod]
    public void CiOnlyTest_RunsOnlyInTheAcceptanceProcessJob()
    {
        var value = Environment.GetEnvironmentVariable(ProcessJobVariable);

        Assert.AreEqual(
            "1",
            value,
            $"A ci-only test ran without {ProcessJobVariable}=1: the VSTestTestCaseFilter 'TestCategory!=ci-only' of " +
            "OpaNet.Acceptance.UnitTest.csproj was not applied, so the gate would run driver integration tests that " +
            "need ./packages, a published host or a child process (tests/bdd/README.md).");
    }
}
