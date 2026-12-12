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
internal sealed class Commands(CliRunContext context)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary><c>opanet eval</c>: prints the <c>opa eval --format json</c> shape.</summary>
    public int Eval(EvalVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        RejectExtra("eval", "query", verb.Extra);
        var pretty = ParseFormat(verb.Format, "json", "pretty") == "pretty";
        var builder = this.NewEngineBuilder(version);
        if (verb.Capabilities is not null)
        {
            builder.WithCapabilities(this.LoadCapabilities(verb.Capabilities));
        }

        var input = verb.Input is null ? null : RegoJson.Parse(context.Files.ReadAllBytes(verb.Input));
        ResultSet results;
        try
        {
            foreach (var path in verb.Data)
            {
                this.AddPolicyPath(builder, path, includeData: true);
            }

            foreach (var path in verb.Bundles)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                builder.AddBundle(BundleReader.Read(this.OpenBundle(path), version));
            }

            var query = builder.Build().Prepare(verb.Query);
            results = query.EvaluateAsync(input, cancellationToken: context.Cancellation).GetAwaiter().GetResult();
        }
        catch (RegoCompileException ex)
        {
            this.WriteEvalErrors(ex.Errors, pretty, ex.Message);
            return ExitCodes.Error;
        }
        catch (RegoEvalException ex) when (ex.Code == RegoEvalException.CancelErrorCode && context.Cancellation.IsCancellationRequested)
        {
            // The run's own cancellation, not a timeout: CliApp reports it as ExitCodes.Cancelled.
            throw new OperationCanceledException(ex.Message, ex, context.Cancellation);
        }
        catch (RegoEvalException ex)
        {
            this.WriteEvalErrors([ex.ToDiagnostic()], pretty, ex.ToString());
            return ExitCodes.Error;
        }

        context.Console.Out.Write(pretty ? OutputWriter.PrettyResult(results) : OutputWriter.JsonResult(results));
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
            context.Cancellation.ThrowIfCancellationRequested();
            var source = Utf8.GetString(context.Files.ReadAllBytes(path));
            var tree = Parser.Instance.Parse(SourceText.From(source, path), new ParserOptions(version));
            var errors = OutputWriter.WithParseDetails(tree.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), _ => source);
            if (errors.Count > 0)
            {
                context.Console.Error.WriteLine("failed to parse Rego: " + OutputWriter.ErrorText(errors, duringLoading: false));
                exit = ExitCodes.Error;
                continue;
            }

            var formatted = Formatter.Format(tree);
            var changed = !string.Equals(formatted, source, StringComparison.Ordinal);
            if (verb.List && changed)
            {
                context.Console.Out.WriteLine(path);
            }

            if (verb.Write && changed)
            {
                context.Files.WriteAllBytes(path, Utf8.GetBytes(formatted));
            }

            if (!verb.Write && !verb.List)
            {
                context.Console.Out.Write(formatted);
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
        var builder = this.NewEngineBuilder(version);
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
        context.Console.Error.Write(json ? OutputWriter.JsonErrors(errors) : OutputWriter.ErrorText(errors, loading) + "\n");
        return ExitCodes.Error;
    }

    /// <summary><c>opanet parse --format json</c>: prints the <c>opa parse</c> AST JSON.</summary>
    public int Parse(ParseVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        RejectExtra("parse", "file", verb.Extra);
        ParseFormat(verb.Format, "json");
        var source = Utf8.GetString(context.Files.ReadAllBytes(verb.File));
        var tree = Parser.Instance.Parse(SourceText.From(source, verb.File), new ParserOptions(version));
        var (module, diagnostics) = AstLowerer.Lower(tree);
        var errors = OutputWriter.WithParseDetails(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error), _ => source);
        if (errors.Count > 0 || module is null)
        {
            // Like opa parse --format json, the report goes to stderr as JSON; nothing is written to stdout.
            context.Console.Error.Write(OutputWriter.JsonErrors(errors));
            return ExitCodes.Error;
        }

        context.Console.Out.Write(OutputWriter.NormalizeNewLines(AstJsonWriter.Write(module)) + "\n");
        return ExitCodes.Ok;
    }

    /// <summary><c>opanet build -b dir -o bundle.tar.gz</c>: writes a deterministic bundle archive.</summary>
    public int Build(BuildVerb verb)
    {
        var version = ToRegoVersion(verb.RegoVersion);
        if (!verb.Bundles.Any() && !verb.Paths.Any())
        {
            throw new CliUsageException("build: expected at least one path or -b bundle directory");
        }

        // Like opa build, each -b root is a bundle of its own; the plain paths together form one more bundle.
        var parts = verb.Bundles.Select(root => (Label: (string?)root, Entries: this.ReadBuildRoot(root))).ToList();
        if (verb.Paths.Any())
        {
            parts.Add((null, this.ReadBuildPaths(verb.Paths)));
        }

        var entries = parts.SelectMany(p => p.Entries).ToList();
        context.Cancellation.ThrowIfCancellationRequested();
        Bundle bundle;
        try
        {
            if (parts.Count == 1)
            {
                var read = BundleReader.Read(new InMemoryBundleSource(parts[0].Entries), version);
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
            }
            else
            {
                var read = parts.Select((p, i) => (p.Label, Prefix: BundlePrefix(p.Label, i), Bundle: BundleReader.Read(new InMemoryBundleSource(p.Entries), version))).ToList();
                entries.InsertRange(0, parts.Zip(read).SelectMany(p => p.First.Entries.Select(e => new BundleEntry(Join(p.Second.Prefix, e.Path), e.Content))));
                bundle = MergeBundles(read, version);
            }

            // opa build compiles the bundle and writes nothing when it does not compile; the bundle carries each
            // module's effective Rego version (manifest and per-file overrides) into the compile.
            this.NewEngineBuilder(version).AddBundle(bundle).Build();
        }
        catch (RegoCompileException ex)
        {
            this.WriteCompileErrors(ex.Errors, entries);
            return ExitCodes.Error;
        }

        using var archive = new MemoryStream();
        BundleWriter.Write(bundle, archive);

        // The last point before the output is committed: a cancelled build writes nothing.
        context.Cancellation.ThrowIfCancellationRequested();
        context.Files.WriteAllBytes(verb.Output, archive.ToArray());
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

    // The directory a merged bundle's modules are written under: the -b path as given, without '.', '..' or drive
    // segments, so 'a/policy.rego' and 'b/policy.rego' stay distinct (upstream keeps the loader path). The plain
    // paths keep their own relative names.
    private static string BundlePrefix(string? label, int index)
    {
        if (label is null)
        {
            return string.Empty;
        }

        var segments = label.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s is not "." and not ".." && !s.Contains(':', StringComparison.Ordinal))
            .ToArray();
        return segments.Length > 0 ? string.Join('/', segments) : "bundle" + index.ToString(CultureInfo.InvariantCulture);
    }

    // Upstream bundle.MergeWithRegoVersion: the bundles' roots must not overlap; the result owns all of them, takes
    // every module and the data under each root, and pins the module versions a bundle manifest chose.
    private static Bundle MergeBundles(IReadOnlyList<(string? Label, string Prefix, Bundle Bundle)> parts, RegoVersion version)
    {
        var roots = new List<(string[] Segments, string Root, string Label, int Part)>();
        var modules = new List<BundleModule>();
        var fileVersions = new Dictionary<string, RegoVersion>(StringComparer.Ordinal);
        var data = RegoObject.Empty;
        foreach (var ((label, prefix, bundle), part) in parts.Select((p, i) => (p, i)))
        {
            var name = label ?? "<paths>";
            foreach (var root in bundle.Manifest.Roots)
            {
                var segments = root.Split('/', StringSplitOptions.RemoveEmptyEntries);
                foreach (var other in roots.Where(o => o.Part != part))
                {
                    if (IsPrefix(segments, other.Segments) || IsPrefix(other.Segments, segments))
                    {
                        throw new RegoBundleException(
                            $"bundles '{other.Label}' and '{name}' have overlapped roots: '{other.Root}' and '{root}'; give each bundle a .manifest with disjoint roots");
                    }
                }

                roots.Add((segments, root, name, part));
            }

            foreach (var module in bundle.Modules)
            {
                var path = Join(prefix, module.Path);
                modules.Add(new BundleModule(path, module.Raw, module.EffectiveVersion, module.Parsed));
                if (bundle.Manifest.RegoVersionFor(module.Path) is { } chosen && chosen != version)
                {
                    fileVersions[BundleManifest.EscapeGlob(path)] = chosen;
                }
            }

            data = MergeData(data, bundle.Data, name, []);
        }

        return new Bundle(
            new BundleManifest { Roots = [.. roots.Select(r => r.Root)], RegoVersion = version, FileRegoVersions = fileVersions },
            modules,
            data);
    }

    private static RegoObject MergeData(RegoObject target, RegoObject source, string bundle, List<string> at)
    {
        foreach (var (key, value) in source)
        {
            if (!target.TryGetValue(key, out var existing))
            {
                target = target.SetItem(key, value);
                continue;
            }

            List<string> path = [.. at, key is RegoString s ? s.Value : key.ToString()!];
            if (existing is not RegoObject existingObject || value is not RegoObject valueObject)
            {
                throw new RegoBundleException($"bundle '{bundle}' conflicts with data already defined at '/{string.Join('/', path)}'");
            }

            target = target.SetItem(key, MergeData(existingObject, valueObject, bundle, path));
        }

        return target;
    }

    private static bool IsPrefix(string[] prefix, string[] path) =>
        prefix.Length <= path.Length && prefix.SequenceEqual(path[..prefix.Length], StringComparer.Ordinal);

    private static bool IsJson(string path) => path.EndsWith(".json", StringComparison.Ordinal);

    // Every engine of a run takes its builtin services and registry edits from the run context, so time.now_ns reads
    // the context's clock (CliRunContext.Services, else CliRunContext.TimeProvider), never the real one in tests.
    private RegoEngineBuilder NewEngineBuilder(RegoVersion version)
    {
        var builder = new RegoEngineBuilder().WithRegoVersion(version).WithBuiltinServices(context.ResolveBuiltinServices());
        if (context.ConfigureBuiltins is { } configure)
        {
            builder.ConfigureBuiltins(configure);
        }

        return builder;
    }

    private Capabilities LoadCapabilities(string value)
    {
        if (!context.Files.FileExists(value))
        {
            return value.TrimStart('v') == "1.23.0"
                ? Capabilities.Opa_1_23_0
                : throw new CliUsageException($"capabilities file '{value}' was not found");
        }

        try
        {
            using var stream = new MemoryStream(context.Files.ReadAllBytes(value), writable: false);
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
        IEnumerable<(string Full, string Mount)> candidates = context.Files.DirectoryExists(path)
            ? context.Files.EnumerateFiles(path).Select(f => (Join(path, f), f.Contains('/') ? f[..f.LastIndexOf('/')] : string.Empty))
            : context.Files.FileExists(path)
                ? [(path, string.Empty)]
                : throw new FileNotFoundException($"stat {path}: no such file or directory", path);

        foreach (var (full, mount) in candidates)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            if (IsRego(full))
            {
                var text = Utf8.GetString(context.Files.ReadAllBytes(full));
                builder.AddModule(full, text);
                loaded.Add((full, text));
            }
            else if (includeData && IsJson(full))
            {
                using var document = JsonDocument.Parse(context.Files.ReadAllBytes(full));
                builder.AddData(document, mount);
            }
        }

        return loaded;
    }

    // opa check -s: a file is the input schema; a directory maps a/b.json to schema.a.b.
    private void AddSchemas(RegoEngineBuilder builder, string path)
    {
        IEnumerable<(string Full, string Reference)> schemas = context.Files.DirectoryExists(path)
            ? context.Files.EnumerateFiles(path).Where(IsJson).Select(f => (Join(path, f), f[..^".json".Length].Replace('/', '.')))
            : [(path, "input")];
        foreach (var (full, reference) in schemas)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(context.Files.ReadAllBytes(full));
            builder.AddSchema(reference, document);
        }
    }

    private IBundleSource OpenBundle(string path)
    {
        if (!context.Files.DirectoryExists(path))
        {
            return new TarGzBundleSource(new MemoryStream(context.Files.ReadAllBytes(path), writable: false));
        }

        var entries = new List<BundleEntry>();
        foreach (var file in context.Files.EnumerateFiles(path))
        {
            context.Cancellation.ThrowIfCancellationRequested();
            entries.Add(new BundleEntry(file, context.Files.ReadAllBytes(Join(path, file))));
        }

        return new InMemoryBundleSource(entries);
    }

    // A build root: a directory contributes its files relative to itself, a file contributes itself by name.
    private List<BundleEntry> ReadBuildRoot(string root)
    {
        if (!context.Files.DirectoryExists(root))
        {
            context.Cancellation.ThrowIfCancellationRequested();
            return [new BundleEntry(Path.GetFileName(root), context.Files.ReadAllBytes(root))];
        }

        var entries = new List<BundleEntry>();
        foreach (var file in context.Files.EnumerateFiles(root))
        {
            context.Cancellation.ThrowIfCancellationRequested();
            entries.Add(new BundleEntry(file, context.Files.ReadAllBytes(Join(root, file))));
        }

        return entries;
    }

    // The plain build paths share one bundle namespace, so two of them that map to the same bundle file (e.g.
    // a/policy.rego and b/policy.rego, or two directories with a root data.json) are a usage error, not a silent clash.
    private List<BundleEntry> ReadBuildPaths(IEnumerable<string> paths)
    {
        var entries = new List<BundleEntry>();
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var directory = context.Files.DirectoryExists(path);
            foreach (var entry in this.ReadBuildRoot(path))
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var source = directory ? Join(path, entry.Path) : path;
                if (!sources.TryAdd(entry.Path, source))
                {
                    throw new CliUsageException(
                        $"build: '{sources[entry.Path]}' and '{source}' both map to bundle file '{entry.Path}'; pass their common parent directory, or pass each bundle directory with -b");
                }

                entries.Add(entry);
            }
        }

        return entries;
    }

    private IEnumerable<string> ExpandRegoFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (context.Files.DirectoryExists(path))
            {
                foreach (var file in context.Files.EnumerateFiles(path).Where(IsRego))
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
        context.Console.Error.WriteLine(OutputWriter.ErrorText(detailed, loading));
    }

    private void WriteEvalErrors(IReadOnlyList<Diagnostic> errors, bool pretty, string text)
    {
        context.Console.Out.Write(pretty ? text + "\n" : OutputWriter.JsonErrors(errors));
    }
}
