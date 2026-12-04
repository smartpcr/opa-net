// -----------------------------------------------------------------------
// <copyright file="ConformanceTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// The conformance gate (architecture.md S8, E2E-P1-08): one data row per corpus case, displayed as
/// <c>&lt;file&gt;#&lt;note&gt;</c>. Excluded, unsupported and not-ready cases are inconclusive; any other
/// non-passing case fails.
/// </summary>
[TestClass]
public sealed class ConformanceTests
{
    /// <summary>Gets one row per case; the row carries only the (serializable) case id.</summary>
    public static IEnumerable<object[]> Cases => ConformanceCorpus.Cases.Select(c => new object[] { c.Id });

    /// <summary>Display name of a row: the case id <c>&lt;file&gt;#&lt;note&gt;</c>.</summary>
    public static string DisplayName(MethodInfo method, object[] row) => (string)row[0];

    [TestMethod]
    [DynamicData(nameof(Cases), DynamicDataDisplayName = nameof(DisplayName))]
    public void Case(string id)
    {
        var outcome = ConformanceRunner.Run(ConformanceCorpus.ById[id], ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
        switch (outcome.Kind)
        {
            case ConformanceOutcomeKind.Passed:
                return;
            case ConformanceOutcomeKind.Failed:
                Assert.Fail(outcome.Message);
                return;
            default:
                Assert.Inconclusive(outcome.Message);
                return;
        }
    }
}
