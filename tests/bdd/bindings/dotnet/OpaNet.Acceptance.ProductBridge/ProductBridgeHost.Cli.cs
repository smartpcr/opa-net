// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Cli.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using OpaNet.Acceptance.Product;
using OpaNet.Rego.Cli;

/// <summary><c>cli.run</c> over <see cref="CliApp.Run(string[], CliRunContext)"/>.</summary>
public sealed partial class ProductBridgeHost
{
    /// <inheritdoc/>
    public CliOutcome RunCli(CliSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var console = new StringConsole();
        IFileSystemView files = spec.WorkingDirectory is { } directory
            ? new PhysicalFileSystemView(directory)
            : new InMemoryFileSystemView(spec.MemoryFiles);
        var testBuiltins = spec.TestBuiltins ?? [];
        Action<OpaNet.Rego.Runtime.IBuiltinRegistryBuilder>? configure = null;
        if (testBuiltins.Count > 0)
        {
            var probe = spec.Probe ?? throw new ArgumentException("a run with test builtins needs a probe", nameof(spec));
            configure = TestBuiltins.Register(testBuiltins, probe);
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

        var exitCode = CliApp.Run([.. spec.Args], context);
        return new CliOutcome(exitCode, console.StdOut, console.StdErr);
    }
}
