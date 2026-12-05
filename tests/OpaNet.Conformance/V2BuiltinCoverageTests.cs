// -----------------------------------------------------------------------
// <copyright file="V2BuiltinCoverageTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>
/// Stage 4.3 / architecture.md 2.3.1 v2 coverage rule: every builtin a discovered <c>import rego.v2</c> corpus file
/// needs, including the ones the compiler generates (<c>assign</c>, <c>eq</c>, <c>internal.member_2</c>,
/// <c>internal.print</c>, <c>internal.template_string</c>, ...), has an implementation in the default registry.
/// </summary>
[TestClass]
public sealed class V2BuiltinCoverageTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void EveryBuiltinReferencedByV2Files_IsRegistered()
    {
        var v2Files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases).ToHashSet(StringComparer.Ordinal);
        v2Files.Should().NotBeEmpty("the embedded corpus has modules importing rego.v2");
        var referenced = ReferencedBuiltins(ConformanceCorpus.Cases.Where(c => v2Files.Contains(c.File)));
        foreach (var name in referenced)
        {
            this.TestContext.WriteLine($"conformance.v2_builtin={name}");
        }

        // Not vacuous: v2 modules call operators and compiler-generated builtins.
        referenced.Should().Contain(["assign", "eq"]);
        Unregistered(referenced).Should().BeEmpty("every builtin a v2 corpus file references must have a registered implementation");
    }

    [TestMethod]
    public void BuiltinsCalledOnlyByTheQuery_AreChecked()
    {
        var testCase = new ConformanceCase
        {
            File = "synthetic.yaml",
            Index = 0,
            Id = "synthetic.yaml#query only",
            Note = "query only",
            Query = "x := upper(\"a\"); y := [z | z := crypto.sha256(x)]",
            Modules = ["package p\n\nq := 1\n"],
        };

        var referenced = ReferencedBuiltins([testCase]);

        referenced.Should().Contain(["upper", "crypto.sha256", "assign"]);
        Unregistered(referenced).Should().Equal("crypto.sha256");
    }

    [TestMethod]
    [DataRow("x := count(\"a\") with count as crypto.sha256", "package p\n\nq := 1\n")]
    [DataRow("data.p.q = x", "package p\n\nq := y if {\n\ty := count(\"a\") with count as crypto.sha256\n}\n")]
    public void BuiltinsUsedOnlyAsWithReplacements_AreChecked(string query, string module)
    {
        var testCase = new ConformanceCase
        {
            File = "synthetic.yaml",
            Index = 0,
            Id = "synthetic.yaml#with replacement",
            Note = "with replacement",
            Query = query,
            Modules = [module],
        };

        var referenced = ReferencedBuiltins([testCase]);

        referenced.Should().Contain(["count", "crypto.sha256"]);
        Unregistered(referenced).Should().Equal("crypto.sha256");
    }

    private static IEnumerable<string> Unregistered(IEnumerable<string> names) =>
        names.Where(n => !DefaultBuiltins.Registry.Contains(n));

    private static SortedSet<string> ReferencedBuiltins(IEnumerable<ConformanceCase> cases) => CaseBuiltins.Referenced(cases, requireQuery: true);
}
