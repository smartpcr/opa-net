// -----------------------------------------------------------------------
// <copyright file="ExclusionsFileTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>Every exclusion is accountable: a reason, an owner and an existing case (E2E-P1-11, A5).</summary>
[TestClass]
public sealed class ExclusionsFileTests
{
    private const string UnknownCase = "no/such-file.yaml#no such case";

    private static readonly IReadOnlySet<string> CaseIds = ConformanceCorpus.ById.Keys.ToHashSet(StringComparer.Ordinal);

    private static string ExistingCase => ConformanceCorpus.Cases[0].Id;

    [TestMethod]
    public void CommittedFile_IsAccountable()
    {
        ExclusionsFile.Validate(ConformanceCorpus.ExclusionList, CaseIds).Should().BeEmpty();
    }

    [TestMethod]
    public void CommittedFile_EveryEntry_CitesATrackedFollowUp()
    {
        // Each follow-up id is registered under Stage 4.6 "Exclusion follow-ups" in implementation-plan.md.
        var untracked = ConformanceCorpus.ExclusionList
            .Where(e => !Regex.IsMatch(e.Reason ?? string.Empty, @"\b4\.6-FU-\d+\b"))
            .Select(e => e.Case)
            .ToList();

        untracked.Should().BeEmpty("an exclusion must link to a tracked follow-up item, not only an owner");
    }

    [TestMethod]
    [DataRow("aggregates/test-membership.yaml#aggregates/member check set with with both key and value")]
    [DataRow("partialiter/test-partialiter-001.yaml#partialiter/objects unique")]
    [DataRow("partialiter/test-partialiter-001.yaml#partialiter/objects conflict")]
    [DataRow("dataderef/test-data-derefs.yaml#data/toplevel integer")]
    [DataRow("dataderef/test-data-derefs.yaml#data/nested integer")]
    [DataRow("refheads/test-regressions.yaml#regression/full extent with non-string (number) last term")]
    [DataRow("refheads/test-regressions.yaml#regression/full extent with non-string (boolean) last term")]
    [DataRow("refheads/test-generic-refs.yaml#refheads/general, set leaf")]
    public void FormerlyExcludedCoreCase_PassesAndStaysOffTheList(string id)
    {
        ConformanceCorpus.Exclusions.Should().NotContainKey(id);

        var outcome = ConformanceRunner.Run(ConformanceCorpus.ById[id], ConformanceCorpus.Target, ConformanceCorpus.Exclusions);

        outcome.Kind.Should().Be(ConformanceOutcomeKind.Passed, outcome.Message);
    }

    [TestMethod]
    public void Entry_WithReasonAndOwner_NamingAnExistingCase_Passes()
    {
        var problems = ExclusionsFile.Validate(Parse(ExistingCase, "\"go fmt %g rounding\"", "\"engine-1\""), CaseIds);

        problems.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("\"\"", "\"engine-1\"", "has no reason")]
    [DataRow("\"   \"", "\"engine-1\"", "has no reason")]
    [DataRow("\"go fmt %g rounding\"", null, "has no owner")]
    [DataRow("\"go fmt %g rounding\"", "\"\"", "has no owner")]
    public void Entry_WithoutReasonOrOwner_Fails_NamingTheCase(string? reason, string? owner, string problem)
    {
        var problems = ExclusionsFile.Validate(Parse(ExistingCase, reason, owner), CaseIds);

        problems.Should().ContainSingle().Which.Should().Contain(ExistingCase).And.Contain(problem);
    }

    [TestMethod]
    public void Entry_NamingAnUnknownCase_Fails_NamingTheId()
    {
        var problems = ExclusionsFile.Validate(Parse(UnknownCase, "\"r\"", "\"o\""), CaseIds);

        problems.Should().ContainSingle().Which.Should().Contain($"unknown case '{UnknownCase}'");
    }

    [TestMethod]
    public void DuplicateEntries_Fail()
    {
        var entry = new Exclusion(ExistingCase, "r", "o");

        ExclusionsFile.Validate([entry, entry], CaseIds).Should().ContainSingle().Which.Should().Contain("more than once");
    }

    [TestMethod]
    [DataRow("""[{"case": "a", "reason": "r", "owner": "o", "extra": 1}]""")]
    [DataRow("""{"case": "a"}""")]
    [DataRow("null")]
    public void MalformedFile_IsRejected(string json)
    {
        var act = () => ExclusionsFile.Parse(json);

        act.Should().Throw<JsonException>();
    }

    private static IReadOnlyList<Exclusion> Parse(string id, string? reasonJson, string? ownerJson)
    {
        var fields = new List<string> { $"\"case\": {JsonSerializer.Serialize(id)}" };
        if (reasonJson is not null)
        {
            fields.Add($"\"reason\": {reasonJson}");
        }

        if (ownerJson is not null)
        {
            fields.Add($"\"owner\": {ownerJson}");
        }

        return ExclusionsFile.Parse($"[{{{string.Join(", ", fields)}}}]");
    }
}
