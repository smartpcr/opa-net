// -----------------------------------------------------------------------
// <copyright file="Commands.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using System.Globalization;
using System.Text;
using System.Text.Json;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>The command implementations behind <see cref="CliApp"/> (architecture.md 4.3).</summary>
internal sealed class Commands(IConsole console, IFileSystemView files)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary><c>opanet eval</c>: prints the <c>opa eval --format json</c> shape.</summary>
    public int Eval(EvalVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        RejectExtra("eval", "query", verb.Extra);
        var pretty = ParseFormat(verb.Format, "json", "pretty") == "pretty";
        var builder = new RegoEngineBuilder().WithRegoVersion(version);
        if (verb.Capabilities is not null)
        {
            builder.WithCapabilities(this.LoadCapabilities(verb.Capabilities));
        }

        var input = verb.Input is null ? null : RegoJson.Parse(files.ReadAllBytes(verb.Input));
        ResultSet results;
        try
        {
            foreach (var path in verb.Data)
            {
                this.AddPolicyPath(builder, path, includeData: true);
            }

            foreach (var path in verb.Bundles)
            {
                builder.AddBundle(BundleReader.Read(this.OpenBundle(path), version));
            }

            var query = builder.Build().Prepare(verb.Query);
            results = query.EvaluateAsync(input).GetAwaiter().GetResult();
        }
        catch (RegoCompileException ex)
        {
            this.WriteEvalErrors(ex.Errors, pretty, ex.Message);
            return ExitCodes.Error;
        }
        catch (RegoEvalException ex)
        {
            this.WriteEvalErrors([ex.ToDiagnostic()], pretty, ex.ToString());
            return ExitCodes.Error;
        }

        console.Out.Write(pretty ? OutputWriter.PrettyResult(results) : OutputWriter.JsonResult(results));
        return (verb.Fail && results.IsUndefined) || (verb.FailDefined && !results.IsUndefined)
            ? ExitCodes.Error
            : ExitCodes.Ok;
    }

    /// <summary><c>opanet fmt</c>: prints, lists (<c>-l</c>) or rewrites (<c>-w</c>) the <c>opa fmt</c> text.</summary>
    public int Fmt(FmtVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        var exit = ExitCodes.Ok;
        foreach (var path in this.ExpandRegoFiles(verb.Paths))
        {
            var source = Utf8.GetString(files.ReadAllBytes(path));
            var tree = Parser.Instance.Parse(SourceText.From(source, path), new ParserOptions(version));
            var errors = OutputWriter.WithParseDetails(tree.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), _ => source);
            if (errors.Count > 0)
            {
                console.Error.WriteLine("failed to parse Rego: " + OutputWriter.ErrorText(errors, duringLoading: false));
                exit = ExitCodes.Error;
                continue;
            }

            var formatted = Formatter.Format(tree);
            var changed = !string.Equals(formatted, source, StringComparison.Ordinal);
            if (verb.List && changed)
            {
                console.Out.WriteLine(path);
            }

            if (verb.Write && changed)
            {
                files.WriteAllBytes(path, Utf8.GetBytes(formatted));
            }

            if (!verb.Write && !verb.List)
            {
                console.Out.Write(formatted);
            }

            if (verb.Fail && changed)
            {
                exit = ExitCodes.Error;
            }
        }

        return exit;
    }

    /// <summary><c>opanet check</c>: compiles the modules; prints errors to standard error.</summary>
    public int Check(CheckVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        var json = ParseFormat(verb.Format, "pretty", "json") == "json";
        var builder = new RegoEngineBuilder().WithRegoVersion(version);
        if (verb.Capabilities is not null)
        {
            builder.WithCapabilities(this.LoadCapabilities(verb.Capabilities));
        }

        var modules = new List<(string Path, string Text)>();
        foreach (var path in verb.Paths)
        {
            modules.AddRange(this.AddPolicyPath(builder, path, includeData: false));
        }

        if (verb.Schema is not null)
        {
            this.AddSchemas(builder, verb.Schema);
        }

        var errors = new List<Diagnostic>();
        try
        {
            builder.Build();
        }
        catch (RegoCompileException ex)
        {
            errors.AddRange(ex.Errors);
        }

        if (verb.Strict && !errors.Any(e => e.Code == DiagnosticCodes.ParseError))
        {
            errors.AddRange(modules.SelectMany(m => StrictChecker.Check(m.Path, m.Text, version)));
        }

        if (errors.Count == 0)
        {
            return ExitCodes.Ok;
        }

        var loading = errors.All(e => e.Code == DiagnosticCodes.ParseError);
        var sources = modules.GroupBy(m => m.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Text, StringComparer.Ordinal);
        errors = OutputWriter.WithParseDetails(errors, file => sources.GetValueOrDefault(file));
        console.Error.Write(json ? OutputWriter.JsonErrors(errors) : OutputWriter.ErrorText(errors, loading) + "\n");
        return ExitCodes.Error;
    }

    /// <summary><c>opanet parse --format json</c>: prints the <c>opa parse</c> AST JSON.</summary>
    public int Parse(ParseVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        RejectExtra("parse", "file", verb.Extra);
        ParseFormat(verb.Format, "json");
        var source = Utf8.GetString(files.ReadAllBytes(verb.File));
        var tree = Parser.Instance.Parse(SourceText.From(source, verb.File), new ParserOptions(version));
        var (module, diagnostics) = AstLowerer.Lower(tree);
        var errors = OutputWriter.WithParseDetails(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), _ => source);
        if (errors.Count > 0 || module is null)
        {
            console.Error.WriteLine(OutputWriter.ErrorText(errors, duringLoading: false));
            return ExitCodes.Error;
        }

        console.Out.Write(OutputWriter.NormalizeNewLines(AstJsonWriter.Write(module)) + "\n");
        return ExitCodes.Ok;
    }

    /// <summary><c>opanet build -b dir -o bundle.tar.gz</c>: writes a deterministic bundle archive.</summary>
    public int Build(BuildVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        var roots = verb.Bundles.Concat(verb.Paths).ToList();
        if (roots.Count == 0)
        {
            throw new CliUsageException("build: expected at least one path or -b bundle directory");
        }

        var entries = new List<BundleEntry>();
        foreach (var root in roots)
        {
            if (files.DirectoryExists(root))
            {
                entries.AddRange(files.EnumerateFiles(root).Select(f => new BundleEntry(f, files.ReadAllBytes(Join(root, f)))));
            }
            else
            {
                entries.Add(new BundleEntry(Path.GetFileName(root), files.ReadAllBytes(root)));
            }
        }

        Bundle bundle;
        try
        {
            var read = BundleReader.Read(new InMemoryBundleSource(entries), version);
            var manifest = read.Manifest;
            bundle = new Bundle(
                new BundleManifest
                {
                    Revision = manifest.Revision,
                    Roots = manifest.Roots,
                    RegoVersion = manifest.RegoVersion ?? version,
                    FileRegoVersions = manifest.FileRegoVersions,
                    Metadata = manifest.Metadata,
                },
                read.Modules,
                read.Data);

            // opa build compiles the bundle and writes nothing when it does not compile; the bundle carries each
            // module's effective Rego version (manifest and per-file overrides) into the compile.
            new RegoEngineBuilder().WithRegoVersion(version).AddBundle(bundle).Build();
        }
        catch (RegoCompileException ex)
        {
            this.WriteCompileErrors(ex.Errors, entries);
            return ExitCodes.Error;
        }

        using var archive = new MemoryStream();
        BundleWriter.Write(bundle, archive);
        files.WriteAllBytes(verb.Output, archive.ToArray());
        return ExitCodes.Ok;
    }

    private static RegoVersion ToRegoVersion(int value) => value switch
    {
        1 => RegoVersion.V1,
        2 => RegoVersion.V2,
        _ => throw new CliUsageException(
            $"{CliUsageException.InvalidRegoVersionCode}: --rego-version {value.ToString(CultureInfo.InvariantCulture)} is not supported; use 1 or 2"),
    };

    private static void RejectExtra(string command, string expected, IEnumerable<string> extra)
    {
        var surplus = extra.ToList();
        if (surplus.Count > 0)
        {
            throw new CliUsageException(
                $"{command}: expected exactly one {expected} argument, got {(surplus.Count + 1).ToString(CultureInfo.InvariantCulture)}");
        }
    }

    private static string ParseFormat(string format, params string[] allowed) =>
        allowed.Contains(format, StringComparer.Ordinal)
            ? format
            : throw new CliUsageException($"invalid --format '{format}'; use {string.Join(" or ", allowed)}");

    private static string Join(string directory, string relative)
    {
        var trimmed = directory.TrimEnd('/', '\\');
        return trimmed.Length == 0 ? relative : trimmed + "/" + relative;
    }

    private static bool IsRego(string path) => path.EndsWith(".rego", StringComparison.Ordinal);

    private static bool IsJson(string path) => path.EndsWith(".json", StringComparison.Ordinal);

    private Capabilities LoadCapabilities(string value)
    {
        if (!files.FileExists(value))
        {
            return value.TrimStart('v') == "1.23.0"
                ? Capabilities.Opa_1_23_0
                : throw new CliUsageException($"capabilities file '{value}' was not found");
        }

        try
        {
            using var stream = new MemoryStream(files.ReadAllBytes(value), writable: false);
            return Capabilities.Load(stream);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidDataException or ArgumentException)
        {
            throw new CliUsageException($"capabilities file '{value}' is invalid: {ex.Message}");
        }
    }

    // opa -d: a file is loaded as is; a directory contributes every .rego module and every .json document, the
    // latter mounted at its directory path below the loaded directory.
    private List<(string Path, string Text)> AddPolicyPath(RegoEngineBuilder builder, string path, bool includeData)
    {
        var loaded = new List<(string Path, string Text)>();
        IEnumerable<(string Full, string Mount)> candidates = files.DirectoryExists(path)
            ? files.EnumerateFiles(path).Select(f => (Join(path, f), f.Contains('/') ? f[..f.LastIndexOf('/')] : string.Empty))
            : files.FileExists(path)
                ? [(path, string.Empty)]
                : throw new FileNotFoundException($"stat {path}: no such file or directory", path);

        foreach (var (full, mount) in candidates)
        {
            if (IsRego(full))
            {
                var text = Utf8.GetString(files.ReadAllBytes(full));
                builder.AddModule(full, text);
                loaded.Add((full, text));
            }
            else if (includeData && IsJson(full))
            {
                using var document = JsonDocument.Parse(files.ReadAllBytes(full));
                builder.AddData(document, mount);
            }
        }

        return loaded;
    }

    // opa check -s: a file is the input schema; a directory maps a/b.json to schema.a.b.
    private void AddSchemas(RegoEngineBuilder builder, string path)
    {
        IEnumerable<(string Full, string Reference)> schemas = files.DirectoryExists(path)
            ? files.EnumerateFiles(path).Where(IsJson).Select(f => (Join(path, f), f[..^".json".Length].Replace('/', '.')))
            : [(path, "input")];
        foreach (var (full, reference) in schemas)
        {
            using var document = JsonDocument.Parse(files.ReadAllBytes(full));
            builder.AddSchema(reference, document);
        }
    }

    private IBundleSource OpenBundle(string path) =>
        files.DirectoryExists(path)
            ? new InMemoryBundleSource(files.EnumerateFiles(path).Select(f => new BundleEntry(f, files.ReadAllBytes(Join(path, f)))))
            : new TarGzBundleSource(new MemoryStream(files.ReadAllBytes(path), writable: false));

    private IEnumerable<string> ExpandRegoFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (files.DirectoryExists(path))
            {
                foreach (var file in files.EnumerateFiles(path).Where(IsRego))
                {
                    yield return Join(path, file);
                }
            }
            else
            {
                yield return path;
            }
        }
    }

    private void WriteCompileErrors(IReadOnlyList<Diagnostic> errors, IReadOnlyList<BundleEntry> entries)
    {
        var loading = errors.All(e => e.Code == DiagnosticCodes.ParseError);
        var detailed = OutputWriter.WithParseDetails(
            errors,
            file => entries.Where(e => file.TrimStart('/') == e.Path.TrimStart('/')).Select(e => Utf8.GetString(e.Content.Span)).FirstOrDefault());
        console.Error.WriteLine(OutputWriter.ErrorText(detailed, loading));
    }

    private void WriteEvalErrors(IReadOnlyList<Diagnostic> errors, bool pretty, string text)
    {
        console.Out.Write(pretty ? text + "\n" : OutputWriter.JsonErrors(errors));
    }
}
