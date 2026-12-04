// -----------------------------------------------------------------------
// <copyright file="ConformanceCaseLoaderTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>Loading the corpus YAML into <see cref="ConformanceCase"/> records.</summary>
[TestClass]
public sealed class ConformanceCaseLoaderTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void EmbeddedCorpus_EveryFileDeserializes_AndYieldsAtLeastOneCase()
    {
        var files = ConformanceCorpus.Files;

        var cases = ConformanceCaseLoader.LoadAll(files);

        this.TestContext.WriteLine($"conformance.file_count={files.Count}");
        this.TestContext.WriteLine($"conformance.case_count={cases.Count}");
        files.Should().NotBeEmpty();
        cases.Select(c => c.File).Distinct().Should().BeEquivalentTo(files.Keys, "every file yields at least one case");
        cases.Select(c => c.Id).Should().OnlyHaveUniqueItems();
        cases.Should().OnlyContain(c => c.WantResult != null || c.WantError != null || c.WantErrorCode != null);
    }

    [TestMethod]
    public void Load_MapsEveryCorpusField()
    {
        const string Yaml = """
            cases:
              - note: all fields
                query: data.p = x
                modules:
                  - |
                    package p
                  - package q
                data: {a: [1, "1", true, null]}
                input: {big: 12345678901234567890, f: 1.5e3, on: y}
                input_term: '{"y": "foo"}'
                want_result:
                  - x: [2, 1]
                want_error_code: eval_type_error
                want_error: boom
                strict_error: true
                sort_bindings: true
                ignore_generated_vars: true
                skip: true
            """;

        var testCase = ConformanceCaseLoader.Load("dir/f.yaml", Yaml).Should().ContainSingle().Subject;

        testCase.Id.Should().Be("dir/f.yaml#all fields");
        testCase.Query.Should().Be("data.p = x");
        testCase.Modules.Should().Equal("package p\n", "package q");
        ((object?)testCase.Data).Should().Be(RegoJson.Parse("""{"a": [1, "1", true, null]}"""));
        testCase.Input.Should().Be(RegoJson.Parse("""{"big": 12345678901234567890, "f": 1500, "on": "y"}"""));
        testCase.InputTerm.Should().Be("""{"y": "foo"}""");
        testCase.WantResult.Should().Equal((RegoObject)RegoJson.Parse("""{"x": [2, 1]}"""));
        testCase.WantErrorCode.Should().Be("eval_type_error");
        testCase.WantError.Should().Be("boom");
        testCase.StrictError.Should().BeTrue();
        testCase.SortBindings.Should().BeTrue();
        testCase.IgnoreGeneratedVars.Should().BeTrue();
        testCase.Skip.Should().BeTrue();
    }

    [TestMethod]
    public void Load_AbsentOptionalFields_AreNullOrFalse()
    {
        var testCase = ConformanceCaseLoader.Load("f.yaml", "cases:\n  - note: n\n    query: 'true'\n    data:\n    want_result: []\n").Single();

        ((object?)testCase.Data).Should().BeNull();
        testCase.Input.Should().BeNull();
        testCase.InputTerm.Should().BeNull();
        testCase.Modules.Should().BeEmpty();
        testCase.WantResult.Should().BeEmpty();
        testCase.WantError.Should().BeNull();
        (testCase.StrictError || testCase.SortBindings || testCase.IgnoreGeneratedVars || testCase.Skip).Should().BeFalse();
    }

    [TestMethod]
    public void Load_RepeatedNote_GetsAnOccurrenceSuffix()
    {
        var cases = ConformanceCaseLoader.Load("f.yaml", "cases:\n  - {note: n, query: a}\n  - {note: n, query: b}\n");

        cases.Select(c => c.Id).Should().Equal("f.yaml#n", "f.yaml#n (2)");
    }

    [TestMethod]
    [DataRow("cases:\n  - note: n\n    query: q\n    want_results: []\n", "unknown field 'want_results'")]
    [DataRow("cases:\n  - query: q\n", "missing 'note'")]
    [DataRow("tests: []\n", "unknown top-level field 'tests'")]
    [DataRow("cases:\n  - note: n\n    query: q\n    sort_bindings: yes\n", "'sort_bindings' must be a boolean")]
    public void Load_InvalidFile_FailsNamingTheFile(string yaml, string reason)
    {
        var act = () => ConformanceCaseLoader.Load("bad/file.yaml", yaml);

        act.Should().Throw<InvalidDataException>().WithMessage($"bad/file.yaml: *{reason}*");
    }

    [TestMethod]
    [DataRow("1", "1")]
    [DataRow("-0x1F", "-31")]
    [DataRow("0o17", "15")]
    [DataRow("007", "7")]
    [DataRow("+.5", "0.5")]
    [DataRow("1.", "1")]
    [DataRow("'1'", "\"1\"")]
    [DataRow("!!str 1", "\"1\"")]
    [DataRow("True", "true")]
    [DataRow("~", "null")]
    [DataRow("on", "\"on\"")]
    public void Scalars_AreTypedByTheYamlCoreSchema(string yaml, string json)
    {
        var testCase = ConformanceCaseLoader.Load("f.yaml", $"cases:\n  - note: n\n    query: q\n    input: {yaml}\n").Single();

        testCase.Input.Should().Be(RegoJson.Parse(json));
    }
}
