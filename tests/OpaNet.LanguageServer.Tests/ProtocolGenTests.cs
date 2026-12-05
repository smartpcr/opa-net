// -----------------------------------------------------------------------
// <copyright file="ProtocolGenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures;
using OpaNet.Tools.ProtocolGen;

/// <summary>
/// C-55: <c>web/designer/src/lsp/protocol.ts</c> is generated from the C# wire records and committed; the records and
/// the committed file must not drift, and the records must serialize to the shapes the file declares.
/// </summary>
[TestClass]
public sealed class ProtocolGenTests
{
    [TestMethod]
    public void GeneratedProtocol_EqualsTheCommittedFile()
    {
        var generated = ProtocolGenerator.Generate();

        SnapshotAssert.MatchesEmbedded(typeof(ProtocolGenTests).Assembly, "Generated/protocol.ts", generated);
    }

    [TestMethod]
    public void ModuleModel_SerializesConditionVariantsByKindAndKeepsNullableContractFields()
    {
        var range = new Range(new Position(0, 0), new Position(0, 1));
        var compare = new CompareBlock(
            "b2",
            "==",
            new Operand(OperandKind.Ref, "input.a", Type: null, ExpectedType: null, range),
            new Operand(OperandKind.Empty, "__slot_1__", Type: null, ExpectedType: "string", range),
            range);
        var body = new GroupBlock("b1", GroupKind.All, ExplicitBody: false, [compare, new CodeBlock("b3", "x = 1", range)], range);
        var model = new ModuleModel(
            "file:///p.rego",
            Version: 3,
            RegoVersion: 2,
            Package: null,
            [new RuleBlock("r1", RuleKind.Boolean, "allow", range, body, Text: null, ReadOnly: false)],
            StaleScope.Module,
            ["r1"]);

        var json = JsonDocument.Parse(JsonSerializer.Serialize(model, LspJson.Options)).RootElement;

        json.GetProperty("package").ValueKind.Should().Be(JsonValueKind.Null);
        json.GetProperty("staleScope").GetString().Should().Be("module");
        json.GetProperty("stale").GetBoolean().Should().BeTrue();
        var rule = json.GetProperty("rules")[0];
        rule.GetProperty("text").ValueKind.Should().Be(JsonValueKind.Null);
        rule.GetProperty("kind").GetString().Should().Be("boolean");
        var children = rule.GetProperty("body").GetProperty("children");
        children[0].GetProperty("kind").GetString().Should().Be("compare");
        children[0].GetProperty("right").GetProperty("kind").GetString().Should().Be("empty");
        children[0].GetProperty("right").GetProperty("expectedType").GetString().Should().Be("string");
        children[0].GetProperty("left").TryGetProperty("type", out _).Should().BeFalse("optional operand fields are omitted when unknown");
        children[1].GetProperty("kind").GetString().Should().Be("code");
        children[1].GetProperty("text").GetString().Should().Be("x = 1");
    }

    [TestMethod]
    public void BlockEditResult_SerializesKindAndVersion()
    {
        BlockEditResult rejected = new RejectedBlockEdit(7, BlockEditRejectionCodes.StaleModel, "The package has syntax errors.");

        var json = JsonDocument.Parse(JsonSerializer.Serialize(rejected, LspJson.Options)).RootElement;

        json.GetProperty("kind").GetString().Should().Be("rejected");
        json.GetProperty("version").GetInt32().Should().Be(7);
        json.GetProperty("code").GetString().Should().Be("stale_model");
    }

    [TestMethod]
    public void ScopeRules_AcceptBindingsOnlyInBodies()
    {
        BlockScopeRules.IsAllowed(ConditionKinds.Assign, BlockContainer.RuleBody).Should().BeTrue();
        BlockScopeRules.IsAllowed(ConditionKinds.Iterate, BlockContainer.ExplicitBody).Should().BeTrue();
        BlockScopeRules.IsAllowed(ConditionKinds.Iterate, BlockContainer.Operand).Should().BeFalse();
        BlockScopeRules.IsAllowed(ConditionKinds.Compare, BlockContainer.Operand).Should().BeTrue();
    }
}
