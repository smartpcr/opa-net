// -----------------------------------------------------------------------
// <copyright file="CompileDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Text.Json.Nodes;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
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

    [TestMethod]
    public void Check_CapturesTheReportFromTheSameDiagnosticsAsErrors()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\n\\nallow if undefined_fn(1)\\n\"");

        var report = (OrderedMap)capture.Value("report")!;
        var entry = (OrderedMap)((List<object?>)report.Value("errors")!).Single()!;
        var error = (OrderedMap)Errors(capture).Single()!;
        entry.Keys.Should().Equal("message", "code", "location");
        entry.Value("code").Should().Be(error.Value("code"));
        entry.Value("message").Should().Be(error.Value("message"));
        ((OrderedMap)entry.Value("location")!).Value("row").Should().Be(3L);
    }

    [TestMethod]
    public void Check_ValidModule_ReportHasNoErrors()
    {
        var capture = Check("modules:\n  p.rego: \"package p\\nallow := true\\n\"");

        JsonText.Write(capture.Value("report"), "report").Should().Be("{\"errors\":[]}");
    }

    [TestMethod]
    public void Report_ErrorWithoutLocation_HasNoLocationAndNoDetails()
    {
        var report = CompileDriver.Report([new ProductError("rego_parse_error", "no location")], []);

        JsonText.Write(report, "report").Should().Be("{\"errors\":[{\"message\":\"no location\",\"code\":\"rego_parse_error\"}]}");
    }

    [TestMethod]
    public void Report_LocatedNonParseError_HasNoDetails()
    {
        var report = CompileDriver.Report([new ProductError("rego_compile_error", "m", "p.rego", 2, 3)], [new ModuleSource("p.rego", "package p\nx := 1\n")]);

        JsonText.Write(report, "report").Should().Be(
            "{\"errors\":[{\"message\":\"m\",\"code\":\"rego_compile_error\",\"location\":{\"file\":\"p.rego\",\"row\":2,\"col\":3}}]}");
    }

    [TestMethod]
    public void Report_ParseErrorOnACrLfLine_DetailsTheLineWithoutItsTerminator()
    {
        var report = CompileDriver.Report([new ProductError("rego_parse_error", "m", "p.rego", 2, 1)], [new ModuleSource("p.rego", "package p\r\nx := \r\n")]);

        var details = (OrderedMap)((OrderedMap)((List<object?>)report.Value("errors")!).Single()!).Value("details")!;
        details.Value("line").Should().Be("x := ");
        details.Value("idx").Should().Be(0L);
    }

    [TestMethod]
    public void Report_FromOpasCmp020Diagnostics_EqualsTheRegeneratedCapabilitiesGolden()
    {
        var difference = FirstDifference(Cmp020Golden(), Cmp020Report([Cmp020Diagnostic()]), string.Empty);

        difference.Should().BeNull("the report adaptation reproduces opa's check --format json report (D-29 (c))");
    }

    [TestMethod]
    [DataRow("code", "/errors/0/code")]
    [DataRow("details", "/errors/0/details")]
    [DataRow("second", "/errors")]
    public void Report_FromAMutatedCmp020Diagnostic_DiffersFromTheGoldenAtAPointer(string mutation, string pointer)
    {
        var opa = Cmp020Diagnostic();
        var actual = Cmp020Report(mutation switch
        {
            "code" => [opa with { Code = "rego_compile_error" }],
            "second" => [opa, opa with { Message = "a second error" }],
            _ => [opa],
        });
        if (mutation == "details")
        {
            actual["errors"]![0]!.AsObject().Remove("details");
        }

        var difference = FirstDifference(Cmp020Golden(), actual, string.Empty);

        difference.Should().NotBeNull().And.StartWith($"'{pointer}'");
    }

    private static ProductError Cmp020Diagnostic() =>
        new("rego_parse_error", "template strings are not supported by current capabilities", "templates.rego", 5, 8);

    private static JsonNode Cmp020Report(IReadOnlyList<ProductError> errors)
    {
        var source = "package t\n\nimport future.keywords.in\n\nmsg := $\"x\"\n";
        return JsonNode.Parse(JsonText.Write(CompileDriver.Report(errors, [new ModuleSource("templates.rego", source)]), "report"))!;
    }

    private static JsonNode Cmp020Golden()
    {
        var set = GoldenSet.Load(typeof(CompileDriverTests).Assembly, "capabilities");
        set.AssertNotStale();
        return JsonNode.Parse(set.Goldens["missing-template-strings-and-future-keywords.json"])!;
    }

    // golden.compare's rule for a non-string actual (D-29 fact 5): parsed JSON, member order ignored, array order kept.
    // Returns the first differing JSON pointer, quoted, with what differs; null when equal.
    private static string? FirstDifference(JsonNode? expected, JsonNode? actual, string pointer)
    {
        switch (expected, actual)
        {
            case (JsonObject e, JsonObject a):
                foreach (var (key, value) in e)
                {
                    if (!a.TryGetPropertyValue(key, out var other))
                    {
                        return $"'{pointer}/{key}': actual has no such member";
                    }

                    if (FirstDifference(value, other, $"{pointer}/{key}") is { } inner)
                    {
                        return inner;
                    }
                }

                return a.Select(m => m.Key).FirstOrDefault(k => !e.ContainsKey(k)) is { } extra ? $"'{pointer}/{extra}': not expected" : null;
            case (JsonArray e, JsonArray a):
                for (var i = 0; i < Math.Min(e.Count, a.Count); i++)
                {
                    if (FirstDifference(e[i], a[i], $"{pointer}/{i}") is { } inner)
                    {
                        return inner;
                    }
                }

                return e.Count == a.Count ? null : $"'{pointer}': expected {e.Count} element(s), actual {a.Count}";
            default:
                return JsonNode.DeepEquals(expected, actual) ? null : $"'{pointer}': expected {expected?.ToJsonString()}, actual {actual?.ToJsonString()}";
        }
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
