// -----------------------------------------------------------------------
// <copyright file="ConformanceCorpusLoadTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>
/// <see cref="ConformanceCorpus.Load(ConformanceSource)"/>: the <c>source</c> of a <c>conformance.run</c> step
/// loads the vendored <c>compilecases</c> and <c>scheduler</c> testdata and reports a missing case set by its
/// lower-case name.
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
    [DataRow(ConformanceSource.Authz, "authz")]
    public void Load_NotVendoredSource_ThrowsNamingTheSource(ConformanceSource source, string name)
    {
        var act = () => ConformanceCorpus.Load(source);

        act.Should().ThrowExactly<InvalidOperationException>()
            .Which.Message.Should().Contain($"conformance source '{name}' is not vendored");
    }

    [TestMethod]
    [DataRow(ConformanceSource.CompileCases)]
    [DataRow(ConformanceSource.Scheduler)]
    public void Load_VendoredSource_ReturnsAtLeastOneCase(ConformanceSource source)
    {
        var cases = ConformanceCorpus.Load(source);

        cases.Should().NotBeEmpty();
        cases.Select(c => c.Id).Should().OnlyHaveUniqueItems();
        ConformanceCorpus.Load(source).Should().BeSameAs(cases);
    }

    [TestMethod]
    public void Load_CompileCases_ProjectsEveryUpstreamCaseByCategory()
    {
        var all = CompileCaseLoader.LoadAll(typeof(ConformanceCorpus).Assembly);
        var cases = ConformanceCorpus.Load(ConformanceSource.CompileCases);

        all.Should().HaveCount(16);
        all.Select(c => c.File.Split('/')[0]).Distinct().Should().BeEquivalentTo(["imports", "print", "safety"]);
        all.Should().OnlyContain(c => c.Modules.Count > 0 && c.WantErrors.Count > 0);
        all.Single(c => c.Note == "imports/rego-v2-not-reported-unused").Strict.Should().BeTrue();
        all.Where(c => c.File.StartsWith("print/", StringComparison.Ordinal)).Should().OnlyContain(c => c.PrintStatements);
        all.Single(c => c.Note == "safety/unsafe-var-cascade-reports-root-cause").Exhaustive.Should().BeFalse();
        all.Single(c => c.Note == "print/undeclared-var-declared-by-some-reports-each-operand").WantErrors.Should().Equal(
            new CompileCaseError("test-0.rego", "rego_compile_error", 5, 8, "var x is undeclared"),
            new CompileCaseError("test-0.rego", "rego_compile_error", 5, 11, "var y is undeclared"));

        var first = cases.Single(c => c.Id == "imports/test-imports-rego-v2.yaml#imports/rego-v2-duplicate");
        first.WantErrorCode.Should().Be("rego_compile_error");
        first.WantError.Should().Be("import must not shadow import rego.v2");
        first.WantResult.Should().BeNull();
    }

    [TestMethod]
    public void Load_CompileCases_UnknownFieldFailsNamingTheFile()
    {
        var act = () => CompileCaseLoader.Load("x/test.yaml", "cases:\n- note: n\n  modules: [\"package p\"]\n  want_errors: [{code: c, message: m}]\n  query: q\n");

        act.Should().ThrowExactly<InvalidDataException>().Which.Message.Should().Be("x/test.yaml: case 0 has unknown field 'query'");
    }

    [TestMethod]
    public void Load_Scheduler_WantsTenWeightsOfTheUpstreamValue()
    {
        var scheduler = ConformanceCorpus.Load(ConformanceSource.Scheduler).Should().ContainSingle().Subject;

        scheduler.Id.Should().Be("scheduler_test.go#TestScheduler");
        scheduler.Query.Should().Be("x = data.opa.test.scheduler.fit");
        scheduler.Modules.Should().ContainSingle().Which.Should().Contain("package opa.test.scheduler");
        scheduler.Input.Should().BeOfType<RegoObject>().Which.Get("pod").Should().NotBeNull();
        scheduler.Data!.Get("nodes").Should().BeOfType<RegoObject>();
        var fit = scheduler.WantResult.Should().ContainSingle().Subject.Get("x").Should().BeOfType<RegoObject>().Subject;
        fit.Count.Should().Be(SchedulerCase.ExpectedNodeCount);
        fit.Keys.Should().NotContain(new RegoString("127.0.0.1"));
        fit.Values.Should().OnlyContain(w => w.ToString() == SchedulerCase.ExpectedWeight);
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
