// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Cli.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Text;
using System.Text.Json;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.Rego.Cli;

/// <summary><c>cli.run</c> over <see cref="CliApp.Run(string[], CliRunContext)"/>.</summary>
public sealed partial class ProductBridgeHost
{
    // The capabilities file DeclareTestBuiltins passes to --capabilities; only CapabilitiesOverlay serves it.
    private const string TestBuiltinCapabilitiesPath = ".opanet-acceptance.test-builtins.capabilities.json";

    // The verbs that build an engine and take --capabilities.
    private static readonly string[] CapabilitiesVerbs = ["eval", "check"];

    /// <inheritdoc/>
    public CliOutcome RunCli(CliSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var shared = spec.Console;
        var owned = shared is null ? new StringConsole() : null;
        IConsole console = shared is null ? owned! : new SynchronizedConsoleAdapter(shared);
        IFileSystemView files = spec.WorkingDirectory is { } directory
            ? new PhysicalFileSystemView(directory)
            : new InMemoryFileSystemView(spec.MemoryFiles);
        var args = spec.Args.ToArray();
        var testBuiltins = spec.TestBuiltins ?? [];
        Action<OpaNet.Rego.Runtime.IBuiltinRegistryBuilder>? configure = null;
        if (testBuiltins.Count > 0)
        {
            var probe = spec.Probe ?? throw new ArgumentException("a run with test builtins needs a probe", nameof(spec));
            configure = TestBuiltins.Register(testBuiltins, probe);
            if (DeclareTestBuiltins(args, files, testBuiltins) is { } declared)
            {
                (args, files) = declared;
            }
        }

        using var stdin = spec.Stdin is null ? null : new StringReader(spec.Stdin);
        var context = new CliRunContext(console, files)
        {
            Stdin = stdin,
            Environment = new Dictionary<string, string>(spec.Environment, StringComparer.Ordinal),
            Services = SeamsAdapter.ToBuiltinServices(spec.Seams),
            ConfigureBuiltins = configure,

            // The case's FakeTimeProvider, never TimeProvider.System (HC-8).
            TimeProvider = spec.Seams.TimeProvider,
            Cancellation = spec.Cancellation,
        };

        var exitCode = CliApp.Run(args, context);
        return owned is not null
            ? new CliOutcome(exitCode, owned.StdOut, owned.StdErr)
            : new CliOutcome(exitCode, shared!.Stdout, shared.Stderr);
    }

    /// <summary>
    /// Declares the test builtins to the CLI (D-17 (b)): the product reads a builtin's signature from the capabilities
    /// profile only, and <c>opanet</c> takes a profile only through <c>--capabilities</c>. So an <c>eval</c> or
    /// <c>check</c> gets <c>--capabilities</c> naming a file the returned view serves, holding the requested profile
    /// (the supported builtins by default, else the given version or file) with each test builtin declared as
    /// <c>engine.build</c> declares it. A <c>--capabilities</c> value the product would reject is left for it to report.
    /// </summary>
    /// <returns>The rewritten command line and view, or <see langword="null"/> to run the command as given.</returns>
    private static (string[] Args, IFileSystemView Files)? DeclareTestBuiltins(string[] args, IFileSystemView files, IReadOnlyList<TestBuiltinSpec> specs)
    {
        if (args.Length == 0 || !CapabilitiesVerbs.Contains(args[0], StringComparer.Ordinal))
        {
            return null;
        }

        var end = Array.IndexOf(args, "--");
        end = end < 0 ? args.Length : end;
        int? valueIndex = null;
        string? requested = null;
        for (var i = 1; i < end; i++)
        {
            if (args[i] == "--capabilities" && i + 1 < end)
            {
                (valueIndex, requested) = (i + 1, args[i + 1]);
            }
            else if (args[i].StartsWith("--capabilities=", StringComparison.Ordinal))
            {
                (valueIndex, requested) = (i, args[i]["--capabilities=".Length..]);
            }
        }

        // As Commands.LoadCapabilities: an existing file, else a value that trims to 1.23.0; anything else is the
        // product's usage error. Only an absent flag means the supported profile.
        string? profile;
        if (requested is null)
        {
            profile = null;
        }
        else if (files.FileExists(requested))
        {
            profile = Encoding.UTF8.GetString(files.ReadAllBytes(requested));
        }
        else if (requested.TrimStart('v') == "1.23.0")
        {
            profile = "v1.23.0";
        }
        else
        {
            return null;
        }

        byte[] json;
        try
        {
            json = TestBuiltins.DeclareJson(profile, ResolveCapabilities(profile), specs);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return null;
        }

        string[] rewritten;
        if (valueIndex is { } index)
        {
            rewritten = [.. args];
            rewritten[index] = args[index].StartsWith("--capabilities=", StringComparison.Ordinal)
                ? "--capabilities=" + TestBuiltinCapabilitiesPath
                : TestBuiltinCapabilitiesPath;
        }
        else
        {
            rewritten = [args[0], "--capabilities", TestBuiltinCapabilitiesPath, .. args[1..]];
        }

        return (rewritten, new CapabilitiesOverlay(files, json));
    }

    /// <summary>The product's <see cref="IConsole"/> over the harness's thread-safe console (<c>cli.start</c>).</summary>
    private sealed class SynchronizedConsoleAdapter(SynchronizedConsole console) : IConsole
    {
        public TextWriter Out => console.Out;

        public TextWriter Error => console.Error;
    }

    /// <summary>A file view that also serves the declared capabilities file; every other path goes to the case's view.</summary>
    private sealed class CapabilitiesOverlay(IFileSystemView inner, byte[] capabilities) : IFileSystemView
    {
        public bool FileExists(string path) => path == TestBuiltinCapabilitiesPath || inner.FileExists(path);

        public bool DirectoryExists(string path) => inner.DirectoryExists(path);

        public byte[] ReadAllBytes(string path) => path == TestBuiltinCapabilitiesPath ? [.. capabilities] : inner.ReadAllBytes(path);

        public void WriteAllBytes(string path, byte[] content) => inner.WriteAllBytes(path, content);

        public IReadOnlyList<string> EnumerateFiles(string directory) => inner.EnumerateFiles(directory);
    }
}
