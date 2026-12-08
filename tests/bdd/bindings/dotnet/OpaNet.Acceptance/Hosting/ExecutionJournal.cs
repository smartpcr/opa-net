// -----------------------------------------------------------------------
// <copyright file="ExecutionJournal.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

using System.Text;
using System.Text.Json;

/// <summary>
/// The executed-test journal (<c>acceptance-executed.jsonl</c>, architecture 3.7): one JSON line
/// <c>{ "suite", "case", "row" }</c> per <c>case.begin</c>, appended and flushed under a lock before
/// <c>case.begin</c> returns, so <c>verify-acceptance-run.ps1</c> can match executed tests against expected ones.
/// </summary>
public sealed class ExecutionJournal
{
    /// <summary>The environment variable that names the journal file; no journal is written when it is unset.</summary>
    public const string Variable = "OPANET_ACCEPTANCE_JOURNAL";

    // One lock for every journal in the process: two runs pointed at the same file must not interleave lines.
    private static readonly object Gate = new();

    /// <summary>Initializes a new instance of the <see cref="ExecutionJournal"/> class.</summary>
    /// <param name="path">The journal file; created, with its folder, on the first append.</param>
    public ExecutionJournal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        this.Path = System.IO.Path.GetFullPath(path);
    }

    /// <summary>Gets the absolute path of the journal file.</summary>
    public string Path { get; }

    /// <summary>Opens the journal <see cref="Variable"/> names, or returns <see langword="null"/> when it is unset.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="baseDirectory">The absolute folder a relative path is resolved against (the repository root).</param>
    public static ExecutionJournal? FromEnvironment(Func<string, string?> environment, string baseDirectory)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrEmpty(baseDirectory);
        var path = environment(Variable)?.Trim();
        return string.IsNullOrEmpty(path) ? null : new ExecutionJournal(System.IO.Path.GetFullPath(path, baseDirectory));
    }

    /// <summary>Formats the journal line of <paramref name="key"/>, without the line break.</summary>
    public static string Line(CaseKey key)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("suite", key.Suite);
            writer.WriteString("case", key.Case);
            if (key.Row is { } row)
            {
                writer.WriteNumber("row", row);
            }
            else
            {
                writer.WriteNull("row");
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Appends the line of <paramref name="key"/> and flushes it to disk before returning.</summary>
    public void Append(CaseKey key)
    {
        var bytes = Encoding.UTF8.GetBytes(Line(key) + "\n");
        lock (Gate)
        {
            var folder = System.IO.Path.GetDirectoryName(this.Path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            using var stream = new FileStream(this.Path, FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
    }
}
