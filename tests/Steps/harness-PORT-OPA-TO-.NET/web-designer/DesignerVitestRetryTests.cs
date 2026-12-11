// -----------------------------------------------------------------------
// <copyright file="DesignerVitestRetryTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// The rerun rule of <see cref="DesignerVitest"/>: only a run whose pool worker never started (no test collected, a
/// Vitest worker-start error printed) is rerun; a failed, skipped or uncollectable spec is reported as it is.
/// </summary>
[TestClass]
public sealed class DesignerVitestRetryTests
{
    private const string NoTestReport =
        """{"numTotalTests":0,"testResults":[{"assertionResults":[],"status":"failed","message":""}]}""";

    // As the default reporter prints it on Windows with colors on: the banner and the error name are styled.
    private const string StartTimeoutOutput =
        "\u001b[31m⎯⎯⎯⎯ Unhandled Errors ⎯⎯⎯⎯\u001b[39m\n\u001b[31m\u001b[1mError\u001b[22m: [vitest-pool]: Timeout starting forks runner.\u001b[39m\n"
        + "JSON report written to C:/tmp/report.json\n";

    [TestMethod]
    public void WorkerFailedToStart_NoTestCollectedAndAStartErrorPrinted_IsRetried()
    {
        DesignerVitest.WorkerFailedToStart(1, NoTestReport, StartTimeoutOutput).Should().BeTrue();
        DesignerVitest.WorkerFailedToStart(
            1,
            """{"numTotalTests":0,"testResults":[]}""",
            "Error: [vitest-pool]: Failed to start forks worker for test files C:/x/spec.e2e.test.tsx.").Should().BeTrue();
    }

    [TestMethod]
    [DataRow(1, """{"numTotalTests":1,"testResults":[{"assertionResults":[{"title":"t","status":"failed"}]}]}""", DisplayName = "assertion failed")]
    [DataRow(1, """{"numTotalTests":1,"testResults":[{"assertionResults":[{"title":"t","status":"skipped"}]}]}""", DisplayName = "test skipped")]
    [DataRow(1, """{"numTotalTests":0,"testResults":[{"assertionResults":[{"title":"t","status":"failed"}]}]}""", DisplayName = "an assertion ran")]
    [DataRow(0, NoTestReport, DisplayName = "exit 0")]
    [DataRow(1, null, DisplayName = "no report")]
    [DataRow(1, "{not json", DisplayName = "unreadable report")]
    public void WorkerFailedToStart_AnyTestRanOrNoReport_IsNotRetried(int exitCode, string? reportJson)
    {
        DesignerVitest.WorkerFailedToStart(exitCode, reportJson, StartTimeoutOutput).Should().BeFalse();
    }

    [TestMethod]
    public void WorkerFailedToStart_NoTestCollectedWithoutAStartError_IsNotRetried()
    {
        DesignerVitest.WorkerFailedToStart(
            1,
            NoTestReport,
            "Error: Failed to load url ./missing (resolved id: ./missing)\nJSON report written to C:/tmp/report.json\n").Should().BeFalse();
        DesignerVitest.WorkerFailedToStart(1, NoTestReport, "JSON report written to C:/tmp/report.json\n").Should().BeFalse();
    }
}
