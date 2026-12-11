// -----------------------------------------------------------------------
// <copyright file="StaleGoldenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Reflection;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// The gate has no <c>opa</c>, so goldens generated off-gate by <c>scripts/regen-goldens.ps1</c> must fail
/// loudly once an input changes (architecture.md 9.3, R-16, E2E-P1-06). Each golden kind's sidecar records
/// the SHA-256 of every input; these tests recompute them from the embedded bytes.
/// </summary>
[TestClass]
public sealed class StaleGoldenTests
{
    private static readonly Assembly TestAssembly = typeof(StaleGoldenTests).Assembly;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("parse")]
    [DataRow("fmt")]
    [DataRow("eval")]
    [DataRow("cli")]
    [DataRow("capabilities")]
    [DataRow("check")]
    public void CommittedGoldens_MatchTheirInputs(string kind)
    {
        var set = GoldenSet.Load(TestAssembly, kind);

        this.TestContext.WriteLine($"goldens.{kind}: {set.Goldens.Count} goldens from {set.Inputs.Count} inputs (opa {set.Sidecar.Opa})");
        set.Sidecar.Kind.Should().Be(kind);
        set.Inputs.Should().NotBeEmpty();
        set.Goldens.Should().NotBeEmpty();
        set.AssertNotStale();
    }

    [TestMethod]
    public void ParseGoldens_CoverEveryCorpusInput()
    {
        var set = GoldenSet.Load(TestAssembly, "parse");

        set.Sidecar.Inputs.Keys.Should().BeEquivalentTo(EmbeddedCorpus.Load(TestAssembly).Keys);
        set.Goldens.Keys.Should().Contain("logic_operators/rego_v2_import/0/0.json");
    }

    [TestMethod]
    public void ParseGolden_WhoseSidecarHashDiffersFromItsCorpusInput_FailsNamingThatInput()
    {
        var set = GoldenSet.Load(TestAssembly, "parse");
        const string input = "logic_operators/rego_v2_import.yaml";
        var inputs = new Dictionary<string, string>(set.Sidecar.Inputs) { [input] = new string('0', 64) };
        var stale = set with { Sidecar = set.Sidecar with { Inputs = inputs } };

        var act = stale.AssertNotStale;

        act.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Contain($"{input}: input SHA-256 is").And.Contain("regen-goldens.ps1")
            .And.NotContain("negation/");
    }

    [TestMethod]
    public void ParseGolden_WhoseCorpusInputChanged_FailsNamingThatInput()
    {
        var set = GoldenSet.Load(TestAssembly, "parse");
        const string input = "negation/test-not-body-rego-v2.yaml";
        var inputs = set.Inputs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        inputs[input] = [.. inputs[input], (byte)'\n'];

        var act = (set with { Inputs = inputs }).AssertNotStale;

        act.Should().Throw<AssertFailedException>().WithMessage($"*parse goldens are stale (1 problem(s))*{input}: input SHA-256 is*");
    }

    [TestMethod]
    public void EvalGolden_WhoseDifferentialPolicyChanged_FailsNamingThatPolicy()
    {
        var set = GoldenSet.Load(TestAssembly, "eval");
        var inputs = set.Inputs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        inputs["v2_logic.rego"] = [.. inputs["v2_logic.rego"], (byte)'#'];

        var act = (set with { Inputs = inputs }).AssertNotStale;

        act.Should().Throw<AssertFailedException>().WithMessage("*v2_logic.rego: input SHA-256 is*");
    }

    [TestMethod]
    public void NewInput_WithoutGolden_IsStale()
    {
        var set = GoldenSet.Load(TestAssembly, "eval");
        var inputs = set.Inputs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        inputs["new_policy.rego"] = "package p\n"u8.ToArray();

        var problems = set.Sidecar.FindProblems(inputs, set.Goldens.Keys);

        problems.Should().ContainSingle().Which.Should().StartWith("new_policy.rego: input has no entry in eval.meta.json");
    }

    [TestMethod]
    public void RemovedInput_IsStale()
    {
        var set = GoldenSet.Load(TestAssembly, "cli");
        var inputs = set.Inputs.Where(p => p.Key != "broken.rego").ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

        var problems = set.Sidecar.FindProblems(inputs, set.Goldens.Keys);

        problems.Should().ContainSingle().Which.Should().Be("broken.rego: input recorded in cli.meta.json no longer exists");
    }

    [TestMethod]
    public void GoldenWithoutRecordedInput_AndMissingListedGolden_AreStale()
    {
        var parse = GoldenSet.Load(TestAssembly, "parse");
        var eval = GoldenSet.Load(TestAssembly, "eval");

        parse.Sidecar.FindProblems(parse.Inputs, [.. parse.Goldens.Keys, "gone/test-gone/0/0.json"])
            .Should().ContainSingle().Which.Should().StartWith("gone/test-gone/0/0.json: generated from gone/test-gone.yaml");
        parse.Sidecar.FindProblems(parse.Inputs, [.. parse.Goldens.Keys, "stray.json"])
            .Should().ContainSingle().Which.Should().StartWith("stray.json: golden is not described");
        eval.Sidecar.FindProblems(eval.Inputs, eval.Goldens.Keys.Where(k => k != "numbers.json"))
            .Should().ContainSingle().Which.Should().Be("numbers.json: golden listed in eval.meta.json is missing");
    }

    [TestMethod]
    public void GoldensFromAnotherOpaVersion_AreStale()
    {
        var set = GoldenSet.Load(TestAssembly, "fmt");
        var other = set with { Sidecar = set.Sidecar with { Opa = "1.22.0" } };

        var act = other.AssertNotStale;

        act.Should().Throw<AssertFailedException>().WithMessage("*fmt.meta.json: generated by opa 1.22.0*1.23.0*");
    }

    [TestMethod]
    public void CheckFixture_IsAnInputOfTheCheckKindOnly()
    {
        var cli = GoldenSet.Load(TestAssembly, "cli");
        var check = GoldenSet.Load(TestAssembly, "check");
        const string fixture = "args-control/x.rego";

        cli.Inputs.Keys.Should().NotContain(k => k.StartsWith("compile-errors/", StringComparison.Ordinal));
        cli.Sidecar.Inputs.Keys.Should().NotContain(k => k.StartsWith("compile-errors/", StringComparison.Ordinal));
        var inputs = check.Inputs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        inputs[fixture] = [.. inputs[fixture], (byte)'\n'];

        check.Sidecar.FindProblems(inputs, check.Goldens.Keys).Should().ContainSingle().Which.Should().StartWith($"{fixture}: input SHA-256 is");
        cli.AssertNotStale();
    }

    [TestMethod]
    public void CliGoldens_RecordExitCodesAndStderr()
    {
        var set = GoldenSet.Load(TestAssembly, "cli");

        var broken = set.Sidecar.Goldens!["check-broken.txt"];
        broken.ExitCode.Should().NotBe(0);
        broken.Stderr.Should().Be("check-broken.txt.stderr");
        EmbeddedCorpus.Text(set.Goldens["check-broken.txt.stderr"]).Should().Contain("rego_parse_error");
        set.Sidecar.Goldens["eval-authz.json"].Args.Should()
            .Equal("eval", "-d", "policy/", "-i", "input.json", "data.authz.allow", "--format", "json");
        set.Sidecar.Goldens["eval-authz.json"].ExitCode.Should().Be(0);
    }

    [TestMethod]
    [DataRow("empty", 1)]
    [DataRow("comments", 1)]
    [DataRow("package-only", 0)]
    [DataRow("broken", 1)]
    [DataRow("unterminated", 1)]
    [DataRow("metadata-invalid-yaml", 1)]
    [DataRow("metadata-scope-nowhere", 1)]
    [DataRow("metadata-rule-above-package", 1)]
    public void ParseErrorGoldens_RecordOpaParseOfTheirFixture(string file, int exitCode)
    {
        var set = GoldenSet.Load(TestAssembly, "cli");
        var name = $"parse-errors/{file}.json";

        var entry = set.Sidecar.Goldens![name];

        entry.Args.Should().Equal("parse", "--format", "json", $"parse-errors/{file}.rego");
        entry.Inputs.Should().Equal("commands.json", $"parse-errors/{file}.rego");
        entry.ExitCode.Should().Be(exitCode);
        if (exitCode == 0)
        {
            entry.Stderr.Should().BeNull();
            set.Goldens[name].Should().NotBeEmpty();
        }
        else
        {
            set.Goldens[name].Should().BeEmpty("opa parse writes its errors to stderr");
            EmbeddedCorpus.Text(set.Goldens[entry.Stderr!]).Should().Contain("\"code\": \"rego_parse_error\"")
                .And.Contain($"\"file\": \"parse-errors/{file}.rego\"");
        }
    }

    [TestMethod]
    public void CapabilitiesGolden_IsTheCheckReportOpaWritesToStderr()
    {
        var set = GoldenSet.Load(TestAssembly, "capabilities");
        const string name = "missing-template-strings-and-future-keywords.json";

        var entry = set.Sidecar.Goldens![name];

        entry.Stream.Should().Be("stderr");
        entry.Stderr.Should().BeNull();
        entry.ExitCode.Should().Be(1);
        entry.Args.Should().Equal("check", "--capabilities", "caps.json", "--format", "json", "templates.rego");
        var text = EmbeddedCorpus.Text(set.Goldens[name]);
        text.Should().StartWith("{\n  \"errors\": [").And.NotContain("illegal capabilities", "the rego_v1 feature is in caps.json (D-29 (c))");
        var error = System.Text.Json.Nodes.JsonNode.Parse(text)!["errors"]!.AsArray().Should().ContainSingle().Subject!;
        error["code"]!.GetValue<string>().Should().Be("rego_parse_error");
        error["message"]!.GetValue<string>().Should().Be("template strings are not supported by current capabilities");
        error["location"]!.ToJsonString().Should().Be("{\"file\":\"templates.rego\",\"row\":5,\"col\":8}");
        error["details"]!["line"]!.GetValue<string>().Should().Be("msg := $\"x\"");
        error["details"]!["idx"]!.GetValue<int>().Should().Be(7);
    }

    [TestMethod]
    [DataRow("recursion-functions", "rego_recursion_error")]
    [DataRow("recursion-packages", "rego_recursion_error")]
    [DataRow("recursion-import", "rego_recursion_error")]
    [DataRow("recursion-comprehension", "rego_recursion_error")]
    [DataRow("recursion-refheads", "rego_recursion_error")]
    [DataRow("recursion-control", null)]
    [DataRow("args-count-type", "rego_type_error")]
    [DataRow("args-upper-arity", "rego_type_error")]
    [DataRow("args-concat-type", "rego_type_error")]
    [DataRow("args-function-arity", "rego_type_error")]
    [DataRow("args-count-arity", "rego_type_error")]
    [DataRow("args-control", null)]
    public void CheckGoldens_AreTheReportOpaCheckWritesForTheStagedSet(string set, string? code)
    {
        var goldens = GoldenSet.Load(TestAssembly, "check");
        var name = $"{set}.json";

        var entry = goldens.Sidecar.Goldens![name];

        goldens.Sidecar.InputRoot.Should().Be("cli/compile-errors");
        entry.Args.Should().Equal("check", "--format", "json", "set");
        entry.Stream.Should().Be("stderr");
        entry.Stderr.Should().BeNull();
        entry.Inputs.Should().Contain("commands.json").And.Contain(i => i.StartsWith($"{set}/", StringComparison.Ordinal));
        if (code is null)
        {
            entry.ExitCode.Should().Be(0);
            goldens.Goldens[name].Should().BeEmpty();
        }
        else
        {
            entry.ExitCode.Should().Be(1);
            EmbeddedCorpus.Text(goldens.Goldens[name]).Should().Contain($"\"code\": \"{code}\"")
                .And.Contain("\"file\": \"set/").And.NotContain("\\\\");
        }
    }

    [TestMethod]
    [DataRow("parse", ".json")]
    [DataRow("fmt", ".rego")]
    public void CorpusGoldens_CoverExactlyTheModuleInventory(string kind, string extension)
    {
        var set = GoldenSet.Load(TestAssembly, kind);

        set.Sidecar.Modules!.Keys.Should().BeEquivalentTo(set.Sidecar.Inputs.Keys);
        set.Sidecar.Modules.Values.Sum(c => c.Sum()).Should().Be(set.Goldens.Count);
        set.Goldens.Keys.Should().OnlyContain(n => n.EndsWith(extension, StringComparison.Ordinal) || n.EndsWith(".error.txt", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("parse", ".json")]
    [DataRow("fmt", ".rego")]
    public void CorpusGolden_MissingForAModule_IsStale(string kind, string extension)
    {
        var set = GoldenSet.Load(TestAssembly, kind);
        const string module = "aggregates/test-aggregates-0001/0/0";
        set.Goldens.Should().ContainKey(module + extension);

        var problems = set.Sidecar.FindProblems(set.Inputs, set.Goldens.Keys.Where(k => k != module + extension));

        problems.Should().ContainSingle().Which.Should()
            .Be($"{module}: {kind} golden for module 0 of case 0 of aggregates/test-aggregates-0001.yaml is missing; regenerate with scripts/regen-goldens.ps1");
        var act = (set with { Goldens = set.Goldens.Where(g => g.Key != module + extension).ToDictionary() }).AssertNotStale;
        act.Should().Throw<AssertFailedException>().WithMessage($"*{module}: {kind} golden for module 0*is missing*");
    }

    [TestMethod]
    public void CorpusGoldens_DuplicateOrOutsideTheInventory_AreStale()
    {
        var set = GoldenSet.Load(TestAssembly, "parse");
        const string module = "aggregates/test-aggregates-0001/0/0";

        set.Sidecar.FindProblems(set.Inputs, [.. set.Goldens.Keys, module + ".error.txt"])
            .Should().ContainSingle().Which.Should().StartWith($"{module}: 2 parse goldens ({module}.error.txt, {module}.json)");
        set.Sidecar.FindProblems(set.Inputs, [.. set.Goldens.Keys, "aggregates/test-aggregates-0001/0/99.json"])
            .Should().ContainSingle().Which.Should().Be("aggregates/test-aggregates-0001/0/99.json: golden is not a module in the parse.meta.json inventory");
    }

    [TestMethod]
    public void CorpusInput_WithoutModuleInventory_IsStale()
    {
        var set = GoldenSet.Load(TestAssembly, "parse");
        const string input = "aggregates/test-aggregates-0001.yaml";
        var modules = set.Sidecar.Modules!.Where(m => m.Key != input).ToDictionary();
        var sidecar = set.Sidecar with { Modules = modules };

        sidecar.FindProblems(set.Inputs, set.Goldens.Keys).Should()
            .Contain($"{input}: input has no module inventory in parse.meta.json; regenerate with scripts/regen-goldens.ps1")
            .And.Contain($"aggregates/test-aggregates-0001/0/0.json: golden is not a module in the parse.meta.json inventory");
    }

    [TestMethod]
    public void Parse_RejectsUnknownLayout_AndExplicitLayoutWithoutGoldens()
    {
        const string head = """{"schema":1,"kind":"k","opa":"1.23.0","golden":"g","inputRoot":"r","inputs":{},""";

        FluentActions.Invoking(() => GoldenSidecar.Parse(head + "\"layout\":\"flat\"}"))
            .Should().Throw<InvalidDataException>().WithMessage("*unknown layout 'flat'*");
        FluentActions.Invoking(() => GoldenSidecar.Parse(head + "\"layout\":\"explicit\"}"))
            .Should().Throw<InvalidDataException>().WithMessage("*no 'goldens'*");
        FluentActions.Invoking(() => GoldenSidecar.Parse(head + $"\"layout\":\"{GoldenSidecar.CorpusModuleLayout}\"}}"))
            .Should().Throw<InvalidDataException>().WithMessage("*no 'modules' inventory*");
        FluentActions.Invoking(() => GoldenSidecar.Parse("""{"schema":1}"""))
            .Should().Throw<InvalidDataException>();
    }
}
