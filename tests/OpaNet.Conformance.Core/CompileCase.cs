// -----------------------------------------------------------------------
// <copyright file="CompileCase.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Reflection;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

/// <summary>
/// One compiler diagnostic case of the vendored OPA 1.23.0 <c>compilecases</c> testdata, field for field (upstream
/// <c>v1/test/compilecases/cases.go</c> <c>TestCase</c>; PAR-ENG-03). Upstream compiles <see cref="Modules"/> as
/// <c>test-&lt;i&gt;.rego</c> and matches <see cref="WantErrors"/> as a set, exactly when <see cref="Exhaustive"/>.
/// </summary>
public sealed record CompileCase
{
    /// <summary>Path of the YAML file under <c>compilecases/</c>, e.g. <c>safety/test-safety-unsafe-var.yaml</c>.</summary>
    public required string File { get; init; }

    /// <summary>Zero-based position of the case in its file's <c>cases</c> list.</summary>
    public required int Index { get; init; }

    /// <summary>YAML <c>note</c>, e.g. <c>safety/unsafe-var-in-rule-on-own-line</c>.</summary>
    public required string Note { get; init; }

    /// <summary>YAML <c>modules</c> (Rego source texts, in file order).</summary>
    public required IReadOnlyList<string> Modules { get; init; }

    /// <summary>YAML <c>rego_version</c>: <c>v0</c>, <c>v1</c> or <c>v0-compat-v1</c>; <see langword="null"/> means v1.</summary>
    public string? RegoVersion { get; init; }

    /// <summary>YAML <c>strict</c>: compile in strict mode.</summary>
    public bool Strict { get; init; }

    /// <summary>YAML <c>experimental_keywords</c>.</summary>
    public bool ExperimentalKeywords { get; init; }

    /// <summary>YAML <c>print_statements</c>: keep <c>print()</c> calls instead of erasing them.</summary>
    public bool PrintStatements { get; init; }

    /// <summary>YAML <c>want_errors</c>: the diagnostics the compilation must produce.</summary>
    public required IReadOnlyList<CompileCaseError> WantErrors { get; init; }

    /// <summary>YAML <c>exhaustive</c>: <see cref="WantErrors"/> is the complete set, not a subset.</summary>
    public bool Exhaustive { get; init; }

    /// <summary>
    /// Projects the case onto the shape <see cref="ConformanceRunner"/> runs: id <c>&lt;file&gt;#&lt;note&gt;</c>, so the
    /// category is the upstream directory (<c>imports</c>, <c>print</c>, <c>safety</c>), the modules evaluated through
    /// <c>data</c>, and the first wanted diagnostic as <c>want_error_code</c>/<c>want_error</c>. The case keeps this
    /// compile case, so <see cref="ConformanceCorpus.Target"/> runs it through <see cref="CompileCaseTarget"/> with its
    /// own settings and every wanted diagnostic.
    /// </summary>
    public ConformanceCase ToConformanceCase() => new()
    {
        File = this.File,
        Index = this.Index,
        Id = $"{this.File}#{this.Note}",
        Note = this.Note,
        Query = "data",
        Modules = this.Modules,
        WantErrorCode = this.WantErrors[0].Code,
        WantError = this.WantErrors[0].Message,
        Compile = this,
    };

    /// <inheritdoc/>
    public override string ToString() => $"{this.File}#{this.Note}";
}

/// <summary>One wanted diagnostic of a <see cref="CompileCase"/> (upstream <c>compilecases.Error</c>).</summary>
/// <param name="Module">Module the error is reported against; upstream defaults it to <c>test-0.rego</c>.</param>
/// <param name="Code">Error code, e.g. <c>rego_unsafe_var_error</c>.</param>
/// <param name="Row">One-based row.</param>
/// <param name="Col">One-based column; asserted only when non-zero.</param>
/// <param name="Message">Exact message.</param>
public sealed record CompileCaseError(string Module, string Code, int Row, int Col, string Message);

/// <summary>
/// Loads the <c>compilecases/**.yaml</c> files embedded by <c>Embedded.props</c>. An unknown field fails the load, so
/// upstream drift on a re-vendor is caught instead of silently ignored.
/// </summary>
public static class CompileCaseLoader
{
    /// <summary>Logical-name prefix of the embedded compile cases.</summary>
    public const string ResourcePrefix = EmbeddedCorpus.ResourcePrefix + "compilecases/";

    private static readonly HashSet<string> TopLevelFields = ["cases"];

    private static readonly HashSet<string> KnownFields =
    [
        "note", "modules", "rego_version", "strict", "experimental_keywords", "print_statements", "want_errors", "exhaustive",
    ];

    private static readonly HashSet<string> KnownErrorFields = ["module", "code", "row", "col", "message"];

    /// <summary>Loads every embedded compile case of <paramref name="assembly"/>, in ordinal file then position order.</summary>
    /// <exception cref="InvalidDataException">A file does not deserialize, or none is embedded.</exception>
    public static IReadOnlyList<CompileCase> LoadAll(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var files = EmbeddedCorpus.LoadDirectory(assembly, ResourcePrefix);
        if (files.Count == 0)
        {
            throw new InvalidDataException($"No '{ResourcePrefix}' resource is embedded in {assembly.GetName().Name}; re-run scripts/vendor-opa.ps1.");
        }

        return files.Keys
            .Where(f => f.EndsWith(".yaml", StringComparison.Ordinal))
            .OrderBy(f => f, StringComparer.Ordinal)
            .SelectMany(f => Load(f, EmbeddedCorpus.Text(files[f])))
            .ToList();
    }

    /// <summary>Loads the cases of one compile-case file.</summary>
    /// <exception cref="InvalidDataException">The text is not a valid compile-case file; the message names the file.</exception>
    public static IReadOnlyList<CompileCase> Load(string file, string yaml)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentNullException.ThrowIfNull(yaml);

        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root)
            {
                throw new InvalidDataException("expected exactly one document whose root is a mapping");
            }

            var top = Fields(root, TopLevelFields, "the document");
            if (!top.TryGetValue("cases", out var list) || list is not RegoArray cases)
            {
                throw new InvalidDataException("'cases' must be a sequence");
            }

            return cases.Select((c, i) => ReadCase(file, i, c)).ToList();
        }
        catch (Exception ex) when (ex is YamlException or InvalidDataException or FormatException or OverflowException)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    private static CompileCase ReadCase(string file, int index, RegoValue value)
    {
        var where = $"case {index}";
        var fields = value is RegoObject mapping ? Fields(mapping, KnownFields, where) : throw new InvalidDataException($"{where} is not a mapping");
        var modules = fields.GetValueOrDefault("modules") is RegoArray m && m.All(x => x is RegoString)
            ? m.Select(x => ((RegoString)x).Value).ToList()
            : throw new InvalidDataException($"{where}: 'modules' must be a sequence of strings");
        var wantErrors = fields.GetValueOrDefault("want_errors") is RegoArray w && w.Count > 0
            ? w.Select((e, i) => ReadError(e, $"{where} want_errors[{i}]")).ToList()
            : throw new InvalidDataException($"{where}: 'want_errors' must be a non-empty sequence");

        return new CompileCase
        {
            File = file,
            Index = index,
            Note = Text(fields, "note", where) ?? throw new InvalidDataException($"{where} is missing 'note'"),
            Modules = modules,
            RegoVersion = Text(fields, "rego_version", where),
            Strict = Flag(fields, "strict", where),
            ExperimentalKeywords = Flag(fields, "experimental_keywords", where),
            PrintStatements = Flag(fields, "print_statements", where),
            WantErrors = wantErrors,
            Exhaustive = Flag(fields, "exhaustive", where),
        };
    }

    private static CompileCaseError ReadError(RegoValue value, string where)
    {
        var fields = value is RegoObject mapping ? Fields(mapping, KnownErrorFields, where) : throw new InvalidDataException($"{where} is not a mapping");
        return new CompileCaseError(
            Text(fields, "module", where) ?? "test-0.rego",
            Text(fields, "code", where) ?? throw new InvalidDataException($"{where} is missing 'code'"),
            Integer(fields, "row", where),
            Integer(fields, "col", where),
            Text(fields, "message", where) ?? throw new InvalidDataException($"{where} is missing 'message'"));
    }

    private static Dictionary<string, RegoValue> Fields(YamlMappingNode node, IReadOnlySet<string> known, string where) =>
        Fields((RegoObject)ConformanceCaseLoader.ToValue(node), known, where);

    private static Dictionary<string, RegoValue> Fields(RegoObject mapping, IReadOnlySet<string> known, string where)
    {
        var fields = new Dictionary<string, RegoValue>(StringComparer.Ordinal);
        foreach (var (key, value) in mapping)
        {
            var name = ((RegoString)key).Value;
            fields[name] = known.Contains(name) ? value : throw new InvalidDataException($"{where} has unknown field '{name}'");
        }

        return fields;
    }

    private static string? Text(Dictionary<string, RegoValue> fields, string name, string where) => fields.GetValueOrDefault(name) switch
    {
        null => null,
        RegoString text => text.Value,
        _ => throw new InvalidDataException($"{where}: '{name}' must be a string"),
    };

    private static bool Flag(Dictionary<string, RegoValue> fields, string name, string where) => fields.GetValueOrDefault(name) switch
    {
        null => false,
        RegoBoolean flag => flag.Value,
        _ => throw new InvalidDataException($"{where}: '{name}' must be a boolean"),
    };

    private static int Integer(Dictionary<string, RegoValue> fields, string name, string where) => fields.GetValueOrDefault(name) switch
    {
        null => 0,
        RegoNumber number when number.TryGetInt64(out var n) && n is >= 0 and <= int.MaxValue => (int)n,
        _ => throw new InvalidDataException($"{where}: '{name}' must be a non-negative integer"),
    };
}
