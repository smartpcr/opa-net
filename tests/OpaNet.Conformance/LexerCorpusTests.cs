// -----------------------------------------------------------------------
// <copyright file="LexerCorpusTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

/// <summary>Stage 2.1 scenario "lexer is lossless" over every module of the embedded OPA corpus.</summary>
[TestClass]
public sealed class LexerCorpusTests
{
    [DataTestMethod]
    [DataRow(RegoVersion.V1)]
    [DataRow(RegoVersion.V2)]
    public void EveryCorpusModule_LexesLosslessly(RegoVersion baseline)
    {
        var modules = ConformanceCorpus.Cases.SelectMany(c => c.Modules.Select(m => (c.Id, Module: m))).ToList();
        modules.Should().NotBeEmpty();

        var failures = new List<string>();
        foreach (var (id, module) in modules)
        {
            var bytes = Encoding.UTF8.GetBytes(module);
            var result = Lexer.Lex(SourceText.From(bytes), baseline);

            var rebuilt = new StringBuilder();
            var previousEnd = 0;
            foreach (var token in result.Tokens)
            {
                if (token.FullSpan.Start != previousEnd)
                {
                    failures.Add($"{id}: gap or overlap before {token}");
                    break;
                }

                rebuilt.Append(token.ToFullString());
                previousEnd = token.FullSpan.End;
            }

            if (!Encoding.UTF8.GetBytes(rebuilt.ToString()).AsSpan().SequenceEqual(bytes))
            {
                failures.Add($"{id}: concatenated trivia and token text differs from the module bytes");
            }

            if (result.Tokens[^1].Kind != SyntaxKind.EndOfFileToken)
            {
                failures.Add($"{id}: missing end-of-file token");
            }
        }

        failures.Should().BeEmpty($"all {modules.Count} corpus modules must lex losslessly at {baseline}");
    }
}
