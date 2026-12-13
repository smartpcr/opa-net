// -----------------------------------------------------------------------
// <copyright file="SyntaxDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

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
/// Stage 2.3: <c>syntax.parse</c> and <c>syntax.format</c> through their handlers, against the product loaded in
/// <see cref="ProductLoadContext"/>: parameters, errors as data, the capture shape and the workspace paths.
/// </summary>
[TestClass]
public sealed class SyntaxDriverTests
{
    [TestMethod]
    public void Parse_ValidModule_CapturesTheAstAndExactlyTheCatalogKeys()
    {
        var capture = Run(OpaNetActions.SyntaxParse, "syntax.parse", "source: \"package p\\n\\nallow if input.x == 1\\n\"");

        capture.Keys.Should().Equal(CaptureBuilder.For("syntax.parse").Keys);
        capture.Value("ok").Should().Be(true);
        ((List<object?>)capture.Value("errors")!).Should().BeEmpty();
        capture.Value("roundTripEqual").Should().Be(true);
        capture.Value("errorNodeCount").Should().Be(0L);
        capture.Value("threw").Should().Be(false);
        var ast = JsonText.Write(capture.Value("ast"), "ast");
        ast.Should().Contain("\"package\"").And.Contain("\"rules\"").And.NotContain("\"location\"");
    }

    [TestMethod]
    public void Parse_JsonIncludeLocations_AddsLocationsToTheAst()
    {
        var capture = Run(OpaNetActions.SyntaxParse, "syntax.parse", "source: \"package p\\nallow := true\\n\"\njsonInclude: [locations]");

        JsonText.Write(capture.Value("ast"), "ast").Should().Contain("\"location\"");
    }

    [TestMethod]
    public void Parse_SyntaxError_IsCapturedAsDataWithoutThrowing()
    {
        var capture = Run(OpaNetActions.SyntaxParse, "syntax.parse", "source: \"package p\\n\\nallow if {\\n\"");

        capture.Value("ok").Should().Be(false);
        capture.Value("threw").Should().Be(false);
        capture.Value("ast").Should().BeNull();
        capture.Value("roundTripEqual").Should().Be(true, "the lossless tree prints back its input even with errors");
        var error = (OrderedMap)((List<object?>)capture.Value("errors")!)[0]!;
        error.Value("code").Should().Be("rego_parse_error");
        ((OrderedMap)error.Value("location")!).Value("row").Should().BeOfType<long>();
    }

    [TestMethod]
    public void Parse_DeeplyNestedExpression_IsAParseErrorNotACrash()
    {
        var source = "package p\n\nx := " + new string('(', 1001) + "1" + new string(')', 1001) + "\n";

        var capture = Run(OpaNetActions.SyntaxParse, "syntax.parse", $"source: {Quote(source)}\nregoVersion: 2");

        capture.Value("ok").Should().Be(false);
        capture.Value("threw").Should().Be(false);
        ((OrderedMap)((List<object?>)capture.Value("errors")!)[0]!).Value("code").Should().Be("rego_parse_error");
    }

    [TestMethod]
    public void Parse_AProductException_IsRecordedAsThrew()
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("syntax.parse", "source: package p", run);
        var driver = new SyntaxDriver(run.Begin(CaseKey.From(request)), ServiceSeams.Default(), new ThrowingProduct());

        var capture = driver.Parse(StepReader.For(request));

        capture.Value("threw").Should().Be(true);
        capture.Value("ok").Should().Be(false);
        var error = (OrderedMap)((List<object?>)capture.Value("errors")!)[0]!;
        error.Value("code").Should().Be(SyntaxDriver.ExceptionCode);
        ((string)error.Value("message")!).Should().Contain("InvalidOperationException").And.Contain("parser broke");
    }

    [TestMethod]
    [DataRow("source: package p\nregoVersion: 0", "Rego v1 and v2 only")]
    [DataRow("source: package p\npath: p.rego", "exactly one of")]
    [DataRow("regoVersion: 1", "exactly one of")]
    [DataRow("path: p.rego", "no fixture.workspace")]
    [DataRow("source: package p\njsonInclude: [types]", "'jsonInclude' has types")]
    public void Parse_InvalidParameters_FailTheStep(string yaml, string message)
    {
        var act = () => Run(OpaNetActions.SyntaxParse, "syntax.parse", yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    [TestMethod]
    public void Parse_RelativePath_ReadsFromTheCaseWorkspace()
    {
        using var temp = new TempDirFixture();
        File.WriteAllText(Path.Combine(temp.Path, "p.rego"), "package p\n\nallow := true\n");
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("syntax.parse", "path: p.rego", run);
        run.Begin(CaseKey.From(request)).AddWorkspace(temp.Path, _ => { });

        var capture = (OrderedMap)OpaNetActions.SyntaxParse(request)!;

        capture.Value("ok").Should().Be(true);
    }

    [TestMethod]
    public void Format_RoundTrips_TheSecondOutputEqualsTheFirst()
    {
        var first = Run(OpaNetActions.SyntaxFormat, "syntax.format", "source: \"package   p\\nallow if {   input.x==1 }\\n\"");
        var formatted = (string)first.Value("formatted")!;
        var second = Run(OpaNetActions.SyntaxFormat, "syntax.format", $"source: {Quote(formatted)}");

        first.Keys.Should().Equal(CaptureBuilder.For("syntax.format").Keys);
        first.Value("changed").Should().Be(true);
        first.Value("idempotent").Should().Be(true);
        ((List<object?>)first.Value("errors")!).Should().BeEmpty();
        formatted.Should().StartWith("package p\n");
        second.Value("formatted").Should().Be(formatted);
        second.Value("changed").Should().Be(false);
    }

    [TestMethod]
    public void Format_UnparsableSource_ReturnsItUnchangedWithErrors()
    {
        var capture = Run(OpaNetActions.SyntaxFormat, "syntax.format", "source: \"package p\\nallow if {\\n\"");

        capture.Value("formatted").Should().Be("package p\nallow if {\n");
        capture.Value("changed").Should().Be(false);
        ((OrderedMap)((List<object?>)capture.Value("errors")!)[0]!).Value("code").Should().Be("rego_parse_error");
    }

    [TestMethod]
    public void Format_Range_IsIdempotentForThatRangeEvenWithUnformattedTextOutsideIt()
    {
        var capture = Run(OpaNetActions.SyntaxFormat, "syntax.format", "source: \"package   p\\nx:=1\\ny:=2\\n\"\nrange: { startLine: 2, endLine: 2 }");

        capture.Value("formatted").Should().Be("package   p\nx := 1\ny:=2\n");
        capture.Value("idempotent").Should().Be(true);
    }

    [TestMethod]
    public void Parse_IntegerBeyondDoublePrecision_KeepsEveryDigitInTheAst()
    {
        var capture = Run(OpaNetActions.SyntaxParse, "syntax.parse", "source: \"package p\\n\\nx := 9007199254740993\\n\"");

        JsonText.Write(capture.Value("ast"), "ast").Should().Contain("9007199254740993");
        JsonText.Read("9007199254740993").Should().BeOfType<long>().Which.Should().Be(9007199254740993L);
        JsonText.Read("1.5").Should().BeOfType<double>().Which.Should().Be(1.5);
    }

    [TestMethod]
    public void Read_IntegerBeyondLong_KeepsEveryDigit()
    {
        JsonText.Read("12345678901234567891").Should().BeOfType<decimal>().Which.Should().Be(12345678901234567891m);
        JsonText.Write(JsonText.Read("[12345678901234567891]"), "big").Should().Be("[12345678901234567891]");
        JsonText.Read("1e20").Should().BeOfType<double>();
        JsonText.Read("123456789012345678901234567891").Should().BeOfType<JsonInteger>()
            .Which.ToString().Should().Be("123456789012345678901234567891");
        System.Text.Json.JsonSerializer.Serialize(JsonText.Read("123456789012345678901234567891")).Should().Be("123456789012345678901234567891");
        JsonText.Write(JsonText.Read("[123456789012345678901234567891]"), "big").Should().Be("[123456789012345678901234567891]");
    }

    [TestMethod]
    public void Read_NumberBeyondDouble_KeepsItsLiteral()
    {
        JsonText.Read("1e400").Should().BeOfType<JsonNumber>().Which.ToString().Should().Be("1e400");
        JsonText.Write(JsonText.Read("{\"n\":-1E400}"), "big").Should().Be("{\"n\":-1E400}");
        System.Text.Json.JsonSerializer.Serialize(JsonText.Read("[1e400]")).Should().Be("[1e400]");
        JsonText.Read("1e300").Should().BeOfType<double>();
    }

    [TestMethod]
    [DataRow("range: { startLine: 3, endLine: 2 }", "before its start line")]
    [DataRow("range: { endLine: 2 }", "'range.startLine' is required")]
    [DataRow("range: { startLine: 1, columns: 2 }", "unknown key 'columns'")]
    public void Format_InvalidRange_FailsTheStep(string range, string message)
    {
        var act = () => Run(OpaNetActions.SyntaxFormat, "syntax.format", "source: package p\n" + range);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    private static OrderedMap Run(Func<ActionRequest, object?> handler, string action, string yaml)
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For(action, yaml, run);
        run.Begin(CaseKey.From(request));
        return (OrderedMap)handler(request)!;
    }

    private static string Quote(string text) => JsonText.Write(text, "text");

    private sealed class ThrowingProduct : IProductHost
    {
        public ParseOutcome Parse(ParseSpec spec) => throw new InvalidOperationException("parser broke");

        public FormatOutcome Format(FormatSpec spec) => throw new InvalidOperationException("formatter broke");

        public CompileOutcome Compile(CompileSpec spec) => throw new InvalidOperationException("compiler broke");

        public EngineBuildOutcome BuildEngine(EngineSpec spec) => throw new InvalidOperationException("builder broke");

        public CliOutcome RunCli(CliSpec spec) => throw new InvalidOperationException("cli broke");

        public BundlePackOutcome PackBundle(BundlePackSpec spec) => throw new InvalidOperationException("writer broke");

        public BundleFilesOutcome WriteBundleFiles(BundleFilesSpec spec) => throw new InvalidOperationException("writer broke");

        public BundleReadOutcome ReadBundle(BundleReadSpec spec) => throw new InvalidOperationException("reader broke");

        public IProductStore CreateStore(string dataJson) => throw new InvalidOperationException("store broke");

        public ConformanceRunOutcome RunConformance(ConformanceRunSpec spec) => throw new InvalidOperationException("conformance broke");

        public IProductDesignerHost StartDesignerHost(DesignerHostSpec spec) => throw new InvalidOperationException("designer host broke");

        public FuzzRunOutcome RunFuzz(FuzzRunSpec spec) => throw new NotSupportedException();

        public IReadOnlyList<string> FuzzTargetNames => throw new NotSupportedException();

        public IReadOnlyList<FuzzProgram> GenerateFuzzPrograms(int seed, int count) => throw new NotSupportedException();
    }
}
