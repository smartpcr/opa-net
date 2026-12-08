// -----------------------------------------------------------------------
// <copyright file="HeadSha.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Cli.Ledger;

using System.Diagnostics;
using System.Text.Json;

/// <summary>
/// Resolves the <c>headSha</c> of an acceptance run (decision D-12): the PR head commit the gate ran on, never GitHub's
/// synthetic merge commit. On a <c>pull_request</c> run both <c>GITHUB_SHA</c> and <c>git rev-parse HEAD</c> name the
/// merge of the head into the base, so the head is read from the event payload instead.
/// </summary>
public static class HeadSha
{
    /// <summary>The variable naming the event that triggered the workflow run.</summary>
    public const string EventNameVariable = "GITHUB_EVENT_NAME";

    /// <summary>The variable holding the path of the event payload JSON.</summary>
    public const string EventPathVariable = "GITHUB_EVENT_PATH";

    /// <summary>The variable holding the commit the workflow run checked out.</summary>
    public const string ShaVariable = "GITHUB_SHA";

    /// <summary>
    /// Resolves the head commit in the D-12 order: (1) on a <c>pull_request</c> run, <c>pull_request.head.sha</c> from
    /// the JSON at <c>GITHUB_EVENT_PATH</c>, with no fallback; (2) otherwise <c>GITHUB_SHA</c>; (3) otherwise
    /// <paramref name="gitHead"/>; (4) otherwise <see langword="null"/>.
    /// </summary>
    /// <param name="getEnv">Reads an environment variable; <see langword="null"/> when unset.</param>
    /// <param name="readFile">Reads a file's text; <see langword="null"/> when it does not exist.</param>
    /// <param name="gitHead">Returns <c>git rev-parse HEAD</c>, or <see langword="null"/> when it is unavailable.</param>
    /// <returns>The head commit, or <see langword="null"/> when none of the sources names one.</returns>
    /// <exception cref="InvalidOperationException">
    /// A <c>pull_request</c> run whose event file, or its <c>pull_request.head.sha</c> field, is missing.
    /// </exception>
    public static string? Resolve(Func<string, string?> getEnv, Func<string, string?> readFile, Func<string?> gitHead)
    {
        ArgumentNullException.ThrowIfNull(getEnv);
        ArgumentNullException.ThrowIfNull(readFile);
        ArgumentNullException.ThrowIfNull(gitHead);

        if (string.Equals(getEnv(EventNameVariable), "pull_request", StringComparison.Ordinal))
        {
            return PullRequestHead(getEnv(EventPathVariable), readFile);
        }

        var sha = getEnv(ShaVariable);
        if (!string.IsNullOrWhiteSpace(sha))
        {
            return sha.Trim();
        }

        var head = gitHead();
        return string.IsNullOrWhiteSpace(head) ? null : head.Trim();
    }

    /// <summary>Resolves the head commit from the real environment, <see cref="File.ReadAllText(string)"/> and <c>git</c>.</summary>
    /// <returns>The head commit, or <see langword="null"/> when none of the sources names one.</returns>
    /// <exception cref="InvalidOperationException">A <c>pull_request</c> run without a usable event payload.</exception>
    public static string? FromProcess() =>
        Resolve(Environment.GetEnvironmentVariable, path => File.Exists(path) ? File.ReadAllText(path) : null, GitRevParseHead);

    private static string PullRequestHead(string? eventPath, Func<string, string?> readFile)
    {
        if (string.IsNullOrWhiteSpace(eventPath))
        {
            throw new InvalidOperationException(
                $"{EventNameVariable} is pull_request but {EventPathVariable} is not set; the PR head commit cannot be read.");
        }

        var text = readFile(eventPath)
            ?? throw new InvalidOperationException($"The pull_request event file '{eventPath}' does not exist; the PR head commit cannot be read.");

        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("pull_request", out var pullRequest)
                && pullRequest.ValueKind == JsonValueKind.Object
                && pullRequest.TryGetProperty("head", out var head)
                && head.ValueKind == JsonValueKind.Object
                && head.TryGetProperty("sha", out var sha)
                && sha.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(sha.GetString()))
            {
                return sha.GetString()!.Trim();
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"The pull_request event file '{eventPath}' is not valid JSON: {ex.Message}", ex);
        }

        throw new InvalidOperationException($"The pull_request event file '{eventPath}' has no pull_request.head.sha.");
    }

    private static string? GitRevParseHead()
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", "rev-parse HEAD")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
            if (git is null)
            {
                return null;
            }

            var stderr = git.StandardError.ReadToEndAsync();
            var output = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            _ = stderr.GetAwaiter().GetResult();
            return git.ExitCode == 0 && !string.IsNullOrWhiteSpace(output) ? output.Trim() : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
