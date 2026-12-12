// -----------------------------------------------------------------------
// <copyright file="ExpectedCommand.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Cli.Ledger;

using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// The top-level <c>expected</c> verb of the acceptance CLI (Stage 6.7): writes the <c>acceptance-expected.json</c> of a
/// selection from the committed suites and a built <c>OpaNet.Acceptance.MsTest.dll</c>, stamped with
/// <see cref="HeadSha.FromProcess"/> (D-12). It produces the manifest of the <c>ci-only</c> and <c>off-gate</c>
/// selections, whose runs never execute <c>AcceptanceGuardTests</c>; <c>scripts/run-acceptance-selection.ps1</c> calls it.
/// </summary>
public static class ExpectedCommand
{
    /// <summary>Exit code of a successful run.</summary>
    public const int Success = 0;

    /// <summary>Exit code when the manifest cannot be built: unreadable inputs, a head commit that cannot be resolved, or suites and generated methods that disagree.</summary>
    public const int Failure = 1;

    /// <summary>Exit code of a usage error.</summary>
    public const int Usage = 2;

    private const string UsageText = """
        usage: suiterun expected --selection <gate|ci-only|off-gate> --assembly <OpaNet.Acceptance.MsTest.dll> --out <file> [--repo <dir>]
          writes acceptance-expected.json (schema opanet-acceptance-expected/v1) of the selection: the ledger cases of
          <repo>/tests/bdd/suites/*.yml carrying 'active' and the selection tag, their expanded rows, and the generated
          test methods of the assembly carrying the same two categories; headSha is the D-12 head commit
          (pull_request.head.sha on a pull_request run, else GITHUB_SHA, else git rev-parse HEAD)
        options:
          --repo <dir>     repository root (default: found from the current directory)
        """;

    /// <summary>Runs the verb with the head commit of this process (<see cref="HeadSha.FromProcess"/>).</summary>
    /// <param name="args">The arguments after <c>expected</c>.</param>
    /// <param name="output">Standard output.</param>
    /// <param name="error">Standard error.</param>
    /// <returns>The process exit code.</returns>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error) =>
        Run(args, output, error, HeadSha.FromProcess);

    /// <summary>Runs the verb with an explicit head-commit source.</summary>
    /// <param name="args">The arguments after <c>expected</c>.</param>
    /// <param name="output">Standard output.</param>
    /// <param name="error">Standard error.</param>
    /// <param name="headSha">Resolves the commit to stamp; may throw <see cref="InvalidOperationException"/>.</param>
    /// <returns>The process exit code.</returns>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error, Func<string?> headSha)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(headSha);
        if (args.Count > 0 && args[0] is "-h" or "--help" or "help")
        {
            output.WriteLine(UsageText);
            return Success;
        }

        string? selection = null, assembly = null, outPath = null, repo = null;
        try
        {
            for (var i = 0; i < args.Count; i++)
            {
                switch (args[i])
                {
                    case "--selection":
                        selection = Value(args, ref i);
                        break;
                    case "--assembly":
                        assembly = Value(args, ref i);
                        break;
                    case "--out":
                        outPath = Value(args, ref i);
                        break;
                    case "--repo":
                        repo = Value(args, ref i);
                        break;
                    default:
                        throw new ArgumentException($"unknown argument '{args[i]}'");
                }
            }

            if (selection is null || assembly is null || outPath is null)
            {
                throw new ArgumentException("--selection, --assembly and --out are required");
            }

            if (!AcceptanceExpected.Selections.Contains(selection, StringComparer.Ordinal))
            {
                throw new ArgumentException($"--selection must be one of {string.Join(", ", AcceptanceExpected.Selections)}, not '{selection}'");
            }
        }
        catch (ArgumentException exception)
        {
            error.WriteLine($"expected: {exception.Message}");
            error.WriteLine(UsageText);
            return Usage;
        }

        try
        {
            var root = repo is not null ? Path.GetFullPath(repo) : AcceptanceRun.FindRepositoryRoot(Directory.GetCurrentDirectory());
            var suitesDirectory = Path.Combine(root, "tests", "bdd", "suites");
            if (!Directory.Exists(suitesDirectory))
            {
                throw new IOException($"the suites directory '{suitesDirectory}' does not exist");
            }

            var suites = Directory.GetFiles(suitesDirectory, "*.yml")
                .Order(StringComparer.Ordinal)
                .Select(path => (Path.GetFileNameWithoutExtension(path), File.ReadAllText(path)))
                .ToArray();
            var methods = ReflectAssembly(Path.GetFullPath(assembly));
            var expected = AcceptanceExpected.Build(selection, suites, methods, headSha());
            if (expected.Mismatches.Count > 0)
            {
                foreach (var mismatch in expected.Mismatches)
                {
                    error.WriteLine($"expected: {mismatch}");
                }

                error.WriteLine($"expected: {expected.Mismatches.Count} mismatch(es) between the suites and {Path.GetFileName(assembly)}; nothing written");
                return Failure;
            }

            var target = Path.GetFullPath(outPath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, expected.ToJson(), new UTF8Encoding(false));
            output.WriteLine(
                $"expected {selection}: {expected.LedgerCases} ledger case(s), {expected.ExpectedCaseRows.Count} row(s), " +
                $"{expected.ExpectedTrxTests.Count} test(s), headSha {expected.HeadSha ?? "(none)"} -> {target}");
            return Success;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or FormatException
            or UnauthorizedAccessException or BadImageFormatException or ReflectionTypeLoadException)
        {
            error.WriteLine($"expected: {exception.Message}");
            if (exception is ReflectionTypeLoadException load)
            {
                foreach (var loader in load.LoaderExceptions.OfType<Exception>().Select(e => e.Message).Distinct(StringComparer.Ordinal))
                {
                    error.WriteLine($"expected:   {loader}");
                }
            }

            return Failure;
        }
    }

    // The generated assembly loads into its own context, resolved from its .deps.json or its folder, so the reflection
    // reads it as built (its MSTest and harness references) without binding to this process's copies.
    private static IReadOnlyList<GeneratedTestMethod> ReflectAssembly(string path)
    {
        if (!File.Exists(path))
        {
            throw new IOException($"the assembly '{path}' does not exist; build OpaNet.Acceptance.MsTest first");
        }

        var context = new GeneratedAssemblyContext(path);
        return AcceptanceExpected.Reflect(context.LoadFromAssemblyPath(path));
    }

    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count)
        {
            throw new ArgumentException($"option '{args[i]}' needs a value");
        }

        return args[++i];
    }

    private sealed class GeneratedAssemblyContext(string path) : AssemblyLoadContext($"expected:{Path.GetFileName(path)}")
    {
        private readonly AssemblyDependencyResolver resolver = new(path);
        private readonly string directory = Path.GetDirectoryName(path)!;

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var resolved = this.resolver.ResolveAssemblyToPath(assemblyName);
            if (resolved is null && assemblyName.Name is { } name)
            {
                var local = Path.Combine(this.directory, name + ".dll");
                resolved = File.Exists(local) ? local : null;
            }

            // Framework assemblies are not in the folder and come from the default context.
            return resolved is null ? null : this.LoadFromAssemblyPath(resolved);
        }
    }
}
