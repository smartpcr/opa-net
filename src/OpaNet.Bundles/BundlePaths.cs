// -----------------------------------------------------------------------
// <copyright file="BundlePaths.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

/// <summary>Bundle-relative path handling shared by the sources, reader and writer.</summary>
internal static class BundlePaths
{
    /// <summary>
    /// Normalizes a bundle file path to <c>a/b/c</c>: backslashes become slashes, leading <c>/</c> and <c>./</c>
    /// and empty or <c>.</c> segments are dropped.
    /// </summary>
    /// <exception cref="RegoBundleException">
    /// The path is empty, has a <c>..</c> segment, or has a segment with <c>:</c> (a Windows drive such as
    /// <c>C:</c> or an alternate data stream), any of which could resolve outside the bundle root.
    /// </exception>
    public static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s != ".")
            .ToArray();
        if (segments.Length == 0 || segments.Any(s => s == ".." || s.Contains(':', StringComparison.Ordinal)))
        {
            throw new RegoBundleException($"bundle file path '{path}' is not a relative path inside the bundle");
        }

        return string.Join('/', segments);
    }

    /// <summary>Splits a normalized root or directory path into segments; the empty root has none.</summary>
    public static string[] Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Gets a value indicating whether <paramref name="prefix"/> is a segment-wise prefix of <paramref name="path"/>.</summary>
    public static bool IsPrefix(IReadOnlyList<string> prefix, IReadOnlyList<string> path)
    {
        if (prefix.Count > path.Count)
        {
            return false;
        }

        for (var i = 0; i < prefix.Count; i++)
        {
            if (!string.Equals(prefix[i], path[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Formats roots as OPA does in its error messages, e.g. <c>[authz other]</c>.</summary>
    public static string FormatRoots(IEnumerable<string> roots) => "[" + string.Join(' ', roots) + "]";
}