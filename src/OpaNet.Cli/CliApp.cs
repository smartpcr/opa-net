// -----------------------------------------------------------------------
// <copyright file="CliApp.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using System.Collections;
using System.Collections.Frozen;
using System.Text.Json;
using CommandLine;
using OpaNet.Rego.Bundles;

/// <summary>The process exit codes of <c>opanet</c> (architecture.md 2.9).</summary>
public static class ExitCodes
{
    /// <summary>Success.</summary>
    public const int Ok = 0;

    /// <summary>A policy, compile or evaluation error, or a <c>--fail</c> / <c>--fail-defined</c> condition.</summary>
    public const int Error = 1;

    /// <summary>A usage or configuration error (unknown flag, <c>opanet_invalid_rego_version</c>, <c>opanet_missing_builtins</c>).</summary>
    public const int Usage = 2;

    /// <summary>
    /// The run was cancelled through <see cref="CliRunContext.Cancellation"/> (128 + SIGINT, as a shell reports an
    /// interrupted command). Standard error says so; output written before the cancellation is kept, and
    /// <c>build</c> writes no archive.
    /// </summary>
    public const int Cancelled = 130;
}

/// <summary>
/// The <c>opanet</c> command line: <c>eval</c>, <c>fmt</c>, <c>check</c>, <c>parse</c> and <c>build</c>
/// (architecture.md 4.3). All I/O goes through <see cref="CliRunContext"/> (console, files, environment, clock), so
/// <see cref="Run(string[], CliRunContext)"/> is the whole program and runs equally in memory and against real files.
/// </summary>
public static class CliApp
{
    /// <summary>The standard error line of a run that exits with <see cref="ExitCodes.Cancelled"/>.</summary>
    internal const string CancelledMessage = "error: cancelled";

    /// <summary>Runs one command with the process environment.</summary>
    /// <param name="args">The command line, without the program name.</param>
    /// <param name="console">Receives standard output and error.</param>
    /// <param name="files">The file system every path resolves against.</param>
    /// <returns>The exit code (<see cref="ExitCodes"/>).</returns>
    public static int Run(string[] args, IConsole console, IFileSystemView files)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(console);
        ArgumentNullException.ThrowIfNull(files);
        return Run(args, new CliRunContext(console, files) { Environment = ProcessEnvironment() });
    }

    /// <summary>Runs one command; it reads only what <paramref name="context"/> carries (AD-10).</summary>
    /// <param name="args">The command line, without the program name.</param>
    /// <param name="context">The console, files, environment, builtin services, clock and cancellation of the run.</param>
    /// <returns>The exit code (<see cref="ExitCodes"/>).</returns>
    public static int Run(string[] args, CliRunContext context)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(context);
        var console = context.Console;

        using var parser = new Parser(settings =>
        {
            settings.HelpWriter = console.Error;
            settings.AllowMultiInstance = true;
            settings.AutoVersion = false;
        });

        var (rest, repeated, splitError) = SplitRepeatable(args);
        if (splitError is not null)
        {
            console.Error.WriteLine(splitError);
            return ExitCodes.Usage;
        }

        var parsed = parser.ParseArguments<EvalVerb, FmtVerb, CheckVerb, ParseVerb, BuildVerb>(rest);
        return parsed.MapResult(
            (EvalVerb v) => Execute(context, () =>
            {
                (v.Data, v.Bundles) = (repeated["data"], repeated["bundle"]);
                return new Commands(context).Eval(v);
            }),
            (FmtVerb v) => Execute(context, () => new Commands(context).Fmt(v)),
            (CheckVerb v) => Execute(context, () => new Commands(context).Check(v)),
            (ParseVerb v) => Execute(context, () => new Commands(context).Parse(v)),
            (BuildVerb v) => Execute(context, () =>
            {
                v.Bundles = repeated["bundle"];
                return new Commands(context).Build(v);
            }),
            errors => errors.All(e => e.Tag is ErrorType.HelpRequestedError or ErrorType.HelpVerbRequestedError)
                ? ExitCodes.Ok
                : ExitCodes.Usage);
    }

    /// <summary>
    /// Snapshots the process environment: the only process-environment read of <c>opanet</c>, made by the
    /// three-argument <see cref="Run(string[], IConsole, IFileSystemView)"/> and never by
    /// <see cref="Run(string[], CliRunContext)"/>.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> ProcessEnvironment()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var snapshot = new Dictionary<string, string>(comparer);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry is { Key: string name, Value: string value })
            {
                snapshot[name] = value;
            }
        }

        return snapshot.ToFrozenDictionary(comparer);
    }

    // CommandLineParser 2.9.1 binds only one instance of a sequence option limited to one value per flag, so the
    // repeatable -d/--data and -b/--bundle flags of eval and build are collected here, in command-line order, in
    // every form pflag accepts: `-d x`, `-dx`, `-d=x`, `--data x` and `--data=x`. A flag without a value (end of the
    // arguments, or followed by another flag) is a usage error.
    private static (string[] Remaining, ILookup<string, string> Repeated, string? Error) SplitRepeatable(string[] args)
    {
        // Only the flags the verb declares are collected; any other flag (e.g. build --data) reaches the parser and is
        // rejected as unknown.
        var names = new Dictionary<string, string>(StringComparer.Ordinal) { ["-b"] = "bundle", ["--bundle"] = "bundle" };
        if (args.Length > 0 && args[0] == "eval")
        {
            names["-d"] = names["--data"] = "data";
        }

        var rest = new List<string>();
        var repeated = new List<(string Name, string Value)>();
        var applies = args.Length > 0 && args[0] is "eval" or "build";
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!applies || arg == "--")
            {
                rest.AddRange(args[i..]);
                break;
            }

            var eq = arg.IndexOf('=', StringComparison.Ordinal);
            if (arg.StartsWith("--", StringComparison.Ordinal) && eq > 0 && names.TryGetValue(arg[..eq], out var inline))
            {
                repeated.Add((inline, arg[(eq + 1)..]));
            }
            else if (names.TryGetValue(arg, out var name))
            {
                if (i + 1 >= args.Length || (args[i + 1].StartsWith('-') && args[i + 1] != "-"))
                {
                    return ([], EmptyLookup(), $"flag needs an argument: {arg}");
                }

                repeated.Add((name, args[++i]));
            }
            else if (arg.Length > 2 && !arg.StartsWith("--", StringComparison.Ordinal) && names.TryGetValue(arg[..2], out var compact))
            {
                repeated.Add((compact, arg[2] == '=' ? arg[3..] : arg[2..]));
            }
            else
            {
                rest.Add(arg);
            }
        }

        if (repeated.FirstOrDefault(r => r.Value.Length == 0) is { Name: not null } empty)
        {
            return ([], EmptyLookup(), $"flag needs an argument: --{empty.Name}");
        }

        return ([.. rest], repeated.ToLookup(r => r.Name, r => r.Value, StringComparer.Ordinal), null);
    }

    private static ILookup<string, string> EmptyLookup() => Array.Empty<string>().ToLookup(s => s, StringComparer.Ordinal);

    private static int Execute(CliRunContext context, Func<int> command)
    {
        var console = context.Console;
        try
        {
            context.Cancellation.ThrowIfCancellationRequested();
            return command();
        }
        catch (OperationCanceledException) when (context.Cancellation.IsCancellationRequested)
        {
            console.Error.WriteLine(CancelledMessage);
            return ExitCodes.Cancelled;
        }
        catch (CliUsageException ex)
        {
            console.Error.WriteLine(ex.Message);
            return ExitCodes.Usage;
        }
        catch (RegoConfigurationException ex)
        {
            console.Error.WriteLine($"{ex.Code}: {ex.Message}");
            return ExitCodes.Usage;
        }
        catch (RegoCompileException ex)
        {
            console.Error.WriteLine(OutputWriter.ErrorText(ex.Errors, ex.Errors.All(e => e.Code == DiagnosticCodes.ParseError)));
            return ExitCodes.Error;
        }
        catch (RegoBundleException ex)
        {
            console.Error.WriteLine($"error: {ex.Code}: {ex.Message}");
            return ExitCodes.Error;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or ArgumentException)
        {
            console.Error.WriteLine("error: " + ex.Message);
            return ExitCodes.Error;
        }
    }
}

/// <summary>A usage or configuration error: exit code 2, the message is printed to standard error.</summary>
internal sealed class CliUsageException(string message) : Exception(message)
{
    public const string InvalidRegoVersionCode = "opanet_invalid_rego_version";
}
