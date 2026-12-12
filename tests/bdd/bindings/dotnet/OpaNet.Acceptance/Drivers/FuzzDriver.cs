// -----------------------------------------------------------------------
// <copyright file="FuzzDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>fuzz.run</c> over <c>OpaNet.Fuzz</c>, reached only through <see cref="IProductHost.RunFuzz"/> (Stage 6.3). A seeded
/// run reads <c>testdata/fuzz/&lt;target&gt;/seeds.txt</c> under the run's repository root when it exists (otherwise the
/// target's generator runs alone); <c>replay: true</c> runs each file of <c>testdata/fuzz/&lt;target&gt;/regressions/</c>
/// except <c>*.meta.json</c>, in ordinal name order, through every registered target (Stage 6.4). <c>hostApi</c> fuzzes
/// the designer host the case started; its replay starts a default <c>testServer</c> host for the step when the case has
/// none. Each
/// finding's input bytes are saved to <c>TestResults/fuzz/&lt;target&gt;/</c> in the case's workspace, when it has one.
/// <para>
/// The <c>differential</c> target (Stage 6.5, FUZ-019) instead writes <c>budget</c> programs of the Rego program
/// generator, seeded with <c>seed</c> (<see cref="IProductHost.GenerateFuzzPrograms"/>), to <c>&lt;workspace&gt;/programs</c>
/// and runs <c>pwsh scripts/fuzz-differential.ps1</c> over them against <c>opa</c> 1.23.0 and the <c>opanet</c> tool of
/// the case's <c>tool.install</c>, with <c>-OutDir TestResults/fuzz/differential</c>; the script's JSON summary is the
/// capture. It fails before any process starts when <c>pwsh</c>, <c>opa</c> or the tool is absent (HC-9).
/// </para>
/// </summary>
public sealed class FuzzDriver : AcceptanceDriver
{
    /// <summary>The <c>hostApi</c> target, the one that needs the case's designer host.</summary>
    public const string HostApiTarget = "hostApi";

    /// <summary>The <c>differential</c> target, <c>scripts/fuzz-differential.ps1</c> over generated programs.</summary>
    public const string DifferentialTarget = "differential";

    /// <summary>The differential script, relative to the repository root.</summary>
    public const string DifferentialScript = "scripts/fuzz-differential.ps1";

    /// <summary>The folder, relative to the workspace, the <c>differential</c> target writes its programs to.</summary>
    public const string ProgramsFolder = "programs";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string repoRoot;
    private readonly IProductHost product;
    private readonly IToolProcessRunner runner;
    private readonly IReadOnlyList<string> searchPath;
    private readonly IReadOnlyDictionary<string, string> launch;

    /// <summary>Initializes a new instance of the <see cref="FuzzDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="repoRoot">The repository root the seeds and regression inputs are read from (<see cref="AcceptanceRun.RepoRoot"/>).</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    /// <param name="runner">Starts the <c>differential</c> script; <see cref="ToolProcessRunner.Instance"/> when <see langword="null"/>.</param>
    /// <param name="searchPath">
    /// The folders <c>pwsh</c> and <c>opa</c> are looked up in, and the child's <c>PATH</c>; this process's <c>PATH</c>
    /// when <see langword="null"/>.
    /// </param>
    public FuzzDriver(
        AcceptanceCase context,
        ServiceSeams seams,
        string repoRoot,
        IProductHost? product = null,
        IToolProcessRunner? runner = null,
        IReadOnlyList<string>? searchPath = null)
        : base(context, seams)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        this.repoRoot = repoRoot;
        this.product = product ?? ProductLoadContext.Host;
        this.runner = runner ?? ToolProcessRunner.Instance;
        var launch = new Dictionary<string, string>(ToolDriver.LaunchEnvironment(Environment.GetEnvironmentVariables()), StringComparer.Ordinal);
        var pathKey = launch.Keys.FirstOrDefault(k => k.Equals("PATH", StringComparison.OrdinalIgnoreCase)) ?? "PATH";
        if (searchPath is null)
        {
            this.searchPath = launch.TryGetValue(pathKey, out var path)
                ? path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [];
        }
        else
        {
            this.searchPath = searchPath;
            launch[pathKey] = string.Join(Path.PathSeparator, searchPath);
        }

        this.launch = launch;
    }

    /// <summary>Gets the folder, relative to a workspace, that a target's findings are saved in.</summary>
    /// <param name="target">The target name.</param>
    public static string FindingsFolder(string target) => Path.Combine("TestResults", "fuzz", target);

    /// <summary>Runs <c>fuzz.run</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>
    /// The capture: <c>iterations, crashes, timeouts, findings, inputSha256</c>; for <c>differential</c>
    /// <c>iterations, crashes, timeouts</c> (0)<c>, findings, missingBuiltins, exitCode</c> from the script's summary.
    /// </returns>
    public OrderedMap Run(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var target = step.RequiredText("target");
        var seed = step.Int32("seed") ?? 42;
        var replay = step.Bool("replay") ?? false;
        var budget = step.Int32("budget");
        if (budget is null && !replay)
        {
            throw step.Fail("give 'budget' or 'replay: true'");
        }

        if (budget < 0)
        {
            throw step.Fail($"parameter 'budget' is {budget}, expected 0 or more");
        }

        if (target == DifferentialTarget)
        {
            return replay
                ? throw step.Fail($"target '{DifferentialTarget}' has no regression replay; give 'budget'")
                : this.RunDifferential(step, seed, budget!.Value);
        }

        var root = RepoPath.Resolve(this.repoRoot, $"testdata/fuzz/{target}");
        var seeds = Path.Combine(root, "seeds.txt");
        var replayFiles = replay ? ReplayFiles(Path.Combine(root, "regressions")) : null;

        IProductDesignerHost? replayHost = null;
        using var host = target == HostApiTarget ? this.HostClient(step, replay, out replayHost) : null;
        FuzzRunOutcome outcome;
        try
        {
            outcome = this.product.RunFuzz(new FuzzRunSpec(target, seed, budget ?? 0, File.Exists(seeds) ? seeds : null, replayFiles, host, step.Request.Cancellation));
        }
        finally
        {
            replayHost?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        if (outcome.Error is { } error)
        {
            throw step.Fail($"target '{target}': {error}");
        }

        var findings = outcome.Findings.Select(f =>
        {
            var finding = new OrderedMap();
            finding.Set("iteration", (long)f.Iteration);
            finding.Set("kind", f.Kind);
            finding.Set("exceptionType", f.ExceptionType);
            finding.Set("message", f.Message);
            finding.Set("input", f.Input);
            finding.Set("saved", this.Save(target, replay ? "replay" : $"seed{seed}", f));
            return (object?)finding;
        }).ToList();

        return CaptureBuilder.For(step.Action)
            .Set("iterations", (long)outcome.Iterations)
            .Set("crashes", (long)outcome.Crashes)
            .Set("timeouts", (long)outcome.Timeouts)
            .Set("findings", findings)
            .Set("inputSha256", outcome.InputSha256)
            .Build();
    }

    private static IReadOnlyList<string> ReplayFiles(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(folder)
            .Where(f => !f.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .ToArray();
    }

    // A seeded hostApi run fuzzes the host the case started; a replay without one (FUZ-017 lists hostApi with no
    // host.start) runs against a default testServer host started for the step alone.
    private HttpClient HostClient(StepReader step, bool replay, out IProductDesignerHost? replayHost)
    {
        replayHost = null;
        if (this.Case.Items.TryGetValue(HostDriver.ItemKey, out var item) && item is HostEntry entry)
        {
            return entry.CreateClient();
        }

        if (!replay)
        {
            throw step.Fail($"target '{HostApiTarget}' needs a designer host: run host.start mode: testServer first");
        }

        replayHost = this.product.StartDesignerHost(new DesignerHostSpec(new Dictionary<string, string?>(StringComparer.Ordinal), this.Seams));
        return replayHost.CreateClient();
    }

    private OrderedMap RunDifferential(StepReader step, int seed, int budget)
    {
        // HC-9: every absent executable is named before anything is generated or started.
        var pwsh = this.FindExecutable("pwsh");
        var opa = this.FindExecutable("opa");
        var missing = new List<string>();
        if (pwsh is null)
        {
            missing.Add($"pwsh (not on the search path {this.SearchPathText()})");
        }

        if (opa is null)
        {
            missing.Add($"opa 1.23.0 (not on the search path {this.SearchPathText()})");
        }

        var installs = this.Case.Items.Values.OfType<ToolInstall>().ToList();
        string? opanet = null;
        if (installs.Count != 1)
        {
            missing.Add($"the {ToolDriver.CommandName} tool (the case has {installs.Count} tool installs; run tool.install first)");
        }
        else
        {
            opanet = Path.Combine(installs[0].ToolPath, OperatingSystem.IsWindows() ? ToolDriver.CommandName + ".exe" : ToolDriver.CommandName);
            if (!File.Exists(opanet))
            {
                missing.Add($"the {ToolDriver.CommandName} tool ({opanet} does not exist)");
            }
        }

        if (missing.Count > 0)
        {
            throw step.Fail($"target '{DifferentialTarget}' needs pwsh, opa 1.23.0 and the installed {ToolDriver.CommandName} tool; missing: {string.Join("; ", missing)}");
        }

        var script = RepoPath.Resolve(this.repoRoot, DifferentialScript);
        if (!File.Exists(script))
        {
            throw step.Fail($"target '{DifferentialTarget}': {script} does not exist");
        }

        if (this.Case.Workspace is not { } workspace)
        {
            throw step.Fail($"target '{DifferentialTarget}' writes its programs to the case's workspace: run fixture.workspace first");
        }

        var programs = Path.Combine(workspace, ProgramsFolder);
        if (Directory.Exists(programs))
        {
            Directory.Delete(programs, recursive: true);
        }

        Directory.CreateDirectory(programs);
        var width = Math.Max(5, budget.ToString(CultureInfo.InvariantCulture).Length);
        var generated = this.product.GenerateFuzzPrograms(seed, budget);
        for (var i = 0; i < generated.Count; i++)
        {
            var name = i.ToString("D" + width.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(programs, name + ".rego"), generated[i].Module, Utf8NoBom);
            File.WriteAllText(Path.Combine(programs, name + ".input.json"), generated[i].Input, Utf8NoBom);
        }

        string[] args =
        [
            "-NoProfile", "-NonInteractive", "-File", script,
            "-ProgramsDir", programs, "-Opanet", opanet!, "-Opa", opa!,
            "-OutDir", Path.Combine(workspace, FindingsFolder(DifferentialTarget)),
        ];
        ToolProcessResult result;
        try
        {
            result = this.runner.Run(new ToolProcessSpec(pwsh!, args, workspace, this.launch), step.Request.Cancellation);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            throw step.Fail($"target '{DifferentialTarget}': {pwsh} did not start: {e.Message}");
        }

        if (result.Cancelled)
        {
            throw HandlerErrors.TimedOut(step.Request, $"pwsh {DifferentialScript}");
        }

        if (result.ExitCode is not (0 or 1) || DifferentialSummary(result.Stdout) is not { } summary)
        {
            throw step.Fail($"target '{DifferentialTarget}': {DifferentialScript} exited {result.ExitCode}: {Detail(result)}");
        }

        return CaptureBuilder.For(step.Action)
            .Set("iterations", summary.Iterations)
            .Set("crashes", summary.Crashes)
            .Set("timeouts", 0L)
            .Set("findings", summary.Findings)
            .Set("missingBuiltins", summary.MissingBuiltins)
            .Set("exitCode", (long)result.ExitCode)
            .Build();
    }

    // The script's summary is its last non-empty stdout line: {"iterations","crashes","findings","missingBuiltins"}.
    private static DiffSummary? DifferentialSummary(string stdout)
    {
        var line = stdout.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        if (line is null)
        {
            return null;
        }

        try
        {
            return JsonText.Read(line) is OrderedMap map
                && map.TryGet("iterations", out var iterations) && iterations is long i
                && map.TryGet("crashes", out var crashes) && crashes is long c
                && map.TryGet("findings", out var findings) && findings is IReadOnlyList<object?> f
                && map.TryGet("missingBuiltins", out var missingBuiltins) && missingBuiltins is long m
                ? new DiffSummary(i, c, f, m)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Detail(ToolProcessResult result) =>
        result.Stderr.Trim() is { Length: > 0 } stderr ? stderr : result.Stdout.Trim() is { Length: > 0 } stdout ? stdout : "(no output)";

    private string? FindExecutable(string name)
    {
        string[] names = OperatingSystem.IsWindows() ? [name + ".exe", name + ".cmd", name + ".bat"] : [name];
        foreach (var folder in this.searchPath)
        {
            foreach (var candidate in names)
            {
                var path = Path.Combine(folder, candidate);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        return null;
    }

    private string SearchPathText() =>
        this.searchPath.Count == 0 ? "(empty)" : string.Join(Path.PathSeparator, this.searchPath);

    private sealed record DiffSummary(long Iterations, long Crashes, IReadOnlyList<object?> Findings, long MissingBuiltins);

    private string? Save(string target, string run, FuzzRunFinding finding)
    {
        if (this.Case.Workspace is not { } workspace)
        {
            return null;
        }

        var folder = Path.Combine(workspace, FindingsFolder(target));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{run}-iter{finding.Iteration}.input"));
        File.WriteAllBytes(path, finding.InputBytes);
        return path;
    }
}
