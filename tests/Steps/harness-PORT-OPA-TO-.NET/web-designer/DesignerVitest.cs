// -----------------------------------------------------------------------
// <copyright file="DesignerVitest.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Reqnroll;

/// <summary>
/// Runs one QA-owned Vitest spec from <c>tests/Features/.../web-designer/vitest</c> against the real
/// <c>web/designer</c> modules: the spec and its support files are staged under
/// <c>web/designer/src/__forge_e2e__/&lt;run&gt;/</c>, the scenario's data is passed through <c>FORGE_E2E_INPUT</c>,
/// and the JSON the spec wrote to <c>FORGE_E2E_OBSERVATIONS</c> is returned. Shared by every web-designer binding class
/// so all npm and Vitest work in <c>web/designer</c> is serialized by one <see cref="NodeGate"/>. It is the single
/// owner of spec staging, report validation and the process runner; binding classes must not keep their own copies.
/// </summary>
internal static class DesignerVitest
{
    private const string E2eFolderName = "__forge_e2e__";

    private const int MaxVitestAttempts = 3;

    private static readonly TimeSpan VitestTimeout = TimeSpan.FromMinutes(5);

    // Vitest's own pool errors when its worker never answers within the hard-coded 60 s START_TIMEOUT (seen on a
    // loaded host). The JSON reporter drops them, so the default reporter runs beside it to print them as unhandled
    // errors. Only these errors on a run that collected no test earn a rerun, never a failed or skipped test.
    private static readonly string[] WorkerStartFailures =
    [
        "[vitest-pool]: Failed to start ",
        "[vitest-pool]: Timeout starting ",
    ];

    private static readonly Regex AnsiEscape = new(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

    /// <summary>
    /// Gets the gate every <c>npm ci</c>, staging and Vitest run in <c>web/designer</c> takes: <c>npm ci</c> replaces
    /// node_modules, and staging purges every stage it finds, so none of them may overlap.
    /// </summary>
    public static SemaphoreSlim NodeGate { get; } = new(1, 1);

    public static string RepoRoot { get; } = FindRepoRoot();

    public static string DesignerDir => Path.Combine(RepoRoot, "web", "designer");

    public static string SpecSourceDir =>
        Path.Combine(RepoRoot, "tests", "Features", "harness-PORT-OPA-TO-.NET", "web-designer", "vitest");

    /// <summary>
    /// Stages <paramref name="spec"/> with <c>harness.ts</c> and <paramref name="supportFiles"/>, runs it, asserts its
    /// single test <paramref name="title"/> passed (never skipped), and returns its recorded observation.
    /// </summary>
    public static async Task<JsonObject> RunSpecAsync(
        string spec,
        string title,
        JsonObject input,
        IReqnrollOutputHelper output,
        params string[] supportFiles)
    {
        string[] files = ["harness.ts", .. supportFiles, spec];
        foreach (var file in files)
        {
            File.Exists(Path.Combine(SpecSourceDir, file)).Should().BeTrue("the QA spec file {0} is committed", file);
        }

        var run = Guid.NewGuid().ToString("N")[..8];

        // The specs import the designer by relative path, so they are staged under src/. tsconfig.json and
        // vite.config.ts exclude src/__forge_e2e__ from `tsc` and from a plain `npm test`; only the spec named in
        // FORGE_E2E_SPEC is collected, so a stage left behind by a killed host cannot break the designer gates.
        var e2eRoot = Path.Combine(DesignerDir, "src", E2eFolderName);
        var stage = Path.Combine(e2eRoot, run);
        var specRelative = $"src/{E2eFolderName}/{run}/{spec}";
        var scratch = Path.Combine(Path.GetTempPath(), $"opanet-e2e-designer-{run}");
        Directory.CreateDirectory(scratch);

        var inputFile = Path.Combine(scratch, "input.json");
        var observationFile = Path.Combine(scratch, "observation.json");
        var reportFile = Path.Combine(scratch, "report.json");
        try
        {
            await File.WriteAllTextAsync(inputFile, input.ToJsonString());

            ProcessResult result;

            // Staging runs under NodeGate, so no other run's stage is live and every existing entry is stale.
            await NodeGate.WaitAsync();
            try
            {
                PurgeStaleStages(e2eRoot);
                Directory.CreateDirectory(stage);
                foreach (var file in files)
                {
                    File.Copy(Path.Combine(SpecSourceDir, file), Path.Combine(stage, file));
                }

                var vitest = Path.Combine(DesignerDir, "node_modules", "vitest", "vitest.mjs");
                File.Exists(vitest).Should().BeTrue("node_modules must be restored before a spec runs");
                for (var attempt = 1; ; attempt++)
                {
                    File.Delete(reportFile);
                    File.Delete(observationFile);
                    result = await RunAsync(
                        "node",
                        [vitest, "run", specRelative, "--reporter=default", "--reporter=json", $"--outputFile.json={reportFile}"],
                        DesignerDir,
                        env =>
                        {
                            env["FORGE_E2E_SPEC"] = specRelative;
                            env["FORGE_E2E_INPUT"] = inputFile;
                            env["FORGE_E2E_OBSERVATIONS"] = observationFile;
                            env["CI"] = "true";
                        },
                        VitestTimeout);
                    var reportJson = File.Exists(reportFile) ? await File.ReadAllTextAsync(reportFile) : null;
                    if (attempt == MaxVitestAttempts || !WorkerFailedToStart(result.ExitCode, reportJson, result.Tail))
                    {
                        break;
                    }

                    output.WriteLine($"vitest {spec}: the pool worker did not start (attempt {attempt} of {MaxVitestAttempts}); rerunning:\n{result.Tail}");
                }
            }
            finally
            {
                TryDelete(stage);
                if (Directory.Exists(e2eRoot) && !Directory.EnumerateFileSystemEntries(e2eRoot).Any())
                {
                    TryDelete(e2eRoot);
                }

                NodeGate.Release();
            }

            output.WriteLine($"vitest {spec} exited {result.ExitCode}");
            File.Exists(reportFile).Should().BeTrue("vitest must write its JSON report:\n{0}", result.Tail);
            var report = JsonNode.Parse(await File.ReadAllTextAsync(reportFile))!;
            var assertions = report["testResults"]!.AsArray().SelectMany(f => f!["assertionResults"]!.AsArray()).ToList();
            var failures = string.Join(
                "\n",
                report["testResults"]!.AsArray().Select(f => (string?)f!["message"])
                    .Concat(assertions.SelectMany(a => a!["failureMessages"]?.AsArray() ?? []).Select(m => (string?)m))
                    .Where(m => !string.IsNullOrEmpty(m)));
            assertions.Should().HaveCount(1, "the spec holds one test:\n{0}\n{1}", failures, result.Tail);
            ((string?)assertions[0]!["title"]).Should().Be(title);
            ((string?)assertions[0]!["status"]).Should().Be("passed", "the spec must pass, never skip:\n{0}\n{1}", failures, result.Tail);
            ((int)report["numPendingTests"]!).Should().Be(0);
            ((int)report["numTodoTests"]!).Should().Be(0);
            result.ExitCode.Should().Be(0, result.Tail);

            File.Exists(observationFile).Should().BeTrue("the spec records its observations");
            return JsonNode.Parse(await File.ReadAllTextAsync(observationFile))!.AsObject();
        }
        finally
        {
            TryDelete(scratch);
        }
    }

    /// <summary>
    /// Runs <paramref name="fileName"/> with its output captured, killing the process tree and throwing on timeout.
    /// Callers that touch <c>web/designer</c> must hold <see cref="NodeGate"/>.
    /// </summary>
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> args,
        string workingDirectory,
        Action<IDictionary<string, string?>>? configure,
        TimeSpan timeout)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        configure?.Invoke(info.Environment);

        var log = new StringBuilder();
        using var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (log) { log.AppendLine(e.Data); } } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (log) { log.AppendLine(e.Data); } } };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} {string.Join(' ', info.ArgumentList)} did not finish within {timeout}.\n{Tail(log)}");
        }

        process.WaitForExit();
        return new ProcessResult(process.ExitCode, Tail(log));
    }

    /// <summary>
    /// Returns whether a failed Vitest run never started its pool worker: the run exited non-zero, its JSON report
    /// exists and collected no test (so no assertion ran), and the output carries one of Vitest's worker-start errors.
    /// </summary>
    internal static bool WorkerFailedToStart(int exitCode, string? reportJson, string output)
    {
        if (exitCode == 0 || reportJson is null)
        {
            return false;
        }

        JsonNode? report;
        try
        {
            report = JsonNode.Parse(reportJson);
        }
        catch (JsonException)
        {
            return false;
        }

        if (report is not JsonObject run
            || run["numTotalTests"]?.GetValue<int>() is not 0
            || (run["testResults"] as JsonArray ?? []).Any(f => f?["assertionResults"] is JsonArray { Count: > 0 }))
        {
            return false;
        }

        var plain = AnsiEscape.Replace(output, string.Empty);
        return WorkerStartFailures.Any(m => plain.Contains(m, StringComparison.Ordinal));
    }

    // Removes stages a killed or timed-out run left behind; a stage that cannot be removed fails the run loudly
    // rather than lingering unnoticed behind the .gitignore entry. Runs under NodeGate, so no live stage exists.
    private static void PurgeStaleStages(string e2eRoot)
    {
        if (!Directory.Exists(e2eRoot))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(e2eRoot).ToList())
        {
            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, recursive: true);
            }
            else
            {
                File.Delete(entry);
            }
        }

        Directory.EnumerateFileSystemEntries(e2eRoot).Should().BeEmpty("stale {0} stages must be removed before staging", E2eFolderName);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return OnDiskCasing(dir);
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    // AppContext.BaseDirectory keeps the caller's casing (e.g. "e:\work\..."). Node keys ES modules by URL, so a cwd
    // whose casing differs from the real path makes the spec import a second copy of `vitest` and fail with
    // "Vitest failed to find the current suite". Every path handed to node is therefore rebuilt from on-disk names.
    private static string OnDiskCasing(DirectoryInfo dir)
    {
        if (!OperatingSystem.IsWindows())
        {
            return dir.FullName;
        }

        var segments = new Stack<string>();
        for (var current = dir; current.Parent is not null; current = current.Parent)
        {
            var actual = current.Parent.EnumerateDirectories(current.Name).FirstOrDefault();
            segments.Push(actual?.Name ?? current.Name);
        }

        var root = dir.Root.FullName;
        if (root.Length >= 2 && root[1] == ':')
        {
            root = char.ToUpperInvariant(root[0]) + root[1..];
        }

        return Path.Combine([root, .. segments]);
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string Tail(StringBuilder log)
    {
        string text;
        lock (log)
        {
            text = log.ToString();
        }

        return text.Length <= 6000 ? text : "..." + text[^6000..];
    }

    internal sealed record ProcessResult(int ExitCode, string Tail);
}
