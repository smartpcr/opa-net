// -----------------------------------------------------------------------
// <copyright file="CliDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Globalization;
using System.Text.Json;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>cli.run</c> over <c>CliApp.Run(args, CliRunContext)</c> (architecture 2.6): a <c>StringConsole</c>, a
/// <c>PhysicalFileSystemView</c> of the case's workspace (or <c>cwd</c> below it) or, in a case without a workspace,
/// an <c>InMemoryFileSystemView</c>, the injected <c>env</c> (never the process environment), <c>stdin</c>, the
/// <c>services</c> seams and <c>customBuiltins</c>. A non-zero exit code is capture data, not a failed step.
/// </summary>
public sealed class CliDriver : AcceptanceDriver
{
    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="CliDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services; <c>cli.run</c> builds its own from <c>services</c>.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public CliDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Runs <c>cli.run</c>.</summary>
    /// <param name="step">The step.</param>
    /// <param name="memoryFiles">
    /// The files of the <c>InMemoryFileSystemView</c> a case without a workspace runs over; none when
    /// <see langword="null"/>. Ignored when the case has a workspace.
    /// </param>
    /// <returns>The capture: <c>exitCode, stdout, stderr, json</c>.</returns>
    public OrderedMap Run(StepReader step, IReadOnlyDictionary<string, string>? memoryFiles = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        var args = ReadArgs(step);
        var environment = ReadEnvironment(step);
        var testBuiltins = step.TestBuiltins("customBuiltins");
        var seams = ServiceSeams.From(
            ServicesSpec.Parse(step.Map("services"), $"{step.Action}.services"),
            stub => HttpStubDriver.ClientHandler(this.Case, stub));
        var directory = this.WorkingDirectory(step);

        using var probe = testBuiltins.Count > 0 ? new TestBuiltinProbe(testBuiltins.Select(b => b.Name)) : null;
        var outcome = this.product.RunCli(new CliSpec(
            args,
            directory,
            directory is null ? memoryFiles?.ToList() : null,
            step.Text("stdin"),
            environment,
            seams,
            testBuiltins,
            probe,
            step.Request.Cancellation));
        if (step.Request.Cancellation.IsCancellationRequested)
        {
            throw HandlerErrors.TimedOut(step.Request, $"opanet {string.Join(' ', args)}");
        }

        return CaptureBuilder.For(step.Action)
            .Set("exitCode", (long)outcome.ExitCode)
            .Set("stdout", outcome.Stdout)
            .Set("stderr", outcome.Stderr)
            .Set("json", ParseJson(outcome.Stdout))
            .Set("stderrJson", ParseJson(outcome.Stderr))
            .Build();
    }

    // A command line is text: a scalar a '${row.x}' substitution typed (1, true) is passed as it is written.
    internal static List<string> ReadArgs(StepReader step)
    {
        var list = step.List("args") ?? throw step.Fail("parameter 'args' is required");
        var args = new List<string>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            args.Add(list[i] switch
            {
                string text => text,
                bool flag => flag ? "true" : "false",
                long or int or double => Convert.ToString(list[i], CultureInfo.InvariantCulture)!,
                var other => throw step.Fail($"parameter 'args[{i}]' is {other?.GetType().Name ?? "null"}, expected a string or number"),
            });
        }

        return args;
    }

    internal static Dictionary<string, string> ReadEnvironment(StepReader step)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        if (step.Map("env") is { } env)
        {
            foreach (var name in env.Keys)
            {
                environment[name] = env.Value(name) as string
                    ?? throw step.Fail($"parameter 'env.{name}' must be a string; quote numbers and booleans");
            }
        }

        return environment;
    }

    // stdout parsed when it is one JSON document; anything else (pretty output, nothing) is null.
    private static object? ParseJson(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        try
        {
            return JsonText.Read(stdout);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The workspace, or cwd below it; null runs over an in-memory view (a case without a workspace).
    internal string? WorkingDirectory(StepReader step)
    {
        var cwd = step.Text("cwd");
        if (cwd is null)
        {
            return this.Case.Workspace;
        }

        var full = this.ResolvePath(step, "cwd", cwd);
        return Directory.Exists(full) ? full : throw step.Fail($"parameter 'cwd': {full} is not a folder");
    }
}
