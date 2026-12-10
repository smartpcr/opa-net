// -----------------------------------------------------------------------
// <copyright file="ConformanceCorpusLoadTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// <see cref="ConformanceCorpus.Load(ConformanceSource)"/>: the <c>source</c> of a <c>conformance.run</c> step
/// reports a missing case set by its lower-case name.
/// </summary>
[TestClass]
public sealed class ConformanceCorpusLoadTests
{
    [TestMethod]
    public void Load_Corpus_ReturnsTheSharedCases()
    {
        var cases = ConformanceCorpus.Load(ConformanceSource.Corpus);

        cases.Should().BeSameAs(ConformanceCorpus.Cases);
    }

    [TestMethod]
    [DataRow(ConformanceSource.CompileCases, "compilecases")]
    [DataRow(ConformanceSource.Scheduler, "scheduler")]
    [DataRow(ConformanceSource.Authz, "authz")]
    public void Load_NotVendoredSource_ThrowsNamingTheSource(ConformanceSource source, string name)
    {
        var act = () => ConformanceCorpus.Load(source);

        act.Should().ThrowExactly<InvalidOperationException>()
            .Which.Message.Should().Contain($"conformance source '{name}' is not vendored");
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(4)]
    [DataRow(99)]
    public void Load_UndefinedSource_ThrowsArgumentOutOfRange(int value)
    {
        var act = () => ConformanceCorpus.Load((ConformanceSource)value);

        act.Should().ThrowExactly<ArgumentOutOfRangeException>()
            .Which.ParamName.Should().Be("source");
    }
}
