// -----------------------------------------------------------------------
// <copyright file="ReplayTargetTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Fuzz.Targets;

/// <summary>Stage 6.4: the yaml, bundle, regex, jsonPatch, dataPath, jwt, crypto, schema, capabilities and designerOptions targets.</summary>
[TestClass]
public sealed class ReplayTargetTests
{
    public static IEnumerable<object[]> NewTargets =>
    [
        ["yaml"], ["bundle"], ["regex"], ["jsonPatch"], ["dataPath"], ["jwt"], ["crypto"], ["schema"], ["capabilities"], ["designerOptions"],
    ];

    [TestMethod]
    [DynamicData(nameof(NewTargets))]
    public void TheCommittedSeedsAndASeededRunAreDeterministicAndFindNoCrashOrTimeout(string name)
    {
        var seeds = FuzzRunnerTests.Seeds(name);
        var first = FuzzRunner.Run(FuzzTargets.Create(name), seed: 42, budget: 300, seeds);
        var second = FuzzRunner.Run(FuzzTargets.Create(name), seed: 42, budget: 300, seeds);

        first.Target.Should().Be(name);
        first.Iterations.Should().Be(300);
        first.Findings.Should().BeEmpty(FuzzRunnerTests.Describe(first));
        second.InputSha256.Should().Be(first.InputSha256);
        second.Outcomes.Should().Equal(first.Outcomes);
    }

    [TestMethod]
    [DataRow("yaml", "a: 1\nb: [1, 2]\n", "ok")]
    [DataRow("yaml", "a: [\n", "expectedError:opanet_invalid_bundle")]
    [DataRow("bundle", "{\"files\": {\"a/data.json\": \"{\\\"x\\\": 1}\", \"policy.rego\": \"package a\\n\\nallow := true\\n\"}}", "ok")]
    [DataRow("bundle", "not an archive", "expectedError:opanet_invalid_bundle")]
    [DataRow("bundle", "{\"tarGzBase64\": \"%%\"}", "expectedError:" + BundleTarget.InvalidSpec)]
    [DataRow("dataPath", "{\"data\": {\"a\": {}}, \"ops\": [{\"op\": \"write\", \"path\": \"/a/b\", \"value\": 2}, {\"op\": \"read\", \"path\": \"/a/b\"}]}", "ok")]
    [DataRow("dataPath", "{\"data\": {}, \"ops\": [{\"op\": \"read\", \"path\": \"a\"}]}", "expectedError:" + DataPathTarget.InvalidPath)]
    [DataRow("dataPath", "{\"data\": [], \"ops\": []}", "expectedError:" + DataPathTarget.InvalidData)]
    [DataRow("regex", "{\"builtin\": \"nosuch\", \"args\": []}", "expectedError:" + BuiltinCallTarget.UnknownBuiltin)]
    [DataRow("jsonPatch", "{\"builtin\": ", "expectedError:" + JsonTarget.RejectedCode)]
    [DataRow("capabilities", "[]", "expectedError:" + CapabilitiesTarget.Rejected)]
    [DataRow("capabilities", "{\"builtins\": [{\"name\": \"nosuch.builtin\", \"decl\": {\"type\": \"function\", \"args\": [], \"result\": {\"type\": \"any\"}}}]}", "expectedError:opanet_missing_builtins")]
    [DataRow("designerOptions", "{\"Designer\": {\"EvalEnabled\": false, \"MaxRequestBodyBytes\": 10}}", "ok")]
    [DataRow("designerOptions", "{\"Designer\": {\"MaxRequestBodyBytes\": \"lots\"}}", "expectedError:" + DesignerOptionsTarget.BindError)]
    [DataRow("designerOptions", "{\"Designer\": ", "expectedError:" + DesignerOptionsTarget.InvalidConfiguration)]
    public void AKnownInputHasItsDocumentedOutcome(string name, string input, string outcome) =>
        FuzzRunner.ExecuteOne(FuzzTargets.Create(name), input).ToString().Should().Be(outcome);

    [TestMethod]
    [DataRow("regex", "regex.match")]
    [DataRow("jsonPatch", "json.patch")]
    [DataRow("jwt", "io.jwt.decode")]
    [DataRow("crypto", "crypto.sha256")]
    [DataRow("schema", "json.match_schema")]
    public void ABuiltinCallIsCompiledThroughThePublicEngine(string name, string builtin)
    {
        var target = (BuiltinCallTarget)FuzzTargets.Create(name);
        var args = Enumerable.Repeat("\"a\"", target.Builtins[builtin]).ToArray();

        var outcome = FuzzRunner.ExecuteOne(target, BuiltinCallTarget.Spec(builtin, args));

        outcome.Kind.Should().NotBe(FuzzOutcomeKind.Crash, outcome.Message);
        outcome.Kind.Should().NotBe(FuzzOutcomeKind.Timeout);
    }
}
