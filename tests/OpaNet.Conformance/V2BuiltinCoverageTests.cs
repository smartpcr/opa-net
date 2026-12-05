// -----------------------------------------------------------------------
// <copyright file="V2BuiltinCoverageTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>
/// Stage 4.3 / architecture.md 2.3.1 v2 coverage rule: every builtin a discovered <c>import rego.v2</c> corpus file
/// needs, including the ones the compiler generates (<c>assign</c>, <c>eq</c>, <c>internal.member_2</c>,
/// <c>internal.print</c>, <c>internal.template_string</c>, ...), has an implementation in the default registry.
/// </summary>
[TestClass]
public sealed class V2BuiltinCoverageTests
{
    // Print statements kept, as OPA's case runner does, so print() is counted as the generated internal.print call.
    private static readonly CompilerPipeline Pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(true);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void EveryBuiltinReferencedByV2Files_IsRegistered()
    {
        var referenced = ReferencedBuiltins();
        foreach (var name in referenced)
        {
            this.TestContext.WriteLine($"conformance.v2_builtin={name}");
        }

        // Not vacuous: v2 modules call operators and compiler-generated builtins.
        referenced.Should().Contain(["assign", "eq"]);
        referenced.Where(n => !DefaultBuiltins.Registry.Contains(n))
            .Should().BeEmpty("every builtin a v2 corpus file references must have a registered implementation");
    }

    // The builtins each v2 case's compiled modules require (CompileResult.RequiredCapabilities.Builtins). The query is
    // parsed for calls too, since the cases' queries are evaluated against the same registry.
    private static SortedSet<string> ReferencedBuiltins()
    {
        var v2Files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases).ToHashSet(StringComparer.Ordinal);
        v2Files.Should().NotBeEmpty("the embedded corpus has modules importing rego.v2");
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var testCase in ConformanceCorpus.Cases.Where(c => v2Files.Contains(c.File) && c.Modules.Count > 0))
        {
            var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
            for (var i = 0; i < testCase.Modules.Count; i++)
            {
                var name = $"test-{i}.rego";
                var (module, _) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(testCase.Modules[i], name), new ParserOptions(RegoVersion.V1)));
                if (module is not null)
                {
                    modules[name] = module;
                }
            }

            var result = Pipeline.Compile(modules);
            names.UnionWith(result.RequiredCapabilities?.Builtins ?? []);
        }

        return names;
    }
}
