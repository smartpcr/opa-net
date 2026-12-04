// -----------------------------------------------------------------------
// <copyright file="EmbeddedResources.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Reflection;
using System.Text;

/// <summary>
/// Reads fixture data compiled into a test assembly as <c>EmbeddedResource</c>
/// (architecture.md 9.0 rule 5). Loading a manifest resource is not file-system I/O.
/// </summary>
public static class EmbeddedResources
{
    /// <summary>
    /// Opens the manifest resource <paramref name="name"/> from <paramref name="assembly"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The resource does not exist; the message lists the available names.</exception>
    public static Stream Open(Assembly assembly, string name)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrEmpty(name);

        var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            var available = string.Join(", ", assembly.GetManifestResourceNames().OrderBy(n => n, StringComparer.Ordinal));
            throw new InvalidOperationException(
                $"Embedded resource '{name}' was not found in assembly '{assembly.GetName().Name}'. Available: [{available}]");
        }

        return stream;
    }

    /// <summary>
    /// Reads the manifest resource <paramref name="name"/> as UTF-8 text.
    /// </summary>
    public static string ReadText(Assembly assembly, string name)
    {
        using var stream = Open(assembly, name);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
