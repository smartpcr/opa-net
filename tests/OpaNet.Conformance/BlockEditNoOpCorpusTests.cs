// -----------------------------------------------------------------------
// <copyright file="BlockEditNoOpCorpusTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>Stage 6.4 (A14): <c>setOperator</c> with a compare's current operator leaves every v2 corpus module byte-identical.</summary>
[TestClass]
public sealed class BlockEditNoOpCorpusTests
{
    [TestMethod]
    public void SetOperatorToTheCurrentOperator_LeavesEveryCorpusModuleByteIdentical()
    {
        var modules = ConformanceCorpus.Cases.SelectMany(c => c.Modules.Select(m => (c.Id, Module: m))).ToList();
        var failures = new List<string>();
        var compares = 0;
        foreach (var (id, module) in modules)
        {
            try
            {
                var document = DocumentState.Create($"file:///corpus/{id}.rego", 1, module, new ParserOptions(RegoVersion.V2));
                var planner = new BlockEditPlanner();
                var model = new BlockProjector().Project(document).Model;
                var stale = model.StaleRuleIds.ToHashSet(StringComparer.Ordinal);
                foreach (var compare in model.Rules.Where(r => !stale.Contains(r.Id)).SelectMany(r => Descendants(r.Body)).OfType<CompareBlock>())
                {
                    compares++;
                    var payload = JsonDocument.Parse(JsonSerializer.Serialize(new { op = compare.Op })).RootElement.Clone();
                    var result = planner.Plan(document, new BlockEdit(document.Uri, 1, BlockEditOp.SetOperator, compare.Id, null, null, payload));
                    if (result is not AppliedBlockEdit applied)
                    {
                        failures.Add($"{id}: {compare.Id} rejected: {(result as RejectedBlockEdit)?.Reason}");
                    }
                    else if (Apply(document.SourceText, applied) != module)
                    {
                        failures.Add($"{id}: {compare.Id} changed the text");
                    }
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{id}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        failures.Should().BeEmpty($"a no-op setOperator over {compares} corpus compares must not change any byte");
        compares.Should().BePositive();
    }

    private static string Apply(SourceText text, AppliedBlockEdit applied)
    {
        int Offset(Position p) => text.GetOffset(new LinePosition(p.Line, p.Character));
        return text.WithChanges(applied.Edits.Select(e => new TextChange(TextSpan.FromBounds(Offset(e.Range.Start), Offset(e.Range.End)), e.NewText))).ToString();
    }

    private static IEnumerable<ConditionBlock> Descendants(ConditionBlock? block)
    {
        if (block is null)
        {
            yield break;
        }

        yield return block;
        IEnumerable<ConditionBlock> children = block switch
        {
            GroupBlock group => group.Children,
            IterateBlock { Body: { } body } => [body],
            _ => [],
        };
        foreach (var child in children.SelectMany(Descendants))
        {
            yield return child;
        }
    }
}
