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

    private static (int Exit, string StdOut, string StdErr) Run(string[] args)
    {
        var files = new InMemoryFileSystemView(new Dictionary<string, string>
        {
            ["p.rego"] = Policy,
            ["messy.rego"] = "package m\nx := 1\n",
            ["in.json"] = "{\"user\": \"alice\"}",
            ["d.json"] = "{\"cfg\": {\"level\": 3}}",
            ["unsafe.rego"] = "package u\n\np if x > 1\n",
            ["imports.rego"] = "package i\n\nimport data.used\nimport data.unused\n\np if used.x\n",
            ["caps.json"] =
                "{\"builtins\": [{\"name\": \"opanet_test_no_such_builtin\", \"decl\": {\"type\": \"function\", \"args\": [], \"result\": {\"type\": \"any\"}}}]}",
        });
        var console = new StringConsole();
        var exit = CliApp.Run(args, console, files);
        return (exit, console.StdOut, console.StdErr);
    }
}
