// -----------------------------------------------------------------------
// <copyright file="RepositoryCheckDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// <c>repo.check</c> (implementation plan Stage 6.6, architecture 2.6): static checks over the checkout, read through
/// <see cref="RepoPath"/> and never written. Every check reports its findings as data (<c>ok</c> is
/// <c>findingCount == 0</c>); a check or argument the harness does not implement fails the step instead of passing it.
/// </summary>
public sealed partial class RepositoryCheckDriver : AcceptanceDriver
{
    /// <summary>The committed exclusions file (architecture 2.11, A5).</summary>
    public const string ExclusionsPath = "testdata/opa-1.23.0/exclusions.json";

    /// <summary>
    /// The <c>testHygiene</c> rule CPT-001 names: a test must not skip (<c>Assert.Inconclusive</c>, <c>Assert.Skip</c>,
    /// <c>[Ignore]</c>) because docker, <c>opa</c>, the network or another external dependency is missing; a missing
    /// dependency fails the test instead.
    /// </summary>
    public const string NoSkipForMissingDependency = "no-skip-for-missing-dependency";

    /// <summary>The message of the <c>apiBaseline</c> snapshot mode, which PG-40 owns.</summary>
    public const string SnapshotModeMessage = "repo.check apiBaseline: snapshot mode not supported by the harness yet (PG-40)";

    /// <summary>The product assemblies <c>apiBaseline</c> resolves names against, besides the BCL (SDK-016).</summary>
    public static readonly IReadOnlyList<string> ApiAssemblyNames = ["OpaNet", "OpaNet.Runtime", "OpaNet.Compiler", "OpaNet.Syntax", "OpaNet.Bundles"];

    private static readonly string[] SnapshotArgs = ["snapshots", "simulate", "raiseMajor", "sample"];

    // Aliases the suites use for a set of scanner rules.
    private static readonly Dictionary<string, string[]> RuleAliases = new(StringComparer.Ordinal)
    {
        ["loopback-only"] = [HygieneRules.NonLoopbackBind, HygieneRules.FixedPort, HygieneRules.SocketBind],
    };

    private static readonly Regex FollowUp = new(@"\b\d+\.\d+-FU-\d+\b", RegexOptions.CultureInvariant);

    // A runtime skip, matched over the code view so one named in a comment or literal does not count.
    private static readonly Regex SkipCall = new(@"\bAssert\s*\.\s*(?:Inconclusive|Skip)\s*\(|\[\s*Ignore\b", RegexOptions.CultureInvariant);

    // What a skip for a missing dependency names, on its line or the three before it (its condition and message).
    private static readonly Regex DependencyProbe = new(
        @"\b(?:docker|podman|internet|network|offline|not\s+installed|not\s+found|unavailable|not\s+available|on\s+PATH)\b"
        + @"|\bopa(?:\.exe)?\b(?!-)|\b(?:GetEnvironmentVariable|File\s*\.\s*Exists|Directory\s*\.\s*Exists|Process\s*\.\s*Start)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // The attribute that marks a declaration the gate filters out (scope: gate); it counts only in code (see GateView).
    private static readonly Regex OffGateCategory = new(@"\[\s*TestCategory\s*\(\s*""(?:ci-only|off-gate)""\s*\)\s*\]", RegexOptions.CultureInvariant);

    private readonly string root;
    private readonly Func<IReadOnlyList<Assembly>> apiAssemblies;

    /// <summary>Initializes a new instance of the <see cref="RepositoryCheckDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="root">The repository root; <see cref="RepoPath.Root"/> when <see langword="null"/>.</param>
    /// <param name="apiAssemblies">The assemblies <c>apiBaseline</c> searches; <see cref="LoadedApiAssemblies"/> when <see langword="null"/>.</param>
    public RepositoryCheckDriver(AcceptanceCase context, ServiceSeams seams, string? root = null, Func<IReadOnlyList<Assembly>>? apiAssemblies = null)
        : base(context, seams)
    {
        this.root = root ?? RepoPath.Root;
        this.apiAssemblies = apiAssemblies ?? LoadedApiAssemblies;
    }

    /// <summary>
    /// Returns the product assemblies of <see cref="ApiAssemblyNames"/>, loaded in <see cref="ProductLoadContext.Shared"/>
    /// (the harness's own context cannot hold them), followed by the framework assemblies loaded in the process.
    /// </summary>
    /// <returns>The assemblies, product first.</returns>
    public static IReadOnlyList<Assembly> LoadedApiAssemblies()
    {
        var product = ProductLoadContext.Shared;
        var assemblies = ApiAssemblyNames.Select(name => product.LoadFromAssemblyName(new AssemblyName(name))).ToList();
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location);
        assemblies.AddRange(AssemblyLoadContext.Default.Assemblies
            .Where(a => !a.IsDynamic && string.Equals(Path.GetDirectoryName(a.Location), framework, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.GetName().Name, StringComparer.Ordinal));
        return assemblies;
    }

    /// <summary>Runs <c>repo.check</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>ok, findings, findingCount</c>.</returns>
    public OrderedMap Check(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var check = step.RequiredText("check");
        var args = step.Map("args") ?? new OrderedMap();
        var findings = check switch
        {
            "testHygiene" => this.TestHygiene(step, args),
            "exclusions" => this.Exclusions(step, args),
            "workflowGuard" => this.WorkflowGuardCheck(step, args),
            "apiBaseline" => this.ApiBaseline(step, args),
            "parityMap" => this.ParityMap(step, args),
            "packages" => this.Packages(step, args),
            _ => throw step.Fail($"check '{check}' is not implemented by the harness yet"),
        };

        return CaptureBuilder.For(step.Action)
            .Set("ok", findings.Count == 0)
            .Set("findings", findings.Cast<object?>().ToList())
            .Set("findingCount", (long)findings.Count)
            .Build();
    }

    private static OrderedMap Finding(params (string Key, object? Value)[] fields)
    {
        var finding = new OrderedMap();
        foreach (var (key, value) in fields)
        {
            finding.Set(key, value);
        }

        return finding;
    }

    private static void OnlyArgs(StepReader step, string check, OrderedMap args, params string[] known)
    {
        if (args.Keys.FirstOrDefault(k => !known.Contains(k, StringComparer.Ordinal)) is { } unknown)
        {
            throw step.Fail($"check '{check}': args.{unknown} is not supported by the harness yet; expected {(known.Length == 0 ? "no args" : string.Join(", ", known))}");
        }
    }

    private static string? ArgText(StepReader step, OrderedMap args, string name) => args.Value(name) switch
    {
        null => null,
        string text => text,
        var other => throw step.Fail($"args.{name} must be a string, not {other.GetType().Name}"),
    };

    private static IReadOnlyList<string>? ArgList(StepReader step, OrderedMap args, string name) => args.Value(name) switch
    {
        null => null,
        string single => [single],
        IList list => list.Cast<object?>().Select(v => v as string ?? throw step.Fail($"args.{name} must list strings")).ToList(),
        var other => throw step.Fail($"args.{name} must be a list of strings, not {other.GetType().Name}"),
    };

    private static Regex GlobRegex(string glob)
    {
        var pattern = Regex.Escape(glob).Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal);
        return new Regex("^" + pattern + "$", RegexOptions.CultureInvariant);
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    // testHygiene: the C-43 scan (HygieneScanner) against the committed allow-list plus the no-skip-for-missing-dependency
    // rule, optionally narrowed to one rule; scope: gate leaves out the declarations the gate filters off (ci-only,
    // off-gate) but still scans the rest of their files; test: the named test class is declared in a scanned project; requireMeta: each matching input has a sibling .meta.json.
    private List<OrderedMap> TestHygiene(StepReader step, OrderedMap args)
    {
        OnlyArgs(step, "testHygiene", args, "rule", "scope", "test", "requireMeta");
        var scope = ArgText(step, args, "scope") ?? "tests";
        if (scope is not ("tests" or "gate"))
        {
            throw step.Fail($"check 'testHygiene': unknown scope '{scope}'; expected tests or gate");
        }

        string[]? rules = null;
        if (ArgText(step, args, "rule") is { } rule)
        {
            rules = RuleAliases.TryGetValue(rule, out var alias) ? alias
                : HygieneRules.All.Contains(rule, StringComparer.Ordinal) || rule == NoSkipForMissingDependency ? [rule]
                : throw step.Fail($"check 'testHygiene': unknown rule '{rule}'; expected one of {string.Join(", ", HygieneRules.All.Append(NoSkipForMissingDependency).Concat(RuleAliases.Keys))}");
        }

        var sources = HygieneScanner.SourceFiles(this.root)
            .Select(file => (Path: file, Text: File.ReadAllText(RepoPath.Resolve(this.root, file))))
            .Select(source => scope == "tests" ? source : (source.Path, Text: GateView(source.Text)))
            .ToList();
        var allowPath = RepoPath.Resolve(this.root, HygieneScanner.AllowListPath);
        var allow = File.Exists(allowPath) ? HygieneScanner.ParseAllowList(File.ReadAllText(allowPath)) : [];
        var scan = HygieneScanner.ScanSources(sources, new HygieneOptions { Allow = allow })
            .Select(f => (f.Path, f.Line, f.Rule, f.Text))
            .Concat(sources.SelectMany(source => SkipsForMissingDependency(source.Path, source.Text)))
            .Where(f => rules is null || rules.Contains(f.Rule, StringComparer.Ordinal))
            .OrderBy(f => f.Path, StringComparer.Ordinal).ThenBy(f => f.Line);
        var findings = scan.Select(f => Finding(("file", f.Path), ("line", (long)f.Line), ("rule", f.Rule), ("text", f.Text))).ToList();

        if (ArgText(step, args, "test") is { } test)
        {
            // Over the code view, so a name in a comment or string literal is no declaration.
            var declaration = new Regex(@"\b(?:class|record)\s+" + Regex.Escape(test) + @"\b", RegexOptions.CultureInvariant);
            if (!sources.Any(source => declaration.IsMatch(HygieneScanner.CodeView(source.Text))))
            {
                findings.Add(Finding(("class", test), ("rule", "test-exists"), ("message", $"no scanned test project declares class '{test}'")));
            }
        }

        if (ArgText(step, args, "requireMeta") is { } glob)
        {
            findings.AddRange(this.MissingMeta(glob));
        }

        return findings;
    }

    // The source as the gate runs it: each declaration an off-gate attribute marks (the attribute through the end of the
    // declaration) is blanked, line breaks kept so findings elsewhere in the file keep their lines. The attribute counts
    // only in code: one named in a comment or string literal starts at a blank in the code view, not at its '['.
    private static string GateView(string text)
    {
        var code = HygieneScanner.CodeView(text);
        char[]? masked = null;
        foreach (Match attribute in OffGateCategory.Matches(text))
        {
            if (code[attribute.Index] != '[')
            {
                continue;
            }

            masked ??= text.ToCharArray();
            var end = DeclarationEnd(code, attribute.Index + attribute.Length);
            for (var i = attribute.Index; i < end; i++)
            {
                if (masked[i] is not ('\n' or '\r'))
                {
                    masked[i] = ' ';
                }
            }
        }

        return masked is null ? text : new string(masked);
    }

    // The end of the declaration that starts at `start` in the code view: past the brace closing its body, or past the
    // ';' ending a bodiless or expression-bodied (=>) member.
    private static int DeclarationEnd(string code, int start)
    {
        var depth = 0;
        var expressionBodied = false;
        for (var i = start; i < code.Length; i++)
        {
            switch (code[i])
            {
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth < 0 || (depth == 0 && !expressionBodied))
                    {
                        return depth < 0 ? i : i + 1;
                    }

                    break;
                case ';' when depth == 0:
                    return i + 1;
                case '=' when depth == 0 && i + 1 < code.Length && code[i + 1] == '>':
                    expressionBodied = true;
                    break;
            }
        }

        return code.Length;
    }

    private static IEnumerable<(string Path, int Line, string Rule, string Text)> SkipsForMissingDependency(string path, string text)
    {
        var code = HygieneScanner.CodeView(text);
        var lines = text.Split('\n');
        foreach (Match skip in SkipCall.Matches(code))
        {
            var line = code.AsSpan(0, skip.Index).Count('\n');
            var window = string.Join('\n', lines[Math.Max(0, line - 3)..(line + 1)]);
            if (DependencyProbe.IsMatch(window))
            {
                yield return (path, line + 1, NoSkipForMissingDependency, lines[line].Trim());
            }
        }
    }

    private IEnumerable<OrderedMap> MissingMeta(string glob)
    {
        var segments = glob.Replace('\\', '/').Split('/');
        var wildcard = Array.FindIndex(segments, s => s.IndexOfAny(['*', '?']) >= 0);
        var prefix = string.Join('/', wildcard < 0 ? segments[..^1] : segments[..wildcard]);
        var directory = prefix.Length == 0 ? Path.GetFullPath(this.root) : RepoPath.Resolve(this.root, prefix);
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        var pattern = GlobRegex(glob.Replace('\\', '/'));
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Relative(this.root, file);
            var name = Path.GetFileName(file);
            if (!pattern.IsMatch(relative) || name.EndsWith(".meta.json", StringComparison.Ordinal))
            {
                continue;
            }

            if (!File.Exists(file + ".meta.json"))
            {
                yield return Finding(("file", relative), ("rule", "require-meta"), ("message", $"{name} has no sibling {name}.meta.json"));
            }
        }
    }

    // exclusions: every entry of exclusions.json names a case (file#note) once, with an owner and a reason citing its
    // follow-up (<stage>-FU-<n>).
    private List<OrderedMap> Exclusions(StepReader step, OrderedMap args)
    {
        OnlyArgs(step, "exclusions", args);
        var path = RepoPath.Resolve(this.root, ExclusionsPath);
        if (!File.Exists(path))
        {
            return [Finding(("file", ExclusionsPath), ("message", "the file is missing"))];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException e)
        {
            return [Finding(("file", ExclusionsPath), ("message", $"not JSON: {e.Message}"))];
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [Finding(("file", ExclusionsPath), ("message", "must be a JSON array of { case, reason, owner }"))];
            }

            var findings = new List<OrderedMap>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var index = 0;
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                var id = Field(entry, "case");
                var label = id.Length == 0 ? $"entry {index}" : id;
                void Add(string message) => findings.Add(Finding(("file", ExclusionsPath), ("case", label), ("message", message)));
                if (id.Length == 0 || !id.Contains('#', StringComparison.Ordinal))
                {
                    Add("the case id must be '<file>#<note>'");
                }
                else if (!seen.Add(id))
                {
                    Add("the case is listed more than once");
                }

                var reason = Field(entry, "reason");
                if (reason.Length == 0)
                {
                    Add("the exclusion has no reason");
                }
                else if (!FollowUp.IsMatch(reason))
                {
                    Add("the reason cites no follow-up such as 4.6-FU-<n>");
                }

                if (Field(entry, "owner").Length == 0)
                {
                    Add("the exclusion has no owner");
                }

                index++;
            }

            return findings;
        }

        static string Field(JsonElement entry, string name) =>
            entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!.Trim()
                : string.Empty;
    }

    // apiBaseline reflection mode (SDK-016): each type must not be assignable to any interface of mustNotImplement;
    // a name that resolves in none of the assemblies is a finding too. The snapshot mode (snapshot args, or neither
    // types nor mustNotImplement, as CPT-012 calls it) belongs to PG-40.
    private List<OrderedMap> ApiBaseline(StepReader step, OrderedMap args)
    {
        if (SnapshotArgs.Any(k => args.Value(k) is not null)
            || (args.Value("types") is null && args.Value("mustNotImplement") is null))
        {
            throw ActionException.Failed(SnapshotModeMessage);
        }

        OnlyArgs(step, "apiBaseline", args, "types", "mustNotImplement");
        var types = ArgList(step, args, "types");
        if (types is not { Count: > 0 })
        {
            throw step.Fail("check 'apiBaseline': give args.types (and args.mustNotImplement)");
        }

        var assemblies = this.apiAssemblies();
        var findings = new List<OrderedMap>();
        Type? Resolve(string name)
        {
            var type = assemblies.Select(a => a.GetType(name, throwOnError: false)).FirstOrDefault(t => t is not null);
            if (type is null)
            {
                findings.Add(Finding(("name", name), ("rule", "unresolved"), ("message", $"'{name}' does not resolve in {string.Join(", ", ApiAssemblyNames)} or the BCL")));
            }

            return type;
        }

        var resolvedTypes = types.Select(name => (Name: name, Type: Resolve(name))).ToList();
        var interfaces = (ArgList(step, args, "mustNotImplement") ?? []).Select(name => (Name: name, Type: Resolve(name))).ToList();
        foreach (var (typeName, type) in resolvedTypes.Where(t => t.Type is not null))
        {
            foreach (var (interfaceName, contract) in interfaces.Where(i => i.Type is not null && i.Type.IsAssignableFrom(type)))
            {
                findings.Add(Finding(("type", typeName), ("interface", interfaceName), ("rule", "must-not-implement"), ("message", $"{typeName} implements {interfaceName}")));
            }
        }

        return findings;
    }
}
