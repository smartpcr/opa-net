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
          apply --activate <stage-id> --closed-in pr-<number> [--dry-run]
                                               switch on the stage's cases ('pending' -> 'active') and close the stage
                                               in stages.yaml; refused (exit 1, nothing written) when the HC-26 preflight
                                               or 'ledger check' of the result reports anything; a rerun with the same
                                               --closed-in is allowed, a different one is refused
          apply --reopen <stage-id> [--dry-run]
                                               the inverse of --activate (tech-spec section 9): return the stage's
                                               cases to 'pending' and set it open with closedIn null; refused (exit 1,
                                               nothing written) while another closed stage needs it or has an active
                                               case using an action it provides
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
            if (args[0] != "apply" && (options.Activate is not null || options.ClosedIn is not null || options.Reopen is not null))
            {
                throw new UsageException("--activate, --closed-in and --reopen apply to 'apply' only");
            }

            return args[0] switch
            {
                "apply" when options.Reopen is not null => Reopen(options, output, error),
                "apply" when options.Activate is not null || options.ClosedIn is not null => Activate(options, output, error, implemented),
                "apply" => Apply(options, output, error),
                "check" => Check(options, output, error),
                "report" => Report(options, output, error, implemented),
                _ => UnknownVerb(args[0], error),
            };
        }
        catch (UsageException exception)
        {
            error.WriteLine($"ledger {args[0]}: {exception.Message}");
            return Usage;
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

    // apply --activate: preflight, then switch on and close in memory, then 'ledger check' the result, then write.
    private static int Activate(Options options, TextWriter output, TextWriter error, IReadOnlySet<string> implemented)
    {
        var stageId = options.Activate ?? throw new UsageException("--closed-in needs --activate <stage-id>");
        var closedIn = options.ClosedIn ?? throw new UsageException(
            $"--activate {stageId} needs --closed-in pr-<number>: 'ledger check' rejects an 'active' case under an open stage");
        if (!StageLedger.IsClosedInValue(closedIn))
        {
            throw new UsageException($"--closed-in '{closedIn}' must be pr-<number>");
        }

        if (options.Files.Count > 0)
        {
            throw new UsageException($"--activate takes no suite files ({string.Join(", ", options.Files)}): it switches on the stage's cases in every suite");
        }

        if (options.Stage is not null || options.AssumeClosed)
        {
            throw new UsageException("--activate cannot be combined with --stage or --assume-closed");
        }

        var ledger = StageLedger.Load(options.StagesPath);
        var stage = ledger.Find(stageId) ?? throw new UsageException($"stage '{stageId}' has no entry in {Path.GetFileName(options.StagesPath)}");
        var paths = SuiteFiles(options.SuitesDirectory);
        var suites = paths.Select(LedgerSuite.Load).ToArray();

        // (1) HC-26 preflight, with the stage under closure counted as closed.
        var violations = LedgerReport.Preflight(suites, ledger, stageId, assumeClosed: true, implemented);
        if (violations.Count > 0)
        {
            var staged = suites.SelectMany(s => s.Cases).Where(c => c.Tags.Stages.Contains(stageId, StringComparer.Ordinal)).ToArray();
            var pending = staged.Count(c => c.Tags.Switches.Contains(TagSet.Pending, StringComparer.Ordinal));
            error.WriteLine($"HC-26 preflight of {stageId} ({staged.Length} case(s), {pending} would activate), assuming it alone is closed:");
            foreach (var violation in violations)
            {
                error.WriteLine($"  {violation}");
            }

            error.WriteLine($"ledger apply --activate {stageId}: {violations.Count} preflight violation(s); nothing written");
            return Violations;
        }

        // (2) Switch on and close, in memory.
        var errors = new List<string>();
        var activatedSuites = new LedgerSuite[suites.Length];
        var activated = new List<string>();
        for (var i = 0; i < suites.Length; i++)
        {
            var text = LedgerRules.Activate(suites[i], stageId, errors);
            activatedSuites[i] = string.Equals(text, suites[i].Text, StringComparison.Ordinal)
                ? suites[i]
                : LedgerSuite.Parse(suites[i].Name, text);
            for (var c = 0; c < suites[i].Cases.Count; c++)
            {
                if (suites[i].Cases[c].Tags.Switches.Contains(TagSet.Pending, StringComparer.Ordinal)
                    && activatedSuites[i].Cases[c].Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal))
                {
                    var testCase = activatedSuites[i].Cases[c];
                    activated.Add($"{testCase.Tags.CatalogId} ({testCase.Suite}/{testCase.Name})");
                }
            }
        }

        if (errors.Count > 0)
        {
            errors.ForEach(error.WriteLine);
            error.WriteLine($"ledger apply --activate {stageId}: {errors.Count} error(s); nothing written");
            return Violations;
        }

        var stagesText = ledger.WithClosed(stageId, closedIn);

        // (3) The result must pass 'ledger check'.
        var problems = LedgerReport.Check(activatedSuites, StageLedger.Parse(stagesText));
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
            {
                error.WriteLine(problem);
            }

            error.WriteLine($"ledger apply --activate {stageId}: 'ledger check' of the result reports {problems.Count} error(s); nothing written");
            return Violations;
        }

        // (4) Write only what changed, or with --dry-run only say what would change.
        foreach (var entry in activated)
        {
            output.WriteLine($"{(options.DryRun ? "would activate" : "activated")} {entry}");
        }

        for (var i = 0; i < suites.Length; i++)
        {
            if (!ReferenceEquals(activatedSuites[i], suites[i]))
            {
                output.WriteLine($"{(options.DryRun ? "would rewrite" : "rewrote")} {Path.GetFileName(paths[i])}");
                if (!options.DryRun)
                {
                    WriteText(paths[i], activatedSuites[i].Text);
                }
            }
        }

        if (!string.Equals(stagesText, ledger.Text, StringComparison.Ordinal))
        {
            output.WriteLine($"{(options.DryRun ? "would close" : "closed")} {stageId} in {Path.GetFileName(options.StagesPath)}");
            if (!options.DryRun)
            {
                WriteText(options.StagesPath, stagesText);
            }
        }

        output.WriteLine(
            $"ledger apply --activate {stageId}: {activated.Count} case(s) activated, stage {(stage.IsClosed ? "already closed" : "closed")} in {closedIn}"
            + (options.DryRun ? " (dry run, nothing written)" : string.Empty));
        return Success;
    }

    // apply --reopen: refuse while a dependent stage is closed, then switch off and reopen in memory, then
    // 'ledger check' the result, then write (tech-spec section 9).
    private static int Reopen(Options options, TextWriter output, TextWriter error)
    {
        var stageId = options.Reopen!;
        if (options.Activate is not null)
        {
            throw new UsageException("--reopen cannot be combined with --activate");
        }

        if (options.ClosedIn is not null)
        {
            throw new UsageException($"--reopen takes no --closed-in ({options.ClosedIn}): a reopened stage has closedIn null");
        }

        if (options.Files.Count > 0)
        {
            throw new UsageException($"--reopen takes no suite files ({string.Join(", ", options.Files)}): it returns the stage's cases to pending in every suite");
        }

        if (options.Stage is not null || options.AssumeClosed)
        {
            throw new UsageException("--reopen cannot be combined with --stage or --assume-closed");
        }

        var ledger = StageLedger.Load(options.StagesPath);
        var stage = ledger.Find(stageId) ?? throw new UsageException($"stage '{stageId}' has no entry in {Path.GetFileName(options.StagesPath)}");
        if (!stage.IsClosed)
        {
            output.WriteLine($"ledger apply --reopen {stageId}: 0 case(s) returned to pending, stage already open");
            return Success;
        }

        var paths = SuiteFiles(options.SuitesDirectory);
        var suites = paths.Select(LedgerSuite.Load).ToArray();

        // (1) The dependent closure must be {stageId}: no other closed stage may need it or run an active case on its actions.
        var edges = DependentEdges(suites, ledger, stage);
        if (edges.Count > 0)
        {
            error.WriteLine($"ledger apply --reopen {stageId}: the dependent closure must be reopened first (tech-spec section 9):");
            foreach (var edge in edges)
            {
                error.WriteLine($"  {edge}");
            }

            error.WriteLine($"ledger apply --reopen {stageId}: {edges.Count} dependent edge(s); nothing written");
            return Violations;
        }

        // (2) Switch off and reopen, in memory.
        var errors = new List<string>();
        var reopenedSuites = new LedgerSuite[suites.Length];
        var returned = new List<string>();
        for (var i = 0; i < suites.Length; i++)
        {
            var text = LedgerRules.Reopen(suites[i], stageId, errors);
            reopenedSuites[i] = string.Equals(text, suites[i].Text, StringComparison.Ordinal)
                ? suites[i]
                : LedgerSuite.Parse(suites[i].Name, text);
            for (var c = 0; c < suites[i].Cases.Count; c++)
            {
                if (suites[i].Cases[c].Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal)
                    && reopenedSuites[i].Cases[c].Tags.Switches.Contains(TagSet.Pending, StringComparer.Ordinal))
                {
                    var testCase = reopenedSuites[i].Cases[c];
                    returned.Add($"{testCase.Tags.CatalogId} ({testCase.Suite}/{testCase.Name})");
                }
            }
        }

        if (errors.Count > 0)
        {
            errors.ForEach(error.WriteLine);
            error.WriteLine($"ledger apply --reopen {stageId}: {errors.Count} error(s); nothing written");
            return Violations;
        }

        var stagesText = ledger.WithReopened(stageId);

        // (3) The result must pass 'ledger check'.
        var problems = LedgerReport.Check(reopenedSuites, StageLedger.Parse(stagesText));
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
            {
                error.WriteLine(problem);
            }

            error.WriteLine($"ledger apply --reopen {stageId}: 'ledger check' of the result reports {problems.Count} error(s); nothing written");
            return Violations;
        }

        // (4) Write only what changed, or with --dry-run only say what would change.
        foreach (var entry in returned)
        {
            output.WriteLine($"{(options.DryRun ? "would return" : "returned")} {entry} to pending");
        }

        for (var i = 0; i < suites.Length; i++)
        {
            if (!ReferenceEquals(reopenedSuites[i], suites[i]))
            {
                output.WriteLine($"{(options.DryRun ? "would rewrite" : "rewrote")} {Path.GetFileName(paths[i])}");
                if (!options.DryRun)
                {
                    WriteText(paths[i], reopenedSuites[i].Text);
                }
            }
        }

        output.WriteLine($"{(options.DryRun ? "would reopen" : "reopened")} {stageId} in {Path.GetFileName(options.StagesPath)}");
        if (!options.DryRun)
        {
            WriteText(options.StagesPath, stagesText);
        }

        output.WriteLine(
            $"ledger apply --reopen {stageId}: {returned.Count} case(s) returned to pending, stage reopened"
            + (options.DryRun ? " (dry run, nothing written)" : string.Empty));
        return Success;
    }

    // The edges of tech-spec section 9 that would pull another closed stage into the dependent closure of target.
    private static List<string> DependentEdges(IReadOnlyList<LedgerSuite> suites, StageLedger ledger, StageEntry target)
    {
        var edges = new List<string>();
        foreach (var other in ledger.Stages.Where(s => s.IsClosed && !string.Equals(s.Id, target.Id, StringComparison.Ordinal)))
        {
            if (other.Needs.Contains(target.Id, StringComparer.Ordinal))
            {
                edges.Add($"{other.Id} is closed and needs {target.Id} (needs edge)");
            }

            foreach (var testCase in suites.SelectMany(s => s.Cases)
                .Where(c => c.Tags.Stages.Contains(other.Id, StringComparer.Ordinal)
                    && c.Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal)))
            {
                foreach (var action in testCase.AllActions.Distinct(StringComparer.Ordinal).Where(target.ProvidesAction))
                {
                    edges.Add(
                        $"{other.Id} is closed and its active case {testCase.Tags.CatalogId} ({testCase.Suite}/{testCase.Name}) "
                        + $"uses '{action}', which {target.Id} provides (provider edge)");
                }
            }
        }

        return edges;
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
        bool DryRun,
        string? Activate,
        string? ClosedIn,
        string? Reopen)
    {
        public static Options Parse(IReadOnlyList<string> args)
        {
            string? repo = null, suites = null, stages = null, stage = null, activate = null, closedIn = null, reopen = null;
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
                    case "--activate":
                        activate = Value(args, ref i);
                        break;
                    case "--closed-in":
                        closedIn = Value(args, ref i);
                        break;
                    case "--reopen":
                        reopen = Value(args, ref i);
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
                dryRun,
                activate,
                closedIn,
                reopen);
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

    // A command line that is well-formed but asks for something the verb does not allow; exit code 2.
    private sealed class UsageException(string message) : Exception(message);
}
