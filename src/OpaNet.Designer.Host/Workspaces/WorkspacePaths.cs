// -----------------------------------------------------------------------
// <copyright file="WorkspacePaths.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

using System.Security.Cryptography;
using System.Text;

/// <summary>A workspace id or path that is malformed or escapes the workspace root (C-62, <c>opanet_invalid_path</c>).</summary>
public sealed class WorkspacePathException : ArgumentException
{
    /// <summary>The error code reported for an invalid path (tech-spec 7.1).</summary>
    public const string InvalidPathCode = "opanet_invalid_path";

    /// <summary>Initializes a new instance of the <see cref="WorkspacePathException"/> class.</summary>
    /// <param name="message">Why the path was rejected.</param>
    public WorkspacePathException(string message)
        : base(message)
    {
    }

    /// <summary>Gets the catalog code, <c>opanet_invalid_path</c>.</summary>
    public string Code => InvalidPathCode;
}

/// <summary>
/// A valid workspace path that cannot hold a file because the workspace occupies it differently
/// (<c>opanet_path_conflict</c>): the target is a directory, or a parent segment is an existing file.
/// </summary>
public sealed class WorkspacePathConflictException : IOException
{
    /// <summary>The error code reported for an occupied path (tech-spec 7.1).</summary>
    public const string PathConflictCode = "opanet_path_conflict";

    /// <summary>Initializes a new instance of the <see cref="WorkspacePathConflictException"/> class.</summary>
    /// <param name="message">Why the path cannot be written or deleted.</param>
    public WorkspacePathConflictException(string message)
        : base(message)
    {
    }

    /// <summary>Gets the catalog code, <c>opanet_path_conflict</c>.</summary>
    public string Code => PathConflictCode;
}

/// <summary>
/// Store-independent workspace id and path rules (architecture.md 6.3, C-62): ids are a single safe segment; paths are
/// relative, <c>/</c>-separated, never contain <c>..</c>, a drive or a rooted prefix, and use only characters that name
/// the same file on Windows and Linux (no Windows device names such as <c>CON</c> or <c>nul.rego</c>).
/// </summary>
public static class WorkspacePaths
{
    // Reserved on Windows (plus ':' for drives and alternate data streams); rejected everywhere so a workspace written
    // on one OS opens on the other.
    private static readonly char[] ReservedCharacters = ['<', '>', ':', '"', '|', '?', '*'];

    // Windows device names: a segment whose stem (text before the first '.') is one of these addresses the device, not a
    // file, whatever its extension. The superscript digits are reserved by Windows as well.
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM\u00B9", "COM\u00B2", "COM\u00B3",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3",
    };

    /// <summary>Validates a workspace id.</summary>
    /// <param name="workspaceId">The id.</param>
    /// <returns>The id, unchanged.</returns>
    /// <exception cref="WorkspacePathException">The id is empty, not a single segment, or contains reserved characters.</exception>
    public static string NormalizeWorkspaceId(string? workspaceId)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            throw new WorkspacePathException("The workspace id is empty.");
        }

        if (workspaceId.Contains('/') || workspaceId.Contains('\\'))
        {
            throw new WorkspacePathException($"The workspace id '{workspaceId}' must be a single path segment.");
        }

        ValidateSegment(workspaceId, workspaceId);
        return workspaceId;
    }

    /// <summary>Normalizes a workspace-relative file path to its <c>/</c>-separated form.</summary>
    /// <param name="path">The path; <c>\</c> is treated as a separator, empty and <c>.</c> segments are dropped.</param>
    /// <returns>The normalized path, for example <c>policies/authz.rego</c>.</returns>
    /// <exception cref="WorkspacePathException">The path is empty, absolute, contains <c>..</c> or a reserved character.</exception>
    public static string NormalizeFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new WorkspacePathException("The file path is empty.");
        }

        var unified = path.Replace('\\', '/');
        if (unified.StartsWith('/') || Path.IsPathRooted(path) || Path.IsPathRooted(unified))
        {
            throw new WorkspacePathException($"The file path '{path}' must be relative to the workspace.");
        }

        var segments = new List<string>();
        foreach (var segment in unified.Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            ValidateSegment(segment, path);
            segments.Add(segment);
        }

        if (segments.Count == 0)
        {
            throw new WorkspacePathException($"The file path '{path}' does not name a file.");
        }

        return string.Join('/', segments);
    }

    private static void ValidateSegment(string segment, string original)
    {
        if (segment == "." || segment == "..")
        {
            throw new WorkspacePathException($"The path '{original}' must not contain '{segment}' segments.");
        }

        foreach (var c in segment)
        {
            if (char.IsControl(c) || Array.IndexOf(ReservedCharacters, c) >= 0)
            {
                throw new WorkspacePathException($"The path '{original}' contains the reserved character U+{(int)c:X4}.");
            }
        }

        // Windows silently trims trailing dots and spaces, which would alias another name.
        if (segment.EndsWith('.') || segment.EndsWith(' ') || segment.StartsWith(' '))
        {
            throw new WorkspacePathException($"The path segment '{segment}' must not start with a space or end with a dot or space.");
        }

        // Windows also ignores spaces between the device name and the extension ("nul .rego").
        var dot = segment.IndexOf('.');
        var stem = (dot < 0 ? segment : segment[..dot]).TrimEnd(' ');
        if (ReservedDeviceNames.Contains(stem))
        {
            throw new WorkspacePathException($"The path segment '{segment}' is a reserved Windows device name.");
        }
    }
}

/// <summary>Strong, content-derived entity tags and <c>If-Match</c> evaluation shared by the workspace stores.</summary>
public static class WorkspaceETags
{
    /// <summary>Computes the quoted strong etag of a file's text (SHA-256 of its UTF-8 bytes, first 128 bits).</summary>
    /// <param name="content">The text.</param>
    /// <returns>The quoted etag, for example <c>"3f2a…"</c>.</returns>
    public static string Compute(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return "\"" + Convert.ToHexStringLower(hash.AsSpan(0, 16)) + "\"";
    }

    /// <summary>Evaluates an <c>If-Match</c> precondition (RFC 9110 13.1.1, strong comparison).</summary>
    /// <param name="ifMatch">The header value; <see langword="null"/> or empty means no precondition.</param>
    /// <param name="current">The current etag, or <see langword="null"/> when the file does not exist.</param>
    /// <returns><see langword="true"/> when the request may proceed.</returns>
    public static bool Satisfies(string? ifMatch, string? current)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return true;
        }

        if (current is null)
        {
            return false;
        }

        foreach (var raw in ifMatch.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // Weak validators never match under strong comparison.
            if (raw == "*" || (!raw.StartsWith("W/", StringComparison.Ordinal) && string.Equals(Quote(raw), current, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static string Quote(string tag) => tag.Length >= 2 && tag[0] == '"' && tag[^1] == '"' ? tag : "\"" + tag + "\"";
}
