// -----------------------------------------------------------------------
// <copyright file="LedgerCommand.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Ledger;

using System.Text;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// The <c>ledger</c> verb of the acceptance CLI (architecture 2.9, AD-6): <c>apply</c>, <c>check</c> and
/// <c>report</c> over <c>tests/bdd/suites/*.yml</c> and <c>tests/bdd/stages.yaml</c>.
/// </summary>
public static class LedgerCommand
{
    /// <summary>Exit code of a successful run.</summary>
    public const int Success = 0;

    /// <summary>Exit code when the ledger is inconsistent or the preflight found violations.</summary>
    public const int Violations = 1;

    /// <summary>Exit code of a usage error.</summary>
    public const int Usage = 2;

    private const string UsageText = """
        usage: suiterun ledger <apply|check|report> [options]
          apply [<suite.yml>...] [--dry-run]   add 'pending' to every case and the derived stage tag to every Cover/Merge
                                               case of the given suites (default: all), then refill 'owes' in stages.yaml
          check                                check tag sets, stage tags, 'active' switches and 'owes' (exit 1 on error)
          report [--stage <id> [--assume-closed]]
                                               print the per-suite / per-stage table; with --stage, the HC-26 preflight
                                               of that stage's cases (exit 1 on violations)
        options:
          --repo <dir>     repository root (default: found from the current directory)
          --suites <dir>   suites directory (default: <repo>/tests/bdd/suites)
          --stages <file>  stage ledger (default: <repo>/tests/bdd/stages.yaml)
        """;

    /// <summary>Runs the verb.</summary>
    /// <param name="args">The arguments after <c>ledger</c>.</param>
    /// <param name="output">Standard output.</param>
    /// <param name="error">Standard error.</param>
    /// <returns>The process exit code.</returns>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error) =>
        Run(args, output, error, OpaNetActions.Implemented);

    /// <summary>Runs the verb against an explicit implemented-action set.</summary>
    /// <param name="args">The arguments after <c>ledger</c>.</param>
    /// <param name="output">Standard output.</param>
    /// <param name="error">Standard error.</param>
    /// <param name="implemented">The implemented actions the preflight checks against.</param>
    /// <returns>The process exit code.</returns>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error, IReadOnlySet<string> implemented)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(implemented);
        if (args.Count == 0 || args[0] is "-h" or "--help" or "help")
        {
            (args.Count == 0 ? error : output).WriteLine(UsageText);
            return args.Count == 0 ? Usage : Success;
        }

        Options options;
        try
        {
            options = Options.Parse(args.Skip(1).ToArray());
        }
        catch (ArgumentException exception)
        {
            error.WriteLine($"ledger: {exception.Message}");
            error.WriteLine(UsageText);
            return Usage;
        }
        catch (InvalidOperationException exception)
        {
            error.WriteLine($"ledger: {exception.Message}");
            return Usage;
        }

        try
        {
            return args[0] switch
            {
                "apply" => Apply(options, output, error),
                "check" => Check(options, output, error),
                "report" => Report(options, output, error, implemented),
                _ => UnknownVerb(args[0], error),
            };
        }
        catch (Exception exception) when (exception is FormatException or IOException or InvalidOperationException)
        {
            error.WriteLine($"ledger {args[0]}: {exception.Message}");
            return Violations;
        }
    }

    private static int UnknownVerb(string verb, TextWriter error)
    {
        error.WriteLine($"ledger: unknown verb '{verb}'");
        error.WriteLine(UsageText);
        return Usage;
    }

    private static int Apply(Options options, TextWriter output, TextWriter error)
    {
        if (options.Stage is not null || options.AssumeClosed)
        {
            throw new InvalidOperationException("--stage and --assume-closed apply to 'report' only");
        }

        var ledger = StageLedger.Load(options.StagesPath);
        var targets = options.Files.Count > 0
            ? options.Files.Select(Path.GetFullPath).ToArray()
            : SuiteFiles(options.SuitesDirectory);
        var errors = new List<string>();
        var rewritten = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in targets)
        {
            var suite = LedgerSuite.Load(path);
            var text = LedgerRules.Rewrite(suite, ledger, errors);
            if (!string.Equals(text, suite.Text, StringComparison.Ordinal))
            {
                rewritten[path] = text;
            }
        }

        if (errors.Count > 0)
        {
            errors.ForEach(error.WriteLine);
            error.WriteLine($"ledger apply: {errors.Count} error(s); nothing written");
            return Violations;
        }

        var all = SuiteFiles(options.SuitesDirectory)
            .Select(p => rewritten.TryGetValue(Path.GetFullPath(p), out var text)
                ? LedgerSuite.Parse(Path.GetFileNameWithoutExtension(p), text)
                : LedgerSuite.Load(p))
            .ToArray();
        var stagesText = ledger.WithOwes(LedgerReport.StageCounts(all));
        foreach (var (path, text) in rewritten)
        {
            output.WriteLine($"{(options.DryRun ? "would rewrite" : "rewrote")} {Path.GetFileName(path)}");
            if (!options.DryRun)
            {
                WriteText(path, text);
            }
        }

        if (!string.Equals(stagesText, ledger.Text, StringComparison.Ordinal))
        {
            output.WriteLine($"{(options.DryRun ? "would update" : "updated")} owes in {Path.GetFileName(options.StagesPath)}");
            if (!options.DryRun)
            {
                WriteText(options.StagesPath, stagesText);
            }
        }

        output.WriteLine($"ledger apply: {rewritten.Count} suite(s) changed of {targets.Length}");
        return Success;
    }

    private static int Check(Options options, TextWriter output, TextWriter error)
    {
        var ledger = StageLedger.Load(options.StagesPath);
        var suites = SuiteFiles(options.SuitesDirectory).Select(LedgerSuite.Load).ToArray();
        var errors = LedgerReport.Check(suites, ledger);
        foreach (var message in errors)
        {
            error.WriteLine(message);
        }

        output.WriteLine($"ledger check: {suites.Sum(s => s.Cases.Count)} case(s) in {suites.Length} suite(s), {errors.Count} error(s)");
        return errors.Count == 0 ? Success : Violations;
    }

    private static int Report(Options options, TextWriter output, TextWriter error, IReadOnlySet<string> implemented)
    {
        if (options.AssumeClosed && options.Stage is null)
        {
            throw new InvalidOperationException("--assume-closed needs --stage <id>");
        }

        var ledger = StageLedger.Load(options.StagesPath);
        var suites = SuiteFiles(options.SuitesDirectory).Select(LedgerSuite.Load).ToArray();
        if (options.Stage is null)
        {
            LedgerReport.WriteTable(suites, ledger, output);
            return Success;
        }

        if (ledger.Find(options.Stage) is null)
        {
            throw new InvalidOperationException($"stage '{options.Stage}' has no entry in stages.yaml");
        }

        var violations = LedgerReport.Preflight(suites, ledger, options.Stage, options.AssumeClosed, implemented);
        var cases = suites.SelectMany(s => s.Cases).Count(c => c.Tags.Stages.Contains(options.Stage, StringComparer.Ordinal));
        output.WriteLine($"HC-26 preflight of {options.Stage} ({cases} case(s)){(options.AssumeClosed ? ", assuming it alone is closed" : string.Empty)}:");
        foreach (var violation in violations)
        {
            output.WriteLine($"  {violation}");
        }

        output.WriteLine(violations.Count == 0 ? "  no violations" : $"  {violations.Count} violation(s)");
        return violations.Count == 0 ? Success : Violations;
    }

    private static string[] SuiteFiles(string directory) =>
        Directory.GetFiles(directory, "*.yml").Order(StringComparer.Ordinal).ToArray();

    private static void WriteText(string path, string text)
    {
        // Keep a byte-order mark only when the file had one, so a rewrite changes nothing but the tags.
        var bom = File.ReadAllBytes(path) is [0xEF, 0xBB, 0xBF, ..];
        File.WriteAllText(path, text, new UTF8Encoding(bom));
    }

    private sealed record Options(
        string SuitesDirectory,
        string StagesPath,
        IReadOnlyList<string> Files,
        string? Stage,
        bool AssumeClosed,
        bool DryRun)
    {
        public static Options Parse(IReadOnlyList<string> args)
        {
            string? repo = null, suites = null, stages = null, stage = null;
            bool assumeClosed = false, dryRun = false;
            var files = new List<string>();
            for (var i = 0; i < args.Count; i++)
            {
                switch (args[i])
                {
                    case "--repo":
                        repo = Value(args, ref i);
                        break;
                    case "--suites":
                        suites = Value(args, ref i);
                        break;
                    case "--stages":
                        stages = Value(args, ref i);
                        break;
                    case "--stage":
                        stage = Value(args, ref i);
                        break;
                    case "--assume-closed":
                        assumeClosed = true;
                        break;
                    case "--dry-run":
                        dryRun = true;
                        break;
                    case var flag when flag.StartsWith("--", StringComparison.Ordinal):
                        throw new ArgumentException($"unknown option '{flag}'");
                    default:
                        files.Add(args[i]);
                        break;
                }
            }

            if ((suites is null || stages is null) && repo is null)
            {
                repo = AcceptanceRun.FindRepositoryRoot(Directory.GetCurrentDirectory());
            }

            return new Options(
                Path.GetFullPath(suites ?? Path.Combine(repo!, "tests", "bdd", "suites")),
                Path.GetFullPath(stages ?? Path.Combine(repo!, "tests", "bdd", "stages.yaml")),
                files,
                stage,
                assumeClosed,
                dryRun);
        }

        private static string Value(IReadOnlyList<string> args, ref int i)
        {
            if (i + 1 >= args.Count)
            {
                throw new ArgumentException($"option '{args[i]}' needs a value");
            }

            return args[++i];
        }
    }
}
