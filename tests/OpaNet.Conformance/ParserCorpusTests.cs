// -----------------------------------------------------------------------
// <copyright file="ParserCorpusTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

/// <summary>Stage 2.2 scenario A1 "lossless round trip" over every module of the embedded OPA corpus.</summary>
[TestClass]
public sealed class ParserCorpusTests
{
    [DataTestMethod]
    [DataRow(RegoVersion.V1)]
    [DataRow(RegoVersion.V2)]
    public void EveryCorpusModule_ParsesToATreeThatPrintsBackItsBytes(RegoVersion baseline)
    {
        var modules = ConformanceCorpus.Cases.SelectMany(c => c.Modules.Select(m => (c.Id, Module: m))).ToList();
        modules.Should().NotBeEmpty();

        var failures = new List<string>();
        foreach (var (id, module) in modules)
        {
            var bytes = Encoding.UTF8.GetBytes(module);
            var tree = Parser.Instance.Parse(SourceText.From(bytes), new ParserOptions(baseline));

            if (!Encoding.UTF8.GetBytes(tree.ToFullString()).AsSpan().SequenceEqual(bytes))
            {
                failures.Add($"{id}: printed tree differs from the module bytes");
            }
        }

        failures.Should().BeEmpty($"all {modules.Count} corpus modules must round-trip at {baseline}");
    }

    // The corpus is OPA 1.23.0's (v1 baseline; v2 modules import rego.v2). A module of a case that does not expect a
    // parse error must parse without diagnostics, so recovery is never what makes the round trip succeed.
    [TestMethod]
    public void CorpusModulesOfCasesWithoutParseErrors_ParseWithoutDiagnosticsAtV1()
    {
        var modules = ConformanceCorpus.Cases
            .Where(c => c.WantErrorCode != DiagnosticCodes.ParseError)
            .SelectMany(c => c.Modules.Select(m => (c.Id, Module: m)))
            .ToList();
        modules.Should().NotBeEmpty();

        var failures = new List<string>();
        foreach (var (id, module) in modules)
        {
            var tree = Parser.Instance.Parse(SourceText.From(module), new ParserOptions(RegoVersion.V1));
            if (tree.Diagnostics.Count > 0)
            {
                var first = tree.Diagnostics[0];
                failures.Add($"{id}: {first.Location?.Row}:{first.Location?.Col} {first.Message}");
            }
        }

        failures.Should().BeEmpty($"{modules.Count} corpus modules are valid OPA 1.23.0 syntax");
    }
}
