// -----------------------------------------------------------------------
// <copyright file="HygieneScanner.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>One hygiene violation in a test source.</summary>
/// <param name="Path">The source's repository-relative path, with <c>/</c> separators.</param>
/// <param name="Line">The 1-based line number.</param>
/// <param name="Rule">The rule id (see <see cref="HygieneRules"/>).</param>
/// <param name="Text">The offending source line, trimmed.</param>
public sealed record HygieneFinding(string Path, int Line, string Rule, string Text)
{
    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{this.Path}({this.Line}): {this.Rule}: {this.Text}");
}

/// <summary>An allow-list entry: <paramref name="Rule"/> may fire anywhere in <paramref name="Path"/>, for <paramref name="Reason"/>.</summary>
/// <param name="Path">The repository-relative file path, with <c>/</c> separators.</param>
/// <param name="Rule">The rule id the file is allowed to break.</param>
/// <param name="Reason">Why the file is allowed to break it; never empty.</param>
public sealed record HygieneAllowEntry(string Path, string Rule, string Reason)
{
    /// <summary>Returns whether this entry allows <paramref name="finding"/>.</summary>
    /// <param name="finding">The finding.</param>
    /// <returns>True when path and rule match.</returns>
    public bool Allows(HygieneFinding finding) =>
        string.Equals(this.Path, finding.Path, StringComparison.Ordinal) && string.Equals(this.Rule, finding.Rule, StringComparison.Ordinal);
}

/// <summary>Options of a hygiene scan.</summary>
public sealed class HygieneOptions
{
    /// <summary>Gets the options with an empty allow-list: every finding is reported.</summary>
    public static HygieneOptions Strict { get; } = new();

    /// <summary>Gets the allow-list; a finding matched by any entry is not reported.</summary>
    public IReadOnlyList<HygieneAllowEntry> Allow { get; init; } = [];
}

/// <summary>The rule ids of <see cref="HygieneScanner"/> (C-43, HC-8).</summary>
public static class HygieneRules
{
    /// <summary><c>DateTime.Now</c>/<c>UtcNow</c> or <c>DateTimeOffset.Now</c>/<c>UtcNow</c>: use a <c>TimeProvider</c> or a fixed instant.</summary>
    public const string RealClock = "real-clock";

    /// <summary><c>Environment.TickCount</c>/<c>TickCount64</c>.</summary>
    public const string TickCount = "tick-count";

    /// <summary><c>new Random()</c> without a seed.</summary>
    public const string UnseededRandom = "unseeded-random";

    /// <summary>Any <c>Dns.</c> member: real name resolution.</summary>
    public const string Dns = "dns";

    /// <summary><c>Thread.Sleep(...)</c>: a real wait.</summary>
    public const string RealWait = "real-wait";

    /// <summary>A bind to a non-loopback address: <c>IPAddress.Any</c>/<c>IPv6Any</c>, <c>ListenAnyIP</c>, <c>0.0.0.0</c>, <c>[::]</c>, <c>http://*:</c>/<c>http://+:</c>.</summary>
    public const string NonLoopbackBind = "non-loopback-bind";

    /// <summary>A fixed loopback port (<c>localhost:5000</c>, <c>127.0.0.1:8181</c>) or a bind call with a literal port other than 0.</summary>
    public const string FixedPort = "fixed-port";

    /// <summary>Gets every rule id.</summary>
    public static IReadOnlyList<string> All { get; } = [RealClock, TickCount, UnseededRandom, Dns, RealWait, NonLoopbackBind, FixedPort];
}

/// <summary>
/// The C-43 test-hygiene scan (AD-9): flags reads of the real clock, tick count, unseeded randomness, DNS, real waits,
/// non-loopback binds and fixed ports in test sources. Code rules see code only (comments and string literals masked);
/// address and port rules see string-literal text only, so neither fires on prose or on the other's text.
/// </summary>
public static class HygieneScanner
{
    /// <summary>The repository-relative path of the committed allow-list.</summary>
    public const string AllowListPath = "tests/OpaNet.TestFixtures/hygiene-allowlist.json";

    /// <summary>The repository-relative folder whose projects <see cref="Scan"/> covers.</summary>
    public const string TestsDirectory = "tests";

    private static readonly string[] SkippedDirectories = ["bin", "obj", "node_modules", "TestResults"];

    private static readonly (string Rule, Regex Pattern)[] CodeRules =
    [
        (HygieneRules.RealClock, new Regex(@"\bDateTime(?:Offset)?\s*\.\s*(?:Now|UtcNow)\b", RegexOptions.CultureInvariant)),
        (HygieneRules.TickCount, new Regex(@"\bEnvironment\s*\.\s*TickCount(?:64)?\b", RegexOptions.CultureInvariant)),
        (HygieneRules.UnseededRandom, new Regex(@"\bnew\s+(?:System\s*\.\s*)?Random\s*\(\s*\)", RegexOptions.CultureInvariant)),
        (HygieneRules.Dns, new Regex(@"\bDns\s*\.\s*[A-Z]", RegexOptions.CultureInvariant)),
        (HygieneRules.RealWait, new Regex(@"\bThread\s*\.\s*Sleep\s*\(", RegexOptions.CultureInvariant)),
        (HygieneRules.NonLoopbackBind, new Regex(@"\bIPAddress\s*\.\s*(?:Any|IPv6Any)\b|\bListenAnyIP\s*\(", RegexOptions.CultureInvariant)),
        (HygieneRules.FixedPort, new Regex(
            @"\bListenLocalhost\s*\(\s*[1-9]|\b(?:IPEndPoint|TcpListener|UdpClient)\s*\([^()]*,\s*[1-9][0-9]*\s*\)|\.Listen\s*\(\s*IPAddress\s*\.\s*\w+\s*,\s*[1-9]",
            RegexOptions.CultureInvariant)),
    ];

    private static readonly Regex WildcardAddress = new(@"(?<![\d.])0\.0\.0\.0(?![\d/])|\[::\]|://[*+]:", RegexOptions.CultureInvariant);

    private static readonly Regex LoopbackPort = new(
        @"(?<![\w.-])(?:localhost|127(?:\.[0-9]{1,3}){3}|\[::1\]):(?<port>[0-9]{1,5})(?![0-9])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Scans in-memory sources (the pure rule engine, in-process proof C17a).</summary>
    /// <param name="sources">The sources: a repository-relative path (or any label) and the file text.</param>
    /// <param name="options">The options; findings the allow-list matches are dropped.</param>
    /// <returns>The findings, ordered by path and line.</returns>
    public static IReadOnlyList<HygieneFinding> ScanSources(IEnumerable<(string Path, string Text)> sources, HygieneOptions options)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(options);

        var findings = new List<HygieneFinding>();
        foreach (var (path, text) in sources)
        {
            var normalized = path.Replace('\\', '/');
            var masked = SourceMask.Split(text);
            var original = SplitLines(text);
            var code = SplitLines(masked.Code);
            var literals = SplitLines(masked.Literals);
            for (var i = 0; i < original.Length; i++)
            {
                foreach (var rule in RulesOnLine(code[i], literals[i]))
                {
                    var finding = new HygieneFinding(normalized, i + 1, rule, original[i].Trim());
                    if (!options.Allow.Any(entry => entry.Allows(finding)))
                    {
                        findings.Add(finding);
                    }
                }
            }
        }

        return findings.OrderBy(f => f.Path, StringComparer.Ordinal).ThenBy(f => f.Line).ThenBy(f => f.Rule, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Scans every <c>.cs</c> file of every project under <c>tests/</c> (service:repo-tree proof, C17b).</summary>
    /// <param name="repoRoot">The repository root.</param>
    /// <param name="options">The options.</param>
    /// <returns>The findings, ordered by path and line.</returns>
    public static IReadOnlyList<HygieneFinding> Scan(string repoRoot, HygieneOptions options) =>
        ScanSources(SourceFiles(repoRoot).Select(relative => (relative, File.ReadAllText(Path.Combine(repoRoot, relative)))), options);

    /// <summary>
    /// Lists the projects <see cref="Scan"/> covers: every <c>.csproj</c> under <c>tests/</c> (test projects, fixtures and
    /// the acceptance binding), outside build output.
    /// </summary>
    /// <param name="repoRoot">The repository root.</param>
    /// <returns>The project names (the <c>.csproj</c> file names without extension), ordered.</returns>
    public static IReadOnlyList<string> Projects(string repoRoot) =>
        ProjectFiles(repoRoot).Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToArray()!;

    /// <summary>Lists the repository-relative <c>.cs</c> files <see cref="Scan"/> reads, outside build output.</summary>
    /// <param name="repoRoot">The repository root.</param>
    /// <returns>The paths, with <c>/</c> separators, ordered and distinct.</returns>
    public static IReadOnlyList<string> SourceFiles(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        return ProjectFiles(repoRoot)
            .SelectMany(project => Files(Path.GetDirectoryName(project)!, "*.cs"))
            .Select(file => Path.GetRelativePath(repoRoot, file).Replace('\\', '/'))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Parses the allow-list file: <c>{ "allow": [ { "path", "rule", "reason" } ] }</c>.</summary>
    /// <param name="json">The file text.</param>
    /// <returns>The entries.</returns>
    /// <exception cref="InvalidDataException">An entry lacks a path or a reason, or names an unknown rule.</exception>
    public static IReadOnlyList<HygieneAllowEntry> ParseAllowList(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        if (!document.RootElement.TryGetProperty("allow", out var allow) || allow.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("The hygiene allow-list has no 'allow' array.");
        }

        var entries = new List<HygieneAllowEntry>();
        foreach (var item in allow.EnumerateArray())
        {
            var entry = new HygieneAllowEntry(Field(item, "path").Replace('\\', '/'), Field(item, "rule"), Field(item, "reason"));
            if (entry.Path.Length == 0 || entry.Reason.Trim().Length == 0)
            {
                throw new InvalidDataException($"Hygiene allow-list entry '{entry.Path}' ({entry.Rule}) needs a path and a reason.");
            }

            if (!HygieneRules.All.Contains(entry.Rule, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Hygiene allow-list entry '{entry.Path}' names unknown rule '{entry.Rule}'.");
            }

            entries.Add(entry);
        }

        return entries;
    }

    private static IEnumerable<string> RulesOnLine(string code, string literals)
    {
        foreach (var (rule, pattern) in CodeRules)
        {
            if (pattern.IsMatch(code))
            {
                yield return rule;
            }
        }

        var bind = WildcardAddress.IsMatch(literals);
        if (bind)
        {
            yield return HygieneRules.NonLoopbackBind;
        }

        if (LoopbackPort.Matches(literals).Any(m => int.Parse(m.Groups["port"].Value, CultureInfo.InvariantCulture) != 0))
        {
            yield return HygieneRules.FixedPort;
        }
    }

    private static string Field(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static string[] SplitLines(string text) => text.Split('\n');

    private static IEnumerable<string> ProjectFiles(string repoRoot)
    {
        var tests = Path.Combine(repoRoot, TestsDirectory);
        return Directory.Exists(tests) ? Files(tests, "*.csproj") : [];
    }

    private static IEnumerable<string> Files(string directory, string pattern)
    {
        foreach (var file in Directory.EnumerateFiles(directory, pattern))
        {
            yield return file;
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in Files(child, pattern))
            {
                yield return file;
            }
        }
    }
}
