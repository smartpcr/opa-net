// -----------------------------------------------------------------------
// <copyright file="CliExitCodeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>Exit codes 0/1/2 (architecture.md 2.9) and in-process command behavior over an in-memory file view.</summary>
[TestClass]
public sealed class CliExitCodeTests
{
    private const string Policy = "package authz\n\nallow if input.user == \"alice\"\n";

    [TestMethod]
    public void Eval_InvalidRegoVersion_ExitsTwoAndNamesTheCode()
    {
        var (exit, _, stderr) = Run(["eval", "-d", "p.rego", "--rego-version", "0", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Usage);
        stderr.Should().Contain("opanet_invalid_rego_version");
    }

    [TestMethod]
    public void Eval_FailOnUndefined_ExitsOne()
    {
        var (exit, stdout, _) = Run(["eval", "--fail", "-d", "p.rego", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Error);
        stdout.Should().Be("{}\n");
    }

    [TestMethod]
    public void Eval_FailDefinedOnDefined_ExitsOne()
    {
        var (exit, _, _) = Run(["eval", "--fail-defined", "-d", "p.rego", "-i", "in.json", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Error);
    }

    [TestMethod]
    public void Eval_FailOnDefined_ExitsZero()
    {
        var (exit, _, _) = Run(["eval", "--fail", "-d", "p.rego", "-i", "in.json", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Ok);
    }

    [TestMethod]
    public void Eval_RepeatedDataFlags_LoadsEveryPath()
    {
        var (exit, stdout, stderr) = Run(["eval", "-d", "p.rego", "-d", "d.json", "data.cfg.level", "--format", "pretty"]);

        exit.Should().Be(ExitCodes.Ok, stdout + stderr);
        stdout.Should().Be("3\n");
    }

    [TestMethod]
    public void Eval_PrettyUndefined_PrintsUndefined()
    {
        var (exit, stdout, _) = Run(["eval", "-d", "p.rego", "--format", "pretty", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Ok);
        stdout.Should().Be("undefined\n");
    }

    [TestMethod]
    public void Eval_CompileError_PrintsJsonErrorsAndExitsOne()
    {
        var (exit, stdout, _) = Run(["eval", "-d", "unsafe.rego", "data.u.p"]);

        exit.Should().Be(ExitCodes.Error);
        stdout.Should().Contain("\"errors\"").And.Contain("rego_unsafe_var_error");
    }

    [TestMethod]
    public void Eval_MissingBuiltins_ExitsTwo()
    {
        var (exit, _, stderr) = Run(["eval", "--capabilities", "caps.json", "-d", "p.rego", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Usage);
        stderr.Should().Contain("opanet_missing_builtins");
    }

    [TestMethod]
    public void Eval_UnknownFlag_ExitsTwo()
    {
        var (exit, _, _) = Run(["eval", "--no-such-flag", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Usage);
    }

    [TestMethod]
    public void Eval_MissingDataPath_ExitsOne()
    {
        var (exit, _, stderr) = Run(["eval", "-d", "nope/", "data.authz.allow"]);

        exit.Should().Be(ExitCodes.Error);
        stderr.Should().Contain("nope/");
    }

    [TestMethod]
    public void UnknownVerb_ExitsTwo() => Run(["frobnicate"]).Exit.Should().Be(ExitCodes.Usage);

    [TestMethod]
    public void Check_Strict_ReportsUnusedImport()
    {
        var (lenient, _, _) = Run(["check", "imports.rego"]);
        var (exit, _, stderr) = Run(["check", "--strict", "imports.rego"]);

        lenient.Should().Be(ExitCodes.Ok);
        exit.Should().Be(ExitCodes.Error);
        stderr.Should().Contain("rego_compile_error").And.Contain("import data.unused unused");
    }

    [TestMethod]
    public void Check_UnsafeVariable_ReportsOnStandardError()
    {
        var (exit, stdout, stderr) = Run(["check", "unsafe.rego"]);

        exit.Should().Be(ExitCodes.Error);
        stdout.Should().BeEmpty();
        stderr.Should().StartWith("1 error occurred: unsafe.rego:3: rego_unsafe_var_error:");
    }

    [TestMethod]
    public void Fmt_List_PrintsOnlyFilesThatChange()
    {
        var (exit, stdout, _) = Run(["fmt", "-l", "p.rego", "messy.rego"]);

        exit.Should().Be(ExitCodes.Ok);
        stdout.Should().Be("messy.rego\n");
    }

    [TestMethod]
    [DataRow("eval", "-d", "--format", "json", "true")]
    [DataRow("eval", "true", "-d")]
    [DataRow("eval", "-b", "--fail", "true")]
    [DataRow("eval", "true", "--bundle")]
    [DataRow("eval", "--data=", "true")]
    [DataRow("build", "-b", "-o", "x.tar.gz")]
    public void RepeatableFlagWithoutValue_ExitsTwo(params string[] args)
    {
        var (exit, _, stderr) = Run(args);

        exit.Should().Be(ExitCodes.Usage);
        stderr.Should().Contain("flag needs an argument");
    }

    [TestMethod]
    public void Eval_CompactAndRepeatedDataFlags_LoadEveryPath()
    {
        var compact = Run(["eval", "data.authz.allow", "-dp.rego", "-i", "in.json", "--format", "pretty"]);
        var mixed = Run(["eval", "-dp.rego", "--data=d.json", "-d", "in.json", "-d=messy.rego", "data.cfg.level", "--format", "pretty"]);

        compact.Exit.Should().Be(ExitCodes.Ok, compact.StdErr);
        compact.StdOut.Should().Be("true\n");
        mixed.Exit.Should().Be(ExitCodes.Ok, mixed.StdOut + mixed.StdErr);
        mixed.StdOut.Should().Be("3\n");
    }

    [TestMethod]
    [DataRow("eval", "-d", "p.rego", "true", "false")]
    [DataRow("parse", "p.rego", "messy.rego")]
    public void SurplusPositionalArguments_ExitTwo(params string[] args)
    {
        var (exit, stdout, stderr) = Run(args);

        exit.Should().Be(ExitCodes.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("expected exactly one");
    }

    [TestMethod]
    public void Check_Strict_ReportsUnusedAssignmentAndArgument()
    {
        var (lenient, _, _) = Run(["check", "unused.rego"]);
        var (exit, _, stderr) = Run(["check", "--strict", "unused.rego"]);

        lenient.Should().Be(ExitCodes.Ok);
        exit.Should().Be(ExitCodes.Error);
        stderr.Should().StartWith("2 errors occurred:")
            .And.Contain("unused.rego:3: rego_compile_error: assigned var x unused")
            .And.Contain("unused.rego:5: rego_compile_error: unused argument a. (hint: use _ (wildcard variable) instead)")
            .And.NotContain("var y").And.NotContain("argument b").And.NotContain("argument _");
    }

    [TestMethod]
    public void Eval_MalformedBundle_ReportsParseErrorAndExitsOne()
    {
        var (exit, stdout, _) = Run(["eval", "-b", "badbundle/", "data.b.p"]);

        exit.Should().Be(ExitCodes.Error);
        stdout.Should().Contain("\"errors\"").And.Contain("rego_parse_error");
    }

    [TestMethod]
    [DataRow("badbundle/", "rego_parse_error")]
    [DataRow("unsafebundle/", "rego_unsafe_var_error")]
    public void Build_PolicyThatDoesNotCompile_ExitsOneAndWritesNoArchive(string bundle, string code)
    {
        var files = NewFiles();
        var console = new StringConsole();

        var exit = CliApp.Run(["build", "-b", bundle, "-o", "out.tar.gz"], console, files);

        exit.Should().Be(ExitCodes.Error);
        console.StdErr.Should().Contain(code);
        files.FileExists("out.tar.gz").Should().BeFalse();
    }

    [TestMethod]
    [DataRow("package p\n\nallow if { x := 1; ys := [x | x := 2]; count(ys) > 0 }\n", "s.rego:3:")]
    [DataRow("package p\n\nx if { x := 1; true }\n", "s.rego:3:")]
    [DataRow("package p\n\nallow := [1 | x := 1]\n", "s.rego:3:")]
    [DataRow("package p\n\nf(x) := [x | x := 1]\n", "unused argument x.")]
    public void Check_Strict_ResolvesVariablesByScope(string policy, string expected)
    {
        var files = NewFiles();
        files.WriteAllBytes("s.rego", System.Text.Encoding.UTF8.GetBytes(policy));
        var lenient = CliApp.Run(["check", "s.rego"], new StringConsole(), files);
        var console = new StringConsole();

        var exit = CliApp.Run(["check", "--strict", "s.rego"], console, files);

        lenient.Should().Be(ExitCodes.Ok);
        exit.Should().Be(ExitCodes.Error);
        console.StdErr.Should().StartWith("1 error occurred:").And.Contain(expected);
    }

    [TestMethod]
    [DataRow("package p\n\nallow if { x := 1; ys := [y | some y in [x]]; count(ys) > 0 }\n")]
    [DataRow("package p\n\nr := x if { x := 1 }\n")]
    [DataRow("package p\n\nf(x) := y if { y := x }\n")]
    [DataRow("package p\n\nallow if { x := 1; every v in [1] { v > x } }\n")]
    public void Check_Strict_AcceptsVariablesUsedInNestedScopesAndHead(string policy)
    {
        var files = NewFiles();
        files.WriteAllBytes("s.rego", System.Text.Encoding.UTF8.GetBytes(policy));
        var console = new StringConsole();

        CliApp.Run(["check", "--strict", "s.rego"], console, files).Should().Be(ExitCodes.Ok, console.StdErr);
    }

    [TestMethod]
    [DataRow("and")]
    [DataRow("or")]
    public void Check_Strict_ScopesEachLogicalOperandSeparately(string op)
    {
        var files = NewFiles();
        var policy = $"package p\n\nallow if {{ {{ x := 1; x > 0 }} {op} {{ x := 2; true }} }}\n";
        files.WriteAllBytes("s.rego", System.Text.Encoding.UTF8.GetBytes(policy));
        var lenient = CliApp.Run(["check", "s.rego"], new StringConsole(), files);
        var console = new StringConsole();

        var exit = CliApp.Run(["check", "--strict", "s.rego"], console, files);

        lenient.Should().Be(ExitCodes.Ok, "the policy is valid");
        exit.Should().Be(ExitCodes.Error);
        console.StdErr.Should().StartWith("1 error occurred:")
            .And.Contain("s.rego:3: rego_compile_error: assigned var x unused");
    }

    [TestMethod]
    [DataRow("--data")]
    [DataRow("-d")]
    public void Build_DataFlag_IsUnknownAndWritesNoArchive(string flag)
    {
        var files = NewFiles();
        var console = new StringConsole();

        var exit = CliApp.Run(["build", flag, "unsafe.rego", "p.rego", "-o", "ignored.tar.gz"], console, files);

        exit.Should().Be(ExitCodes.Usage);
        files.FileExists("ignored.tar.gz").Should().BeFalse();
    }

    [TestMethod]
    public void Build_TwoBundlesWithManifestsAndDisjointRoots_MergesThem()
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string>
        {
            ["a/.manifest"] = "{\"roots\": [\"a\"], \"rego_version\": 1}",
            ["a/data.json"] = "{\"a\": {\"level\": 1}}",
            ["a/policy.rego"] = "package a\n\nimport rego.v1\n\ndoubled := data.a.level * 2\n",
            ["b/.manifest"] = "{\"roots\": [\"b\"]}",
            ["b/data.json"] = "{\"b\": {\"level\": 2}}",
            ["b/policy.rego"] = "package b\n\ndoubled := data.b.level * 2\n",
        });
        var build = new StringConsole();
        var eval = new StringConsole();

        var exit = CliApp.Run(["build", "-b", "a", "-b", "b", "-o", "out.tar.gz"], build, files);
        var evalExit = CliApp.Run(["eval", "-b", "out.tar.gz", "data.a.doubled * 10 + data.b.doubled", "--format", "pretty"], eval, files);

        exit.Should().Be(ExitCodes.Ok, build.StdErr);
        evalExit.Should().Be(ExitCodes.Ok, eval.StdOut + eval.StdErr);
        eval.StdOut.Should().Be("24\n");
    }

    [TestMethod]
    public void Build_TwoBundlesWithOverlappingRoots_ExitsOneAndWritesNoArchive()
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string>
        {
            ["a/policy.rego"] = "package a\n\nx := 1\n",
            ["b/policy.rego"] = "package b\n\nx := 2\n",
        });
        var console = new StringConsole();

        var exit = CliApp.Run(["build", "-b", "a", "-b", "b", "-o", "out.tar.gz"], console, files);

        exit.Should().Be(ExitCodes.Error);
        console.StdErr.Should().Contain("overlapped roots");
        files.FileExists("out.tar.gz").Should().BeFalse();
    }

    [TestMethod]
    public void Build_PlainPathsWithTheSameBundlePath_ExitsTwo()
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string>
        {
            ["a/policy.rego"] = "package a\n\nx := 1\n",
            ["b/policy.rego"] = "package b\n\nx := 2\n",
        });
        var console = new StringConsole();

        var exit = CliApp.Run(["build", "a/policy.rego", "b/policy.rego", "-o", "out.tar.gz"], console, files);

        exit.Should().Be(ExitCodes.Usage);
        console.StdErr.Should().Contain("'a/policy.rego' and 'b/policy.rego' both map to bundle file 'policy.rego'");
        files.FileExists("out.tar.gz").Should().BeFalse();
    }

    [TestMethod]
    public void Eval_ZeroByteBundleArchive_NamesTheBundleCodeOnStderr()
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string> { ["empty.tar.gz"] = string.Empty });
        var console = new StringConsole();

        var exit = CliApp.Run(["eval", "-b", "empty.tar.gz", "data.x.allow"], console, files);

        exit.Should().Be(ExitCodes.Error);
        console.StdOut.Should().BeEmpty();
        console.StdErr.Should().StartWith("error: opanet_invalid_bundle: ").And.Contain("is not a valid .tar.gz");
    }

    [TestMethod]
    public void Parse_JsonFormat_WritesTheErrorsAsOpasJsonReportToStderr()
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string> { ["p.rego"] = "package p\n\nevery := 1\n" });
        var console = new StringConsole();

        var exit = CliApp.Run(["parse", "--format", "json", "--rego-version", "1", "p.rego"], console, files);

        exit.Should().Be(ExitCodes.Error);
        console.StdOut.Should().BeEmpty();
        using var report = System.Text.Json.JsonDocument.Parse(console.StdErr);
        var error = report.RootElement.GetProperty("errors").EnumerateArray().Should().ContainSingle().Subject;
        error.GetProperty("code").GetString().Should().Be("rego_parse_error");
        error.GetProperty("location").GetProperty("row").GetInt32().Should().Be(3);
        error.GetProperty("location").GetProperty("col").GetInt32().Should().Be(1);
        error.GetProperty("details").GetProperty("line").GetString().Should().Be("every := 1");
        error.GetProperty("details").GetProperty("idx").GetInt32().Should().Be(0);
    }

    // The PAR-014 shapes, as the goldens cli/parse-v1-{bare-body,partial-set,partial-object}.json.stderr report them.
    [TestMethod]
    [DataRow("p { true }", "`if` keyword is required before rule body")]
    [DataRow("deny[msg] { msg := \"x\" }", "`if` keyword is required before rule body|`contains` keyword is required for partial set rules")]
    [DataRow("q[k] = v { k := \"a\"; v := 1 }", "`if` keyword is required before rule body")]
    public void Parse_JsonFormat_ReportsTheV1KeywordChecksWithoutDetails(string rule, string expected)
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string> { ["p.rego"] = $"package p\n\n{rule}\n" });
        var console = new StringConsole();

        var exit = CliApp.Run(["parse", "--format", "json", "--rego-version", "1", "p.rego"], console, files);

        exit.Should().Be(ExitCodes.Error);
        console.StdOut.Should().BeEmpty();
        using var report = System.Text.Json.JsonDocument.Parse(console.StdErr);
        var errors = report.RootElement.GetProperty("errors").EnumerateArray().ToList();
        string.Join("|", errors.Select(e => e.GetProperty("message").GetString())).Should().Be(expected);
        errors.Select(e => (e.GetProperty("location").GetProperty("row").GetInt32(), e.GetProperty("location").GetProperty("col").GetInt32()))
            .Should().AllBeEquivalentTo((3, 1));
        errors.Select(e => e.TryGetProperty("details", out var details)).Should().AllBeEquivalentTo(false);
    }

    [TestMethod]
    public void Check_JsonFormat_EscapesTheRecursionMessageAsGoAndWritesNoDetails()
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string> { ["x.rego"] = "package x\n\np if q\n\nq if p\n" });
        var console = new StringConsole();

        var exit = CliApp.Run(["check", "--format", "json", "x.rego"], console, files);

        exit.Should().Be(ExitCodes.Error);
        console.StdErr.Should().Contain("rego_recursion_error").And.Contain("data.x.p -\\u003e data.x.q").And.NotContain("->");
        console.StdErr.Should().NotContain("\"details\"");
    }

    [TestMethod]
    [DataRow("a<b>c&d", "\"a\\u003cb\\u003ec\\u0026d\"")]
    [DataRow("line\u2028para\u2029end", "\"line\\u2028para\\u2029end\"")]
    [DataRow("q\"b\\t\tn\nr\rc\u0001", "\"q\\\"b\\\\t\\tn\\nr\\rc\\u0001\"")]
    [DataRow("caf\u00e9 \ud83d\ude00", "\"caf\u00e9 \ud83d\ude00\"")]
    public void GoJsonString_EscapesAsGoJsonMarshal(string value, string expected) =>
        OutputWriter.GoJsonString(value).Should().Be(expected);

    [TestMethod]
    public void GoJsonString_WritesALoneSurrogateAsTheReplacementCharacter() =>
        OutputWriter.GoJsonString("lone \ud83d").Should().Be("\"lone \\ufffd\"");

    private static (int Exit, string StdOut, string StdErr) Run(string[] args)
    {
        var console = new StringConsole();
        var exit = CliApp.Run(args, console, NewFiles());
        return (exit, console.StdOut, console.StdErr);
    }

    private static InMemoryFileSystemView NewFiles() =>
        new(new Dictionary<string, string>
        {
            ["p.rego"] = Policy,
            ["messy.rego"] = "package m\nx := 1\n",
            ["in.json"] = "{\"user\": \"alice\"}",
            ["d.json"] = "{\"cfg\": {\"level\": 3}}",
            ["unsafe.rego"] = "package u\n\np if x > 1\n",
            ["imports.rego"] = "package i\n\nimport data.used\nimport data.unused\n\np if used.x\n",
            ["unused.rego"] =
                "package s\n\nallow if { x := 1; y := 2; y > 1 }\n\nf(a, b, _) := b\n",
            ["badbundle/b.rego"] = "package b\n\np if {\n",
            ["unsafebundle/u.rego"] = "package u\n\np if x > 1\n",
            ["caps.json"] =
                "{\"builtins\": [{\"name\": \"opanet_test_no_such_builtin\", \"decl\": {\"type\": \"function\", \"args\": [], \"result\": {\"type\": \"any\"}}}]}",
        });
}
