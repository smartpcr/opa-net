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
public sealed class RepositoryCheckDriver : AcceptanceDriver
{
    /// <summary>The committed exclusions file (architecture 2.11, A5).</summary>
    public const string ExclusionsPath = "testdata/opa-1.23.0/exclusions.json";

    /// <summary>The folder of the workflows <c>workflowGuard</c> reads.</summary>
    public const string WorkflowsPath = ".github/workflows";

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

    // testHygiene: the C-43 scan (HygieneScanner) against the committed allow-list, optionally narrowed to one rule;
    // test: the named test class exists in a scanned project; requireMeta: each matching input has a sibling .meta.json.
    private List<OrderedMap> TestHygiene(StepReader step, OrderedMap args)
    {
        OnlyArgs(step, "testHygiene", args, "rule", "test", "requireMeta");
        var findings = new List<OrderedMap>();
        var allowPath = RepoPath.Resolve(this.root, HygieneScanner.AllowListPath);
        var allow = File.Exists(allowPath) ? HygieneScanner.ParseAllowList(File.ReadAllText(allowPath)) : [];
        IEnumerable<HygieneFinding> scan = HygieneScanner.Scan(this.root, new HygieneOptions { Allow = allow });
        if (ArgText(step, args, "rule") is { } rule)
        {
            var rules = RuleAliases.TryGetValue(rule, out var alias) ? alias
                : HygieneRules.All.Contains(rule, StringComparer.Ordinal) ? [rule]
                : throw step.Fail($"check 'testHygiene': unknown rule '{rule}'; expected one of {string.Join(", ", HygieneRules.All.Concat(RuleAliases.Keys))}");
            scan = scan.Where(f => rules.Contains(f.Rule, StringComparer.Ordinal));
        }

        findings.AddRange(scan.Select(f => Finding(("file", f.Path), ("line", (long)f.Line), ("rule", f.Rule), ("text", f.Text))));

        if (ArgText(step, args, "test") is { } test)
        {
            var declaration = new Regex(@"\bclass\s+" + Regex.Escape(test) + @"\b", RegexOptions.CultureInvariant);
            if (!HygieneScanner.SourceFiles(this.root).Any(file => declaration.IsMatch(File.ReadAllText(RepoPath.Resolve(this.root, file)))))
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
            if (!pattern.IsMatch(relative) || name.StartsWith('.') || name.EndsWith(".meta.json", StringComparison.Ordinal))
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

    // workflowGuard: the WorkflowGuard rules over each workflow (or the one args.workflow names); with args.os and
    // args.configurations, the gate job's matrix also runs that OS in each configuration.
    private List<OrderedMap> WorkflowGuardCheck(StepReader step, OrderedMap args)
    {
        OnlyArgs(step, "workflowGuard", args, "workflow", "os", "configurations");
        var directory = RepoPath.Resolve(this.root, WorkflowsPath);
        var names = ArgText(step, args, "workflow") is { } workflow
            ? [workflow]
            : Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.yml").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList()! : new List<string>();
        var findings = new List<OrderedMap>();
        foreach (var name in names)
        {
            var file = WorkflowsPath + "/" + name;
            var path = RepoPath.Resolve(this.root, file);
            if (!File.Exists(path))
            {
                findings.Add(Finding(("workflow", file), ("message", "the workflow is missing")));
                continue;
            }

            var text = File.ReadAllText(path);
            var messages = new List<string>(WorkflowGuard.CaptureBaselinesFindings(text));
            messages.AddRange(WorkflowGuard.DirectE2ERunFindings(text).Findings);
            if (name is "build.yml" or "release.yml")
            {
                messages.AddRange(WorkflowGuard.PublishGateFindings(text));
                messages.AddRange(WorkflowGuard.PackSetFindings(text));
            }

            if (name == "build.yml")
            {
                messages.AddRange(WorkflowGuard.GateIdentityFindings(text));
                messages.AddRange(WorkflowGuard.E2EJobFindings(text));
                messages.AddRange(MatrixFindings(text, ArgText(step, args, "os"), ArgList(step, args, "configurations") ?? []));
            }
            else if (args.Value("os") is not null || args.Value("configurations") is not null)
            {
                throw step.Fail($"check 'workflowGuard': args.os and args.configurations apply to build.yml, not {name}");
            }

            findings.AddRange(messages.Select(m => Finding(("workflow", file), ("message", m))));
        }

        return findings;
    }

    private static IEnumerable<string> MatrixFindings(string yaml, string? os, IReadOnlyList<string> configurations)
    {
        var job = WorkflowGuard.JobBlock(yaml, WorkflowGuard.GateJob) ?? [];
        IReadOnlyList<string> Axis(string key) => job.Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.Ordinal)) is { } line
                ? line[(key.Length + 1)..].Trim().Trim('[', ']').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [];
        if (os is not null && !Axis("os").Contains(os, StringComparer.Ordinal))
        {
            yield return $"the '{WorkflowGuard.GateJob}' matrix has no os '{os}' (rule: leg)";
        }

        foreach (var configuration in configurations.Where(c => !Axis("configuration").Contains(c, StringComparer.Ordinal)))
        {
            yield return $"the '{WorkflowGuard.GateJob}' matrix has no configuration '{configuration}' (rule: leg)";
        }
    }

    // apiBaseline reflection mode (SDK-016): each type must not be assignable to any interface of mustNotImplement;
    // a name that resolves in none of the assemblies is a finding too. The snapshot mode belongs to PG-40.
    private List<OrderedMap> ApiBaseline(StepReader step, OrderedMap args)
    {
        if (SnapshotArgs.Any(k => args.Value(k) is not null))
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
