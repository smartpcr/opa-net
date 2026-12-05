// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Tools.ProtocolGen;

using System.Text;

/// <summary>
/// <c>dotnet run --project tools/ProtocolGen [-- [--check] [--out &lt;path&gt;]]</c>: writes (or with <c>--check</c>
/// verifies) <see cref="ProtocolGenerator.RelativeOutputPath"/> under the repository root.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var check = args.Contains("--check", StringComparer.Ordinal);
        var outIndex = Array.IndexOf(args, "--out");
        string path;
        if (outIndex >= 0)
        {
            if (outIndex + 1 >= args.Length)
            {
                Console.Error.WriteLine("usage: ProtocolGen [--check] [--out <path>]");
                return 2;
            }

            path = Path.GetFullPath(args[outIndex + 1]);
        }
        else if (FindRepositoryRoot() is { } root)
        {
            path = Path.Combine(root, ProtocolGenerator.RelativeOutputPath.Replace('/', Path.DirectorySeparatorChar));
        }
        else
        {
            Console.Error.WriteLine("ProtocolGen: OpaNet.sln not found above the current directory; pass --out <path>.");
            return 2;
        }

        var generated = ProtocolGenerator.Generate();
        if (check)
        {
            var current = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal) : null;
            if (!string.Equals(current, generated, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"ProtocolGen: {path} is out of date; run `dotnet run --project tools/ProtocolGen`.");
                return 1;
            }

            Console.WriteLine($"ProtocolGen: {path} is current.");
            return 0;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, generated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"ProtocolGen: wrote {path}.");
        return 0;
    }

    private static string? FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(Directory.GetCurrentDirectory()); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "OpaNet.sln")))
            {
                return directory.FullName;
            }
        }

        return null;
    }
}
