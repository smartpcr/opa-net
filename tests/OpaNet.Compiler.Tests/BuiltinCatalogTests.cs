// -----------------------------------------------------------------------
// <copyright file="BuiltinCatalogTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Compiler.Tests;

using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Compiler;
using OpaNet.TestFixtures;

/// <summary>Stage 3.1: <see cref="BuiltinCatalog"/> merges <c>capabilities.json</c> with <c>builtin_metadata.json</c>.</summary>
[TestClass]
public sealed class BuiltinCatalogTests
{
    private static readonly Assembly TestAssembly = typeof(BuiltinCatalogTests).Assembly;

    [TestMethod]
    public void EveryDeclaredType_PrintsAsTheTypeTextInBuiltinMetadata()
    {
        // builtin_metadata.json's "type" strings are upstream's types.Sprint of the capabilities.json declaration,
        // so this cross-checks the JSON type reader and the printer on all 207 declarations.
        using var metadata = JsonDocument.Parse(EmbeddedCorpus.ReadBytes(TestAssembly, EmbeddedCorpus.BuiltinMetadataResource));
        var mismatches = new List<string>();
        var checkedTypes = 0;
        foreach (var builtin in BuiltinCatalog.Opa_1_23_0.Descriptors)
        {
            var entry = metadata.RootElement.GetProperty(builtin.Name);
            var args = entry.GetProperty("args").EnumerateArray().ToList();
            // Upstream metadata documents positional arguments only (print's variadic tail has no entry).
            var declared = builtin.Decl.Args.Select(a => a.ToString()).ToList();

            var documented = args.Select(a => a.GetProperty("type").GetString()).ToList();
            if (!declared.SequenceEqual(documented))
            {
                mismatches.Add($"{builtin.Name} args: [{string.Join(", ", declared)}] vs [{string.Join(", ", documented)}]");
            }

            if (builtin.Decl.Result is { } result && entry.TryGetProperty("result", out var resultDoc))
            {
                checkedTypes++;
                if (result.ToString() != resultDoc.GetProperty("type").GetString())
                {
                    mismatches.Add($"{builtin.Name} result: {result} vs {resultDoc.GetProperty("type").GetString()}");
                }
            }

            checkedTypes += declared.Count;
        }

        mismatches.Should().BeEmpty();
        checkedTypes.Should().BeGreaterThan(500);
    }

    [TestMethod]
    public void Load_FromTheVendoredStreams_MatchesTheEmbeddedPinnedCatalog()
    {
        using var capabilities = new MemoryStream(EmbeddedCorpus.ReadBytes(TestAssembly, EmbeddedCorpus.CapabilitiesResource));
        using var metadata = new MemoryStream(EmbeddedCorpus.ReadBytes(TestAssembly, EmbeddedCorpus.BuiltinMetadataResource));

        var catalog = BuiltinCatalog.Load(capabilities, metadata);

        catalog.Count.Should().Be(207);
        catalog.Names.Should().Equal(BuiltinCatalog.Opa_1_23_0.Names);
        catalog.Descriptors.Select(d => (d.Decl, d.Description, string.Join(",", d.Categories)))
            .Should().Equal(BuiltinCatalog.Opa_1_23_0.Descriptors.Select(d => (d.Decl, d.Description, string.Join(",", d.Categories))));
    }

    [TestMethod]
    public void Lookup_IsExactAndCaseSensitive()
    {
        var catalog = BuiltinCatalog.Opa_1_23_0;

        catalog.TryGet("crypto.sha256", out var sha).Should().BeTrue();
        sha!.Categories.Should().Equal("crypto");
        catalog.Contains("Count").Should().BeFalse();
        catalog.TryGet("not_a_builtin", out _).Should().BeFalse();
        FluentActions.Invoking(() => catalog["not_a_builtin"])
            .Should().Throw<KeyNotFoundException>().WithMessage("*not_a_builtin*");
    }

    [TestMethod]
    public void Create_RejectsDuplicateNames()
    {
        var count = BuiltinCatalog.Opa_1_23_0["count"];

        FluentActions.Invoking(() => BuiltinCatalog.Create([count, count]))
            .Should().Throw<ArgumentException>().WithMessage("*count*");
    }
}
