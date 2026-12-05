// -----------------------------------------------------------------------
// <copyright file="NegationV1V2Tests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>
/// Sequence flow S2 (E2E-P4-06): identical policy text evaluated at Rego v1 and v2. At v2 an undefined intermediate
/// inside <c>not</c> makes the negation succeed (C-6); at v1 the expanded call fails the rule.
/// </summary>
[TestClass]
public sealed class NegationV1V2Tests
{
    private const string Policy = """
        package neg

        deny if not count(input.user.roles) > 0
        """;

    private static readonly BuiltinServices Services = new(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));

    [TestMethod]
    [DataRow(RegoVersion.V2, """{"user":{}}""", "true")]
    [DataRow(RegoVersion.V1, """{"user":{}}""", null)]
    [DataRow(RegoVersion.V2, """{"user":{"roles":[]}}""", "true")]
    [DataRow(RegoVersion.V1, """{"user":{"roles":[]}}""", "true")]
    [DataRow(RegoVersion.V2, """{"user":{"roles":["dev"]}}""", null)]
    [DataRow(RegoVersion.V1, """{"user":{"roles":["dev"]}}""", null)]
    public void Deny_DependsOnModuleVersion(RegoVersion version, string input, string? expected)
    {
        var result = Evaluate(Policy, version, "data.neg.deny", input);

        if (expected is null)
        {
            result.IsUndefined.Should().BeTrue();
        }
        else
        {
            result.Results.Single().Expressions.Single().Value.Should().Be(RegoJson.Parse(expected));
        }
    }

    [TestMethod]
    public void ImportRegoV2_LiftsV1ModuleToV2Negation()
    {
        const string Lifted = """
            package neg

            import rego.v2

            deny if not count(input.user.roles) > 0
            """;

        Evaluate(Lifted, RegoVersion.V1, "data.neg.deny", """{"user":{}}""")
            .Results.Single().Expressions.Single().Value.Should().Be(RegoBoolean.True);
    }

    [TestMethod]
    public void NotBlock_BindsNothingOutward()
    {
        const string Block = """
            package neg

            p := x if {
                x := 1
                not { x == 2 }
            }
            """;

        Evaluate(Block, RegoVersion.V2, "data.neg.p", "{}").Results.Single().Expressions.Single().Value
            .Should().Be(RegoNumber.FromInt64(1));
    }

    private static ResultSet Evaluate(string policy, RegoVersion version, string query, string input)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parser.ParseText(policy, new ParserOptions(version)));
        diagnostics.Should().BeEmpty();
        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).Compile(new Dictionary<string, Module> { ["neg.rego"] = module! });
        compiled.Errors.Should().BeEmpty();

        var (wrapper, queryDiagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {query} }}\n"));
        queryDiagnostics.Should().BeEmpty();
        var compiledQuery = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        compiledQuery.Errors.Should().BeEmpty();

        return new Evaluator(compiled, DefaultBuiltins.Registry, new InMemoryStore(), Services).Evaluate(compiledQuery, RegoJson.Parse(input));
    }
}
