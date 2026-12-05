// -----------------------------------------------------------------------
// <copyright file="Verbs.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using CommandLine;

/// <summary>Flags shared by the commands that parse Rego (architecture.md 2.9).</summary>
internal abstract class RegoVerb
{
    [Option("rego-version", Default = 2, HelpText = "Rego version modules and queries are parsed at: 1 or 2.")]
    public int RegoVersion { get; set; }
}

[Verb("eval", HelpText = "Evaluate a Rego query.")]
internal sealed class EvalVerb : RegoVerb
{
    // Max = 1 keeps a -d from swallowing the positional query in help/usage; CliApp collects repeated -d/-b itself.
    [Option('d', "data", Max = 1, HelpText = "Policy or data file or directory (repeatable).")]
    public IEnumerable<string> Data { get; set; } = [];

    [Option('b', "bundle", Max = 1, HelpText = "Bundle directory or .tar.gz file (repeatable).")]
    public IEnumerable<string> Bundles { get; set; } = [];

    [Option('i', "input", HelpText = "Input document (JSON file).")]
    public string? Input { get; set; }

    [Option('f', "format", Default = "json", HelpText = "Output format: json or pretty.")]
    public string Format { get; set; } = "json";

    [Option("capabilities", HelpText = "Capabilities JSON file, or an OPA version such as v1.23.0.")]
    public string? Capabilities { get; set; }

    [Option("fail", HelpText = "Exit 1 when the result is undefined.")]
    public bool Fail { get; set; }

    [Option("fail-defined", HelpText = "Exit 1 when the result is defined.")]
    public bool FailDefined { get; set; }

    [Value(0, MetaName = "query", Required = true, HelpText = "The query, e.g. data.authz.allow.")]
    public string Query { get; set; } = string.Empty;

    // Captures surplus positional arguments so that Commands can reject them (opa eval takes exactly one query).
    [Value(1, MetaName = "extra", Hidden = true)]
    public IEnumerable<string> Extra { get; set; } = [];
}

[Verb("fmt", HelpText = "Format Rego files as opa fmt does.")]
internal sealed class FmtVerb : RegoVerb
{
    [Option('w', "write", HelpText = "Overwrite each file with its formatted text.")]
    public bool Write { get; set; }

    [Option('l', "list", HelpText = "List the files whose formatting differs.")]
    public bool List { get; set; }

    [Option("fail", HelpText = "Exit 1 when a file's formatting differs.")]
    public bool Fail { get; set; }

    [Value(0, MetaName = "path", Min = 1, HelpText = "Rego files or directories.")]
    public IEnumerable<string> Paths { get; set; } = [];
}

[Verb("check", HelpText = "Parse and compile Rego files and report errors.")]
internal sealed class CheckVerb : RegoVerb
{
    [Option("strict", HelpText = "Also report unused and duplicate imports.")]
    public bool Strict { get; set; }

    [Option('s', "schema", HelpText = "Schema file (bound to input) or directory of schemas.")]
    public string? Schema { get; set; }

    [Option('f', "format", Default = "pretty", HelpText = "Output format: pretty or json.")]
    public string Format { get; set; } = "pretty";

    [Option("capabilities", HelpText = "Capabilities JSON file, or an OPA version such as v1.23.0.")]
    public string? Capabilities { get; set; }

    [Value(0, MetaName = "path", Min = 1, HelpText = "Rego files or directories.")]
    public IEnumerable<string> Paths { get; set; } = [];
}

[Verb("parse", HelpText = "Print the AST of a Rego file.")]
internal sealed class ParseVerb : RegoVerb
{
    [Option('f', "format", Default = "json", HelpText = "Output format: json.")]
    public string Format { get; set; } = "json";

    [Value(0, MetaName = "file", Required = true, HelpText = "The Rego file.")]
    public string File { get; set; } = string.Empty;

    [Value(1, MetaName = "extra", Hidden = true)]
    public IEnumerable<string> Extra { get; set; } = [];
}

[Verb("build", HelpText = "Build a .tar.gz bundle.")]
internal sealed class BuildVerb : RegoVerb
{
    [Option('b', "bundle", Max = 1, HelpText = "Bundle directory (repeatable).")]
    public IEnumerable<string> Bundles { get; set; } = [];

    [Option('o', "output", Default = "bundle.tar.gz", HelpText = "Output file.")]
    public string Output { get; set; } = "bundle.tar.gz";

    [Value(0, MetaName = "path", HelpText = "Further directories or files to include.")]
    public IEnumerable<string> Paths { get; set; } = [];
}
