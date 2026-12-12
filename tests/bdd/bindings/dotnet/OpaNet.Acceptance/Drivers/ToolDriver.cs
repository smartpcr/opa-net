// -----------------------------------------------------------------------
// <copyright file="ToolDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>tool.install</c>, <c>tool.run</c> and <c>tool.uninstall</c> over the packed <c>OpaNet.Cli</c> .NET tool (Stage 6.2).
/// <c>tool.install</c> writes an offline <c>nuget.config</c> whose only source is the packages folder (E2E-P9-10) and runs
/// <c>dotnet tool install OpaNet.Cli --tool-path &lt;path&gt; --version &lt;v&gt; --add-source &lt;packages&gt;
/// --configfile &lt;config&gt;</c>; the install is a case resource, uninstalled at <c>case.end</c>. A missing packages
/// folder or <c>OpaNet.Cli</c> package fails the step before any process starts (ID-3, HC-9). Every child process gets
/// an explicit environment (<see cref="LaunchEnvironment"/>), never the test host's whole one, and <c>tool.run</c>
/// refuses an argument that names a non-loopback address. A non-zero exit code is capture data, not a failed step.
/// </summary>
public sealed class ToolDriver : AcceptanceDriver
{
    /// <summary>The package id of the opanet tool.</summary>
    public const string PackageId = "OpaNet.Cli";

    /// <summary>The tool's command name (<c>ToolCommandName</c>), the shim installed in the tool path.</summary>
    public const string CommandName = "opanet";

    /// <summary>The prefix of an install's key (followed by the full tool path) in <see cref="AcceptanceCase.Items"/>.</summary>
    public const string ItemPrefix = "tool:";

    /// <summary>The catalog default of <c>packagesDir</c>: the run's <see cref="AcceptanceRun.PackagesDir"/>.</summary>
    public const string DefaultPackagesDir = "./packages";

    /// <summary>The workspace folder holding the generated <c>nuget.config</c> and the install's own NuGet cache.</summary>
    public const string StateFolder = ".opanet-tool";

    /// <summary>The longest a <c>dotnet tool install</c> may take before the step times out.</summary>
    public static readonly TimeSpan InstallBudget = TimeSpan.FromMinutes(10);

    // What a child process inherits: enough for dotnet and the apphost to start, and nothing of the test host's own
    // configuration (MSBuild*, VSTEST_*, OPANET_*). DOTNET_* is inherited by prefix.
    private static readonly string[] InheritedVariables =
    [
        "PATH", "HOME", "USERPROFILE", "TEMP", "TMP", "TMPDIR", "LANG", "LC_ALL", "XDG_CONFIG_HOME", "XDG_DATA_HOME",
        "XDG_CACHE_HOME", "SystemRoot", "SystemDrive", "windir", "ComSpec", "PATHEXT", "ProgramData", "ProgramFiles",
        "ProgramFiles(x86)", "ProgramW6432", "APPDATA", "LOCALAPPDATA",
    ];

    private static readonly Regex NetworkUrl = new(
        @"(?<![\w.+-])(?:https?|wss?|grpcs?|tcp)://(?<authority>[^/\s?#]*)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex HostPort = new(@"^(?<host>\[[^\]]*\]|[^\s:/\\=\[\]]*):[0-9]{1,5}$", RegexOptions.CultureInvariant);

    // The options whose value is a listen or server address (OPA's run flags among them).
    private static readonly HashSet<string> AddressOptions = new(StringComparer.Ordinal)
    {
        "-a", "--addr", "--address", "--diagnostic-addr", "--bind", "--listen", "--host",
    };

    private static readonly Regex DottedQuad = new(@"^[0-9]{1,3}(?:\.[0-9]{1,3}){3}$", RegexOptions.CultureInvariant);

    private readonly AcceptanceRun run;
    private readonly IToolProcessRunner runner;
    private readonly IReadOnlyDictionary<string, string> launch;
    private readonly TimeSpan? uninstallBudget;

    /// <summary>Initializes a new instance of the <see cref="ToolDriver"/> class.</summary>
    /// <param name="run">The run; its <see cref="AcceptanceRun.PackagesDir"/> is the default packages folder.</param>
    /// <param name="context">The case; installs are its resources.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="runner">Starts the child processes; <see cref="ToolProcessRunner.Instance"/> when <see langword="null"/>.</param>
    /// <param name="launchEnvironment">
    /// The environment every child starts from; <see cref="LaunchEnvironment"/> of this process when <see langword="null"/>.
    /// </param>
    /// <param name="uninstallBudget">
    /// How long an install's <c>dotnet tool uninstall</c> may run; <see cref="ToolInstall.UninstallBudget"/> when <see langword="null"/>.
    /// </param>
    public ToolDriver(
        AcceptanceRun run,
        AcceptanceCase context,
        ServiceSeams seams,
        IToolProcessRunner? runner = null,
        IReadOnlyDictionary<string, string>? launchEnvironment = null,
        TimeSpan? uninstallBudget = null)
        : base(context, seams)
    {
        ArgumentNullException.ThrowIfNull(run);
        this.run = run;
        this.runner = runner ?? ToolProcessRunner.Instance;
        this.launch = launchEnvironment ?? LaunchEnvironment(Environment.GetEnvironmentVariables());
        this.uninstallBudget = uninstallBudget;
    }

    /// <summary>Runs <c>tool.install</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>toolPath, version, exitCode</c>.</returns>
    public OrderedMap Install(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var packages = this.PackagesDirectory(step);
        var version = SelectVersion(step, packages, step.Text("version"));
        var workspace = this.Case.Workspace ?? this.run.CreateWorkspace(this.Case).Path;
        var toolPath = step.Text("toolPath") is { } path ? this.ResolvePath(step, "toolPath", path) : Path.Combine(workspace, "tools");
        var state = Directory.CreateDirectory(Path.Combine(workspace, StateFolder)).FullName;
        var config = WriteOfflineConfig(state, packages);
        var environment = new Dictionary<string, string>(this.launch, StringComparer.Ordinal)
        {
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
            ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false",
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false",
            ["NUGET_PACKAGES"] = Path.Combine(state, "nuget"),
        };
        string[] arguments =
        [
            "tool", "install", PackageId, "--tool-path", toolPath, "--version", version,
            "--add-source", packages, "--configfile", config,
        ];

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(step.Request.Cancellation);
        deadline.CancelAfter(InstallBudget);
        var result = this.Start(step, new ToolProcessSpec(DotnetHost(this.launch), arguments, workspace, environment), deadline.Token);
        if (result.Cancelled)
        {
            throw HandlerErrors.TimedOut(step.Request, $"dotnet tool install {PackageId} --version {version} --tool-path {toolPath}");
        }

        if (result.ExitCode == 0)
        {
            this.Register(step, toolPath);
        }
        else
        {
            step.Request.Note($"dotnet tool install exited {result.ExitCode}: {result.Stdout}{result.Stderr}".Trim());
        }

        return CaptureBuilder.For(step.Action)
            .Set("toolPath", toolPath)
            .Set("version", version)
            .Set("exitCode", (long)result.ExitCode)
            .Build();
    }

    /// <summary>Runs <c>tool.run</c>: the installed <c>opanet</c> shim as its own process.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>exitCode, stdout, stderr, json, stderrJson</c>.</returns>
    public OrderedMap Run(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var args = CliDriver.ReadArgs(step);
        if (NonLoopbackArgument(args) is { } refused)
        {
            throw step.Fail($"argument '{refused}' names a non-loopback address; a tool.run child may reach loopback only");
        }

        var environment = new Dictionary<string, string>(this.launch, StringComparer.Ordinal);
        foreach (var (name, value) in CliDriver.ReadEnvironment(step))
        {
            environment[name] = value;
        }

        var toolPath = this.InstalledToolPath(step);
        var shim = Path.Combine(toolPath, OperatingSystem.IsWindows() ? CommandName + ".exe" : CommandName);
        if (!File.Exists(shim))
        {
            throw step.Fail($"{shim} does not exist; tool.install the {PackageId} tool into {toolPath} first");
        }

        var directory = this.WorkingDirectory(step);
        var result = this.Start(step, new ToolProcessSpec(shim, args, directory, environment, step.Text("stdin")), step.Request.Cancellation);
        if (result.Cancelled)
        {
            throw HandlerErrors.TimedOut(step.Request, $"{CommandName} {string.Join(' ', args)}");
        }

        return CaptureBuilder.For(step.Action)
            .Set("exitCode", (long)result.ExitCode)
            .Set("stdout", result.Stdout)
            .Set("stderr", result.Stderr)
            .Set("json", ParseJson(result.Stdout))
            .Set("stderrJson", ParseJson(result.Stderr))
            .Build();
    }

    /// <summary>Runs <c>tool.uninstall</c>; a successful uninstall is taken off the case's resources.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>removed</c>, whether <c>dotnet tool uninstall</c> exited 0.</returns>
    public OrderedMap Uninstall(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var toolPath = this.ResolvePath(step, "toolPath", step.RequiredText("toolPath"));
        var key = ItemPrefix + toolPath;
        var installed = this.Case.Items.TryGetValue(key, out var item) ? item as ToolInstall : null;
        var spec = UninstallSpec(toolPath, this.Case.Workspace, this.launch);
        var result = this.Start(step, spec, step.Request.Cancellation);
        if (result.Cancelled)
        {
            throw HandlerErrors.TimedOut(step.Request, $"dotnet tool uninstall {PackageId} --tool-path {toolPath}");
        }

        var removed = result.ExitCode == 0;
        if (removed && installed is not null)
        {
            this.Case.Resources.Remove(installed);
            this.Case.Items.TryRemove(new KeyValuePair<string, object>(key, installed));
        }
        else if (!removed)
        {
            step.Request.Note($"dotnet tool uninstall exited {result.ExitCode}: {result.Stdout}{result.Stderr}".Trim());
        }

        return CaptureBuilder.For(step.Action).Set("removed", removed).Build();
    }

    /// <summary>
    /// Writes the offline <c>nuget.config</c> (E2E-P9-10): <c>&lt;clear /&gt;</c> and one source, <paramref name="packagesDir"/>.
    /// </summary>
    /// <param name="folder">The folder to write <c>nuget.config</c> into.</param>
    /// <param name="packagesDir">The only package source.</param>
    /// <returns>The full path of the file.</returns>
    public static string WriteOfflineConfig(string folder, string packagesDir)
    {
        var path = Path.Combine(folder, "nuget.config");
        new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(
                "configuration",
                new XElement(
                    "packageSources",
                    new XElement("clear"),
                    new XElement("add", new XAttribute("key", "local"), new XAttribute("value", packagesDir)))))
            .Save(path);
        return path;
    }

    /// <summary>The versions of the <c>OpaNet.Cli.&lt;version&gt;.nupkg</c> files in <paramref name="packagesDir"/>.</summary>
    /// <param name="packagesDir">The packages folder.</param>
    /// <returns>The versions, as the file names spell them.</returns>
    public static IReadOnlyList<string> PackageVersions(string packagesDir) =>
        [.. Directory.EnumerateFiles(packagesDir, "*.nupkg")
            .Select(file => Path.GetFileName(file))
            .Where(name => name.StartsWith(PackageId + ".", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
            .Select(name => name[(PackageId.Length + 1)..^".nupkg".Length])
            .Where(version => version.Length > 0 && char.IsAsciiDigit(version[0]))
            .Order(StringComparer.Ordinal)];

    /// <summary>Compares two package versions by SemVer 2.0 precedence (build metadata ignored).</summary>
    /// <param name="left">The first version.</param>
    /// <param name="right">The second version.</param>
    /// <returns>Negative, zero or positive as <paramref name="left"/> precedes, equals or follows <paramref name="right"/>.</returns>
    public static int CompareVersions(string left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var (leftCore, leftPre) = SplitVersion(left);
        var (rightCore, rightPre) = SplitVersion(right);
        var core = CompareIdentifiers(leftCore, rightCore, pad: true);
        if (core != 0)
        {
            return core;
        }

        // A release follows every prerelease of the same core version.
        if (leftPre.Length == 0 || rightPre.Length == 0)
        {
            return (leftPre.Length == 0 ? 1 : 0) - (rightPre.Length == 0 ? 1 : 0);
        }

        return CompareIdentifiers(leftPre, rightPre, pad: false);
    }

    /// <summary>
    /// The environment a child process starts from: <c>PATH</c>, the home, temp and (on Windows) system folders, and
    /// every <c>DOTNET_*</c> variable of <paramref name="variables"/>; <c>DOTNET_ROOT</c> is set from
    /// <c>DOTNET_HOST_PATH</c> when absent, so the apphost finds the runtime.
    /// </summary>
    /// <param name="variables">The variables to choose from, as <see cref="Environment.GetEnvironmentVariables()"/>.</param>
    /// <returns>The chosen variables.</returns>
    public static IReadOnlyDictionary<string, string> LaunchEnvironment(IDictionary variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in variables)
        {
            if (entry.Key is string name && entry.Value is string value
                && (InheritedVariables.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase)))
            {
                environment[name] = value;
            }
        }

        if (!environment.Keys.Any(name => name.Equals("DOTNET_ROOT", StringComparison.OrdinalIgnoreCase))
            && environment.TryGetValue("DOTNET_HOST_PATH", out var host) && Path.GetDirectoryName(host) is { Length: > 0 } root)
        {
            environment["DOTNET_ROOT"] = root;
        }

        return environment;
    }

    /// <summary>
    /// The first argument naming a non-loopback address. Every <c>http(s)</c>, <c>ws(s)</c>, <c>grpc(s)</c> or <c>tcp</c>
    /// URL, the value of an address option (<c>-a</c>, <c>--addr</c>, <c>--address</c>, <c>--diagnostic-addr</c>,
    /// <c>--bind</c>, <c>--listen</c>, <c>--host</c>; as <c>--addr=v</c> or <c>--addr v</c>), and a
    /// <c>host:port</c> option value (<c>--x=host:port</c>) must name <c>localhost</c> or a loopback IP. A bare
    /// <c>host:port</c> argument is an address unless its host is a word (<c>x:1</c> is a Rego expression, not an
    /// address), so an empty host (every interface) or an IP or dotted name must be loopback too.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <returns>The argument, or <see langword="null"/> when every one stays on loopback.</returns>
    public static string? NonLoopbackArgument(IEnumerable<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? previous = null;
        foreach (var arg in args)
        {
            var urls = NetworkUrl.Matches(arg);
            if (urls.Count > 0
                ? urls.Any(url => !IsLoopbackHost(UrlHost(url.Groups["authority"].Value)))
                : !StaysOnLoopback(arg, previous))
            {
                return arg;
            }

            previous = arg;
        }

        return null;
    }

    private static (string[] Core, string[] Prerelease) SplitVersion(string version)
    {
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        version = plus < 0 ? version : version[..plus];
        var dash = version.IndexOf('-', StringComparison.Ordinal);
        return dash < 0 ? (version.Split('.'), []) : (version[..dash].Split('.'), version[(dash + 1)..].Split('.'));
    }

    // Numeric identifiers compare as numbers and precede alphanumeric ones (SemVer 11.4); a missing core part is 0,
    // and a shorter prerelease whose identifiers all match precedes the longer one.
    private static int CompareIdentifiers(string[] left, string[] right, bool pad)
    {
        for (var i = 0; i < Math.Max(left.Length, right.Length); i++)
        {
            if (!pad && (i >= left.Length || i >= right.Length))
            {
                return left.Length.CompareTo(right.Length);
            }

            var a = i < left.Length ? left[i] : "0";
            var b = i < right.Length ? right[i] : "0";
            var aNumeric = long.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var x);
            var bNumeric = long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var y);
            var compared = aNumeric && bNumeric ? x.CompareTo(y) : aNumeric ? -1 : bNumeric ? 1 : string.CompareOrdinal(a, b);
            if (compared != 0)
            {
                return compared;
            }
        }

        return 0;
    }

    private static string UrlHost(string authority)
    {
        var host = authority[(authority.LastIndexOf('@') + 1)..];
        if (host.StartsWith('['))
        {
            var close = host.IndexOf(']', StringComparison.Ordinal);
            return close < 0 ? host : host[..(close + 1)];
        }

        var colon = host.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? host : host[..colon];
    }

    private static bool StaysOnLoopback(string arg, string? previous)
    {
        var equals = arg.StartsWith('-') ? arg.IndexOf('=', StringComparison.Ordinal) : -1;
        if (equals > 0)
        {
            var value = arg[(equals + 1)..];
            return AddressOptions.Contains(arg[..equals])
                ? IsLoopbackAddress(value)
                : HostPort.Match(value) is not { Success: true } option || IsLoopbackHost(option.Groups["host"].Value);
        }

        if (previous is not null && AddressOptions.Contains(previous))
        {
            return IsLoopbackAddress(arg);
        }

        return HostPort.Match(arg) is not { Success: true } bare || IsWord(bare.Groups["host"].Value) || IsLoopbackHost(bare.Groups["host"].Value);
    }

    // An address option's value: host:port, :port, [v6]:port or a host alone.
    private static bool IsLoopbackAddress(string value) =>
        IsLoopbackHost(HostPort.Match(value) is { Success: true } address ? address.Groups["host"].Value : value);

    // A Rego-ish identifier: starts with a letter or underscore and has no dot. 0, 10 or db.internal are not words.
    private static bool IsWord(string host) =>
        host.Length > 0 && (char.IsAsciiLetter(host[0]) || host[0] == '_') && !host.Contains('.', StringComparison.Ordinal);

    // Only localhost, a dotted-quad loopback IPv4 or a bracketed loopback IPv6.
    private static bool IsLoopbackHost(string host)
    {
        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            return IPAddress.TryParse(host[1..^1], out var v6) && IPAddress.IsLoopback(v6);
        }

        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (DottedQuad.IsMatch(host) && IPAddress.TryParse(host, out var v4) && IPAddress.IsLoopback(v4));
    }

    private static string SelectVersion(StepReader step, string packages, string? requested)
    {
        if (!Directory.Exists(packages))
        {
            throw step.Fail($"PackagesDir {packages} does not exist, so the {PackageId} package is missing; "
                + "pack it first (dotnet pack src/OpaNet.Cli -o <dir>) or run in the acceptance-process job");
        }

        var versions = PackageVersions(packages);
        if (versions.Count == 0)
        {
            throw step.Fail($"PackagesDir {packages} holds no {PackageId}.<version>.nupkg, so the {PackageId} package is missing; "
                + "pack it first (dotnet pack src/OpaNet.Cli -o <dir>) or run in the acceptance-process job");
        }

        if (requested is null)
        {
            return versions.Max(Comparer<string>.Create(CompareVersions))!;
        }

        return versions.FirstOrDefault(version => string.Equals(version, requested, StringComparison.OrdinalIgnoreCase))
            ?? throw step.Fail($"PackagesDir {packages} holds no {PackageId}.{requested}.nupkg; it holds {PackageId} {string.Join(", ", versions)}");
    }

    private static string DotnetHost(IReadOnlyDictionary<string, string> environment) =>
        environment.TryGetValue("DOTNET_HOST_PATH", out var host) && File.Exists(host) ? host : "dotnet";

    private static ToolProcessSpec UninstallSpec(string toolPath, string? workspace, IReadOnlyDictionary<string, string> environment) =>
        new(
            DotnetHost(environment),
            ["tool", "uninstall", PackageId, "--tool-path", toolPath],
            workspace is not null && Directory.Exists(workspace) ? workspace : Path.GetTempPath(),
            new Dictionary<string, string>(environment, StringComparer.Ordinal) { ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1", ["DOTNET_NOLOGO"] = "1" });

    // stdout parsed when it is one JSON document; anything else (pretty output, nothing) is null.
    private static object? ParseJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonText.Read(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string PackagesDirectory(StepReader step)
    {
        var given = step.Text("packagesDir");
        return Path.GetFullPath(given is null or DefaultPackagesDir ? this.run.PackagesDir : this.ResolvePath(step, "packagesDir", given));
    }

    // toolPath, or else the case's one install.
    private string InstalledToolPath(StepReader step)
    {
        if (step.Text("toolPath") is { } path)
        {
            return this.ResolvePath(step, "toolPath", path);
        }

        var installs = this.Case.Items.Values.OfType<ToolInstall>().ToList();
        return installs.Count == 1
            ? installs[0].ToolPath
            : throw step.Fail($"parameter 'toolPath' is required: the case has {installs.Count} tool installs");
    }

    private string WorkingDirectory(StepReader step)
    {
        if (step.Text("cwd") is not { } cwd)
        {
            return this.Case.Workspace ?? this.run.CreateWorkspace(this.Case).Path;
        }

        var full = this.ResolvePath(step, "cwd", cwd);
        return Directory.Exists(full) ? full : throw step.Fail($"parameter 'cwd': {full} is not a folder");
    }

    private ToolProcessResult Start(StepReader step, ToolProcessSpec spec, CancellationToken cancellation)
    {
        try
        {
            return this.runner.Run(spec, cancellation);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            throw step.Fail($"{spec.FileName} did not start: {error.Message}");
        }
    }

    // A reinstall into a registered tool path (an in-place update) keeps the one registration.
    private void Register(StepReader step, string toolPath)
    {
        var install = new ToolInstall(toolPath, UninstallSpec(toolPath, this.Case.Workspace, this.launch), this.runner, this.uninstallBudget);
        if (!this.Case.Items.TryAdd(ItemPrefix + toolPath, install))
        {
            return;
        }

        try
        {
            this.Case.Resources.Push($"tool {toolPath}", install, stopBudget: install.CaseStopBudget);
        }
        catch (InvalidOperationException refused)
        {
            // The stack did not take it, so nothing else will uninstall it: roll the install back here, bounded.
            this.Case.Items.TryRemove(new KeyValuePair<string, object>(ItemPrefix + toolPath, install));
            string rollback;
            try
            {
                install.Uninstall();
                rollback = "the install was rolled back";
            }
            catch (Exception error) when (error is TimeoutException or InvalidOperationException)
            {
                rollback = $"rolling the install back failed, so it is still there: {error.Message}";
            }

            throw step.Fail($"the install at {toolPath} cannot be a case resource ({refused.Message}); {rollback}");
        }
    }
}


/// <summary>
/// An installed opanet tool, a case resource: disposing it runs <c>dotnet tool uninstall</c> off the caller's thread,
/// killed when it outlasts <see cref="UninstallBudget"/>, so <c>case.end</c> never blocks on it.
/// </summary>
public sealed class ToolInstall : IAsyncDisposable
{
    // A cancelled ToolProcessRunner run settles four tasks in turn (stdin write, stdin close, exit, drain), each bounded by ReapGrace.
    private const int ReapWaits = 4;

    /// <summary>How long a <c>dotnet tool uninstall</c> may run before its process tree is killed.</summary>
    public static readonly TimeSpan UninstallBudget = TimeSpan.FromSeconds(60);

    /// <summary>Slack on top of the uninstall budget and the runner's reap, for thread-pool and scheduling delays.</summary>
    public static readonly TimeSpan StopMargin = TimeSpan.FromSeconds(5);

    /// <summary>How long <c>case.end</c> gives an install with the default <see cref="UninstallBudget"/>: 105 s.</summary>
    /// <remarks>Declared after <see cref="UninstallBudget"/> and <see cref="StopMargin"/>, which it reads.</remarks>
    public static readonly TimeSpan StopBudget = StopBudgetFor(UninstallBudget);

    private readonly ToolProcessSpec uninstall;
    private readonly IToolProcessRunner runner;
    private readonly TimeSpan budget;

    /// <summary>Initializes a new instance of the <see cref="ToolInstall"/> class.</summary>
    /// <param name="toolPath">The tool path.</param>
    /// <param name="uninstall">The <c>dotnet tool uninstall</c> process.</param>
    /// <param name="runner">Starts it.</param>
    /// <param name="uninstallBudget">How long it may run; <see cref="UninstallBudget"/> when <see langword="null"/>.</param>
    public ToolInstall(string toolPath, ToolProcessSpec uninstall, IToolProcessRunner runner, TimeSpan? uninstallBudget = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(toolPath);
        ArgumentNullException.ThrowIfNull(uninstall);
        ArgumentNullException.ThrowIfNull(runner);
        this.budget = uninstallBudget ?? UninstallBudget;
        if (this.budget <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(uninstallBudget), this.budget, "An uninstall budget is positive.");
        }

        this.ToolPath = toolPath;
        this.uninstall = uninstall;
        this.runner = runner;
    }

    /// <summary>Gets the full tool path.</summary>
    public string ToolPath { get; }

    /// <summary>
    /// Gets how long <c>case.end</c> gives this install's disposal: its uninstall budget plus the runner's worst-case
    /// reap, so a killed uninstall reports its own <see cref="TimeoutException"/> before the stack abandons it.
    /// </summary>
    public TimeSpan CaseStopBudget => StopBudgetFor(this.budget);

    /// <summary>
    /// The stop budget an uninstall budget needs: the budget, <see cref="ToolProcessRunner.ReapGrace"/> for each of the
    /// four reap waits of a cancelled run, and <see cref="StopMargin"/>.
    /// </summary>
    /// <param name="uninstallBudget">How long the uninstall may run.</param>
    /// <returns>The stop budget.</returns>
    public static TimeSpan StopBudgetFor(TimeSpan uninstallBudget) =>
        uninstallBudget + (ReapWaits * ToolProcessRunner.ReapGrace) + StopMargin;

    /// <inheritdoc/>
    /// <exception cref="TimeoutException">The uninstall outlasted its budget and was killed: the case reports a leak.</exception>
    /// <exception cref="InvalidOperationException">The uninstall exited non-zero or did not start: the case reports a leak.</exception>
    public async ValueTask DisposeAsync() =>
        await Task.Run(this.Uninstall, CancellationToken.None).ConfigureAwait(false);

    /// <summary>Runs <c>dotnet tool uninstall</c> on the calling thread, killed after the uninstall budget.</summary>
    /// <exception cref="TimeoutException">The uninstall outlasted its budget and was killed.</exception>
    /// <exception cref="InvalidOperationException">The uninstall exited non-zero or did not start.</exception>
    public void Uninstall()
    {
        var command = $"dotnet tool uninstall {ToolDriver.PackageId} --tool-path {this.ToolPath}";
        ToolProcessResult result;
        using (var deadline = new CancellationTokenSource(this.budget))
        {
            try
            {
                result = this.runner.Run(this.uninstall, deadline.Token);
            }
            catch (Win32Exception error)
            {
                throw new InvalidOperationException($"{command} did not start: {error.Message}", error);
            }
        }

        if (result.Cancelled)
        {
            throw new TimeoutException($"{command} did not finish within {this.budget.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)}s; its process tree was killed");
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"{command} exited {result.ExitCode}: {result.Stderr.Trim()}");
        }
    }
}
