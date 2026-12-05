// -----------------------------------------------------------------------
// <copyright file="CliApp.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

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
}

/// <summary>
/// The <c>opanet</c> command line: <c>eval</c>, <c>fmt</c>, <c>check</c>, <c>parse</c> and <c>build</c>
/// (architecture.md 4.3). All I/O goes through <see cref="IConsole"/> and <see cref="IFileSystemView"/>, so
/// <see cref="Run"/> is the whole program and runs equally in memory and against real files.
/// </summary>
public static class CliApp
{
    /// <summary>Runs one command.</summary>
    /// <param name="args">The command line, without the program name.</param>
    /// <param name="console">Receives standard output and error.</param>
    /// <param name="files">The file system every path resolves against.</param>
    /// <returns>The exit code (<see cref="ExitCodes"/>).</returns>
    public static int Run(string[] args, IConsole console, IFileSystemView files)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(console);
        ArgumentNullException.ThrowIfNull(files);

        using var parser = new Parser(settings =>
        {
            settings.HelpWriter = console.Error;
            settings.AllowMultiInstance = true;
            settings.AutoVersion = false;
        });

        var (rest, repeated) = SplitRepeatable(args);
        var parsed = parser.ParseArguments<EvalVerb, FmtVerb, CheckVerb, ParseVerb, BuildVerb>(rest);
        return parsed.MapResult(
            (EvalVerb v) => Execute(console, () =>
            {
                (v.Data, v.Bundles) = (repeated["data"], repeated["bundle"]);
                return new Commands(console, files).Eval(v);
            }),
            (FmtVerb v) => Execute(console, () => new Commands(console, files).Fmt(v)),
            (CheckVerb v) => Execute(console, () => new Commands(console, files).Check(v)),
            (ParseVerb v) => Execute(console, () => new Commands(console, files).Parse(v)),
            (BuildVerb v) => Execute(console, () =>
            {
                v.Bundles = repeated["bundle"];
                return new Commands(console, files).Build(v);
            }),
            errors => errors.All(e => e.Tag is ErrorType.HelpRequestedError or ErrorType.HelpVerbRequestedError)
                ? ExitCodes.Ok
                : ExitCodes.Usage);
    }

    // CommandLineParser 2.9.1 binds only one instance of a sequence option limited to one value per flag, so the
    // repeatable -d/--data and -b/--bundle flags of eval and build are collected here, in command-line order.
    private static (string[] Remaining, ILookup<string, string> Repeated) SplitRepeatable(string[] args)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["-d"] = "data", ["--data"] = "data", ["-b"] = "bundle", ["--bundle"] = "bundle",
        };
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
            else if (names.TryGetValue(arg, out var name) && i + 1 < args.Length)
            {
                repeated.Add((name, args[++i]));
            }
            else
            {
                rest.Add(arg);
            }
        }

        return ([.. rest], repeated.ToLookup(r => r.Name, r => r.Value, StringComparer.Ordinal));
    }

    private static int Execute(IConsole console, Func<int> command)
    {
        try
        {
            return command();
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or RegoBundleException or ArgumentException)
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
