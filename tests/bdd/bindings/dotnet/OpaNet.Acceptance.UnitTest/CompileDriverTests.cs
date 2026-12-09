// -----------------------------------------------------------------------
// <copyright file="CompileDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 2.3: <c>compile.check</c> through its handler, against <c>CompilerPipeline</c> in the product load context:
/// compile errors as data, the capture shape, the parameters it honours and the ones it refuses (F-13).
/// </summary>
[TestClass]
public sealed class CompileDriverTests
{
    [TestMethod]
    public void Check_UndefinedFunction_IsOneTypeErrorCapturedAsData()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\n\\nallow if undefined_fn(1)\\n\"");

        capture.Keys.Should().Equal(CaptureBuilder.For("compile.check").Keys);
        capture.Value("ok").Should().Be(false);
        capture.Value("errorCount").Should().Be(1L);
        var error = (OrderedMap)Errors(capture).Single()!;
        error.Value("code").Should().Be("rego_type_error");
        ((string)error.Value("message")!).Should().Contain("undefined_fn");
        ((OrderedMap)error.Value("location")!).Value("row").Should().Be(3L);
    }

    [TestMethod]
    public void Check_ValidModule_ReportsEveryStageAndTheBuiltinsItNeeds()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\n\\nn := count(input.xs)\\n\"");

        Errors(capture).Select(e => ((OrderedMap)e!).Value("message")).Should().BeEmpty();
        ((List<object?>)capture.Value("requiredBuiltins")!).Should().Contain("count");
        var stages = (List<object?>)capture.Value("stages")!;
        stages.Should().HaveCount(36).And.Contain("CheckTypes");
    }

    [TestMethod]
    public void Check_RecursiveRules_AreRecursionErrorsCapturedAsData()
    {
        var capture = Check("modules:\n  x.rego: \"package x\\n\\np if q\\n\\nq if p\\n\"");

        // Like upstream's checkRecursion, the product reports the cycle once per rule on it.
        capture.Value("ok").Should().Be(false);
        capture.Value("errorCount").Should().Be((long)Errors(capture).Count);
        Errors(capture).Should().NotBeEmpty().And.AllSatisfy(e =>
        {
            var error = (OrderedMap)e!;
            error.Value("code").Should().Be("rego_recursion_error");
            ((string)error.Value("message")!).Should().MatchRegex(@"^rule data\.x\.(p|q) is recursive: data\.x\.(p|q) -> data\.x\.(p|q) -> data\.x\.(p|q)$");
        });
    }

    [TestMethod]
    public void Check_StopAfter_EndsThePipelineAtThatStage()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\nallow := true\\n\"\nstopAfter: CheckTypes");

        var stages = (List<object?>)capture.Value("stages")!;
        stages.Should().NotBeEmpty().And.HaveCountLessThan(36);
        stages[^1].Should().Be("CheckTypes");
    }

    [TestMethod]
    public void Check_ParseError_IsCapturedAsData()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\nallow if {\\n\"");

        capture.Value("ok").Should().Be(false);
        ((OrderedMap)Errors(capture)[0]!).Value("code").Should().Be("rego_parse_error");
    }

    [TestMethod]
    public void Check_InlineSchema_TypeChecksTheAnnotatedRule()
    {
        const string yaml = """
            modules:
              p.rego: |
                package p

                # METADATA
                # schemas:
                #   - input: schema.user
                allow if input.nmae == "alice"
            schemas:
              user:
                type: object
                properties:
                  name: { type: string }
                additionalProperties: false
            """;

        var capture = Check(yaml);

        capture.Value("ok").Should().Be(false);
        var error = (OrderedMap)Errors(capture).Single()!;
        error.Value("code").Should().Be("rego_type_error");
        ((OrderedMap)error.Value("location")!).Value("row").Should().Be(6L);
    }

    [TestMethod]
    public void Check_Query_IsCompiledAgainstTheModules()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\nallow := true\\n\"\nquery: \"data.p.allow == undefined_q(1)\"");

        capture.Value("ok").Should().Be(false);
        ((string)((OrderedMap)Errors(capture)[0]!).Value("message")!).Should().Contain("undefined_q");
    }

    [TestMethod]
    public void Check_ModulePaths_ReadFromTheCaseWorkspace()
    {
        using var temp = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(temp.Path, "policy"));
        File.WriteAllText(Path.Combine(temp.Path, "policy", "p.rego"), "package p\n\nallow if undefined_fn(1)\n");
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("compile.check", "modulePaths: [policy/p.rego]", run);
        run.Begin(CaseKey.From(request)).AddWorkspace(temp.Path, _ => { });

        var capture = (OrderedMap)OpaNetActions.CompileCheck(request)!;

        var error = (OrderedMap)Errors(capture).Single()!;
        ((OrderedMap)error.Value("location")!).Value("file").Should().Be("policy/p.rego");
    }

    [TestMethod]
    [DataRow("strict: true", "compile.check.strict: not supported by OpaNet yet (PG-18)")]
    [DataRow("unsafeBuiltins: [http.send]", "compile.check.unsafeBuiltins: not supported by OpaNet yet (PG-18)")]
    [DataRow("regoVersion: 0", "Rego v1 and v2 only")]
    [DataRow("modules: { p.rego: 1 }", "must be the module's Rego source")]
    [DataRow("capabilities: caps.json", "no fixture.workspace")]
    public void Check_UnsupportedOrInvalidParameters_FailTheStep(string yaml, string message)
    {
        var act = () => Check(yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    [TestMethod]
    public void Check_StrictFalse_IsTheDefaultAndRuns()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\nallow := true\\n\"\nstrict: false");

        capture.Value("ok").Should().Be(true);
    }

    private static OrderedMap Check(string yaml)
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("compile.check", yaml, run);
        run.Begin(CaseKey.From(request));
        return (OrderedMap)OpaNetActions.CompileCheck(request)!;
    }

    private static List<object?> Errors(OrderedMap capture) => (List<object?>)capture.Value("errors")!;
}
