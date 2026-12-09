// -----------------------------------------------------------------------
// <copyright file="H0GateRecoveryOutcomesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Xml.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// The TRX reader of <see cref="H0GateRecoverySteps"/>: DataRow display names carry their arguments, and an argument
/// with a '.' must neither collide with another row nor split the method name.
/// </summary>
[TestClass]
public sealed class H0GateRecoveryOutcomesTests
{
    [TestMethod]
    public void Outcomes_DataRowsWithPeriodsInTheirArguments_FoldIntoTheirMethod()
    {
        var trx = XDocument.Parse("""
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testId="a" testName="Rows (&quot;no fixture.workspace&quot;)" outcome="Passed" />
                <UnitTestResult testId="a" testName="Rows (&quot;bad fixture.workspace&quot;)" outcome="Failed" />
                <UnitTestResult testId="b" testName="Other (&quot;no fixture.workspace&quot;)" outcome="Passed" />
                <UnitTestResult testName="Ns.Cls.Loose (&quot;x.y&quot;)" outcome="Passed" />
              </Results>
              <TestDefinitions>
                <UnitTest id="a"><TestMethod className="Ns.Cls" name="Rows" /></UnitTest>
                <UnitTest id="b"><TestMethod className="Ns.Cls" name="Other" /></UnitTest>
              </TestDefinitions>
            </TestRun>
            """);

        var outcomes = H0GateRecoverySteps.Outcomes(trx);

        outcomes.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["Rows"] = "Failed",
            ["Other"] = "Passed",
            ["Loose"] = "Passed",
        });
    }
}
