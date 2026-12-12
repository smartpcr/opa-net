// -----------------------------------------------------------------------
// <copyright file="HygieneScanner.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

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

    /// <summary>
    /// Any socket bind, even to loopback port 0: only <c>LoopbackHttpFixture</c> may bind. The rule recognizes
    /// <c>new TcpListener</c>, <c>TcpListener.Create</c>, <c>new UdpClient(port)</c>, <c>new HttpListener</c>,
    /// <c>.Prefixes.Add</c>, <c>.Urls.Add</c>, <c>UseUrls</c>, <c>UseKestrel</c>, <c>ListenLocalhost</c>/<c>ListenAnyIP</c>,
    /// a Kestrel <c>.Listen(address or endpoint, ...)</c> (not a socket's <c>.Listen(backlog)</c> with a numeric literal),
    /// <c>.Run</c>/<c>.RunAsync</c> with a URL literal, a <c>.Bind</c> on a <c>...Socket</c>/<c>.Client</c>/<c>.Server</c>
    /// receiver or with an endpoint argument (<c>new ...EndPoint(...)</c>, <c>endpoint</c>, <c>ep</c>, <c>localEP</c>; so a
    /// configuration <c>.Bind(options)</c> is not a bind), and the default-Kestrel hosts <c>WebApplication.Create*</c>,
    /// <c>WebHost.CreateDefaultBuilder</c> and <c>ConfigureWebHostDefaults</c> unless the file calls <c>UseTestServer</c>.
    /// A bind that already breaks <see cref="NonLoopbackBind"/> or <see cref="FixedPort"/> reports that rule only.
    /// </summary>
    public const string SocketBind = "socket-bind";

    /// <summary>Gets every rule id.</summary>
    public static IReadOnlyList<string> All { get; } = [RealClock, TickCount, UnseededRandom, Dns, RealWait, NonLoopbackBind, FixedPort, SocketBind];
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
        (HygieneRules.FixedPort, new Regex(@"\bListenLocalhost\s*\(\s*[1-9]", RegexOptions.CultureInvariant)),
    ];

    // A bind call and its argument list (up to three nested parentheses), matched over the code view so a literal's
    // content cannot unbalance it; `.Listen` counts only when its first argument is an IPAddress (not a socket backlog).
    // `callee` names the API whose first argument may itself be the port: UdpClient(port[, family]),
    // TcpListener(port) and TcpListener.Create(port). An IPEndPoint's first argument is an address, never a port.
    private static readonly Regex BindCall = new(
        @"(?:\b(?<callee>TcpListener\s*\.\s*Create|TcpListener|UdpClient)|\bIPEndPoint|\.Listen(?=\s*\(\s*IPAddress\b))\s*\((?<args>(?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)",
        RegexOptions.CultureInvariant);

    // Every API that binds a socket (see HygieneRules.SocketBind), with its argument list when it has one. Post-filters:
    // `new UdpClient` binds only when given a port, `.Run(...)` only with a URL literal, and a default-Kestrel host
    // (`host`) not when the file swaps in the in-memory TestServer.
    private static readonly Regex SocketBindCall = new(
        @"(?:\bnew\s+(?<udp>UdpClient)|\bnew\s+TcpListener|\bTcpListener\s*\.\s*Create"
        + @"|\bnew\s+(?:System\s*\.\s*Net\s*\.\s*)?HttpListener\b|\.\s*(?:Prefixes|Urls)\s*\.\s*Add"
        + @"|\bListen(?:Localhost|AnyIP)|\bUseUrls|\bUseKestrel\b"
        + @"|\.Listen(?=\s*\(\s*[^\s\d)])"
        + @"|\b\w*[Ss]ocket\s*\.\s*Bind|\.\s*(?:Client|Server)\s*\.\s*Bind"
        + @"|\.Bind(?=\s*\(\s*(?:new\s+(?:[\w.]*\.)?\w*EndPoint\b|(?:[\w.]*\.)?(?:\w*[Ee]nd[Pp]oint\w*|ep|\w*E[Pp])\s*\)))"
        + @"|\.Run(?:Async)?(?<url>)(?=\s*\()"
        + @"|(?<host>\bWebApplication\s*\.\s*Create(?:Slim)?(?:Builder)?\b|\bWebHost\s*\.\s*CreateDefaultBuilder\b|\bConfigureWebHostDefaults\b))"
        + @"(?:\s*\((?<args>(?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\))?",
        RegexOptions.CultureInvariant);

    private static readonly Regex UsesTestServer = new(@"\bUseTestServer\b", RegexOptions.CultureInvariant);

    private static readonly Regex TrailingPort = new(@",\s*[1-9][0-9]*\s*$", RegexOptions.CultureInvariant);

    private static readonly Regex LeadingPort = new(@"^\s*[1-9][0-9]*\s*(?:,|$)", RegexOptions.CultureInvariant);

    private static readonly Regex ParsedAddress = new(@"\bIPAddress\s*\.\s*Parse\s*\(\s*(?<address>[^()\s]+)\s*\)", RegexOptions.CultureInvariant);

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
            var original = SplitLines(text);
            var lineStarts = LineStarts(text);
            var seen = new HashSet<(int Line, string Rule)>();
            foreach (var (index, rule) in Matches(text))
            {
                var line = Array.BinarySearch(lineStarts, index);
                line = line >= 0 ? line + 1 : ~line;
                if (!seen.Add((line, rule)))
                {
                    continue;
                }

                var finding = new HygieneFinding(normalized, line, rule, original[line - 1].Trim());
                if (!options.Allow.Any(entry => entry.Allows(finding)))
                {
                    findings.Add(finding);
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

    /// <summary>
    /// Lists the repository-relative <c>.cs</c> files <see cref="Scan"/> reads: each project's own folder, outside build
    /// output, plus the sources it links in with <c>&lt;Compile Include&gt;</c> (see <see cref="LinkedSources"/>).
    /// </summary>
    /// <param name="repoRoot">The repository root.</param>
    /// <returns>The paths, with <c>/</c> separators, ordered and distinct.</returns>
    public static IReadOnlyList<string> SourceFiles(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        return ProjectFiles(repoRoot)
            .SelectMany(project => Files(Path.GetDirectoryName(project)!, "*.cs").Concat(LinkedSources(project)))
            .Select(file => Path.GetRelativePath(repoRoot, file).Replace('\\', '/'))
            .Where(relative => !relative.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Expands the <c>&lt;Compile Include&gt;</c> items of a project that link sources from outside its folder (such as
    /// <c>..\Steps\**\*.cs</c>), so those files are scanned as part of the project that compiles them. Items built from
    /// MSBuild properties or item lists (<c>$(...)</c>, <c>@(...)</c>) name generated output and are skipped.
    /// </summary>
    /// <param name="projectPath">The <c>.csproj</c> path.</param>
    /// <returns>The full paths of the existing <c>.cs</c> files the items name.</returns>
    public static IReadOnlyList<string> LinkedSources(string projectPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectPath);
        var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var includes = XDocument.Load(projectPath).Descendants()
            .Where(e => e.Name.LocalName == "Compile")
            .Select(e => (string?)e.Attribute("Include"))
            .Where(i => !string.IsNullOrWhiteSpace(i))
            .SelectMany(i => i!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(i => !i.Contains("$(", StringComparison.Ordinal) && !i.Contains("@(", StringComparison.Ordinal) && !i.Contains("%(", StringComparison.Ordinal));
        var files = new List<string>();
        foreach (var include in includes)
        {
            var segments = include.Replace('\\', '/').Split('/');
            var wildcard = Array.FindIndex(segments, s => s.IndexOfAny(['*', '?']) >= 0);
            if (wildcard < 0)
            {
                var file = Path.GetFullPath(Path.Combine(projectDirectory, include));
                if (File.Exists(file) && file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(file);
                }

                continue;
            }

            var root = Path.GetFullPath(Path.Combine([projectDirectory, .. segments[..wildcard]]));
            if (!Directory.Exists(root))
            {
                continue;
            }

            var pattern = GlobPattern(string.Join('/', segments[wildcard..]));
            files.AddRange(Files(root, "*.cs").Where(f => pattern.IsMatch(Path.GetRelativePath(root, f).Replace('\\', '/'))));
        }

        return files;
    }

    /// <summary>
    /// Returns the code view of C# source the rules match against: comments and string/char literal content blanked,
    /// line breaks kept, so a declaration or call named only in a comment or literal does not count.
    /// </summary>
    /// <param name="source">The C# source.</param>
    /// <returns>The code view, as long as the source.</returns>
    public static string CodeView(string source) => SourceMask.Split(source).Code;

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

    // Every rule match as (start index, rule). Patterns run over the whole masked text, so a call split across lines
    // still matches; the finding is reported on the line where the match starts.
    private static IEnumerable<(int Index, string Rule)> Matches(string text)
    {
        var (code, literals) = SourceMask.Split(text);
        var matches = RuleMatches(code, literals).ToList();
        var bindFindings = matches.Where(m => m.Rule is HygieneRules.NonLoopbackBind or HygieneRules.FixedPort).Select(m => m.Index).ToArray();
        var testServer = UsesTestServer.IsMatch(code);
        for (var match = SocketBindCall.Match(code); match.Success;)
        {
            var argsGroup = match.Groups["args"];
            var args = argsGroup.Value.Trim();
            var bindsPort = match.Groups["udp"].Success ? args.Length > 0 && !args.StartsWith("AddressFamily", StringComparison.Ordinal)
                : match.Groups["url"].Success ? argsGroup.Success && Overlay(code, literals, argsGroup.Index, argsGroup.Length).Contains("://", StringComparison.Ordinal)
                : !match.Groups["host"].Success || !testServer;
            if (bindsPort && !bindFindings.Any(i => i >= match.Index && i < match.Index + match.Length))
            {
                matches.Add((match.Index, HygieneRules.SocketBind));
            }

            // A call that is not a bind (`Task.Run(...)`, `new UdpClient(AddressFamily...)`) may still wrap one.
            var next = !bindsPort && argsGroup.Success ? argsGroup.Index : match.Index + match.Length;
            match = SocketBindCall.Match(code, next);
        }

        return matches;
    }

    private static IEnumerable<(int Index, string Rule)> RuleMatches(string code, string literals)
    {
        foreach (var (rule, pattern) in CodeRules)
        {
            foreach (Match match in pattern.Matches(code))
            {
                yield return (match.Index, rule);
            }
        }

        foreach (Match match in BindCall.Matches(code))
        {
            var args = match.Groups["args"];
            if (TrailingPort.IsMatch(args.Value) || (match.Groups["callee"].Success && LeadingPort.IsMatch(args.Value)))
            {
                yield return (match.Index, HygieneRules.FixedPort);
            }

            // The literal view carries the address text the code view blanked, at the same offsets.
            var withLiterals = Overlay(code, literals, args.Index, args.Length);
            if (ParsedAddress.Matches(withLiterals).Any(m => IPAddress.TryParse(m.Groups["address"].Value, out var address) && !IPAddress.IsLoopback(address)))
            {
                yield return (match.Index, HygieneRules.NonLoopbackBind);
            }
        }

        foreach (Match match in WildcardAddress.Matches(literals))
        {
            yield return (match.Index, HygieneRules.NonLoopbackBind);
        }

        foreach (Match match in LoopbackPort.Matches(literals))
        {
            if (int.Parse(match.Groups["port"].Value, CultureInfo.InvariantCulture) != 0)
            {
                yield return (match.Index, HygieneRules.FixedPort);
            }
        }
    }

    private static string Overlay(string code, string literals, int start, int length)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            var c = code[start + i];
            chars[i] = c == ' ' ? literals[start + i] : c;
        }

        return new string(chars);
    }

    private static Regex GlobPattern(string glob)
    {
        var pattern = new System.Text.StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            if (glob[i] == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                var slash = i + 2 < glob.Length && glob[i + 2] == '/';
                pattern.Append(slash ? "(?:.*/)?" : ".*");
                i += slash ? 2 : 1;
            }
            else
            {
                pattern.Append(glob[i] switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    _ => Regex.Escape(glob[i].ToString()),
                });
            }
        }

        return new Regex(pattern.Append('$').ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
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
