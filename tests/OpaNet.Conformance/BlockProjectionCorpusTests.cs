// -----------------------------------------------------------------------
// <copyright file="BlockProjectionCorpusTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.Syntax;

/// <summary>Stage 6.3: every corpus module projects onto blocks (architecture.md 3.6.1) without losing source text.</summary>
[TestClass]
public sealed class BlockProjectionCorpusTests
{
    [TestMethod]
    public void EveryCorpusModule_ProjectsAndEveryCodeBlockIsItsSourceSlice()
    {
        var modules = ConformanceCorpus.Cases.SelectMany(c => c.Modules.Select(m => (c.Id, Module: m))).ToList();
        modules.Should().NotBeEmpty();

        var failures = new List<string>();
        var codeBlocks = 0;
        foreach (var (id, module) in modules)
        {
            try
            {
                var document = DocumentState.Create($"file:///corpus/{id}.rego", 1, module, new ParserOptions(RegoVersion.V2));
                var model = new BlockProjector().Project(document).Model;
                foreach (var (text, range) in CodeTexts(model))
                {
                    codeBlocks++;
                    var start = document.SourceText.GetOffset(new LinePosition(range.Start.Line, range.Start.Character));
                    var end = document.SourceText.GetOffset(new LinePosition(range.End.Line, range.End.Character));
                    if (document.SourceText.ToString()[start..end] != text)
                    {
                        failures.Add($"{id}: code '{text}' is not the source at {range}");
                    }
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{id}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        failures.Should().BeEmpty($"all {modules.Count} corpus modules must project losslessly");
        codeBlocks.Should().BePositive("the corpus exercises the code fallback");
    }

    private static IEnumerable<(string Text, Rego.LanguageServer.Protocol.Range Range)> CodeTexts(ModuleModel model)
    {
        foreach (var rule in model.Rules)
        {
            if (rule.Text is { } text)
            {
                yield return (text, rule.Range);
            }

            foreach (var code in Descendants(rule.Body).OfType<CodeBlock>())
            {
                yield return (code.Text, code.Range);
            }
        }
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
