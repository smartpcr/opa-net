// -----------------------------------------------------------------------
// <copyright file="FuzzRunner.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz;

/// <summary>One crash or timeout: the target, iteration, input (and its WTF-8 bytes) and the escaped exception type.</summary>
/// <param name="Target">The target name.</param>
/// <param name="Iteration">The zero-based iteration.</param>
/// <param name="Kind">The outcome kind, <see cref="FuzzOutcomeKind.Crash"/> or <see cref="FuzzOutcomeKind.Timeout"/>.</param>
/// <param name="Input">The input text.</param>
/// <param name="ExceptionType">The full exception type name, or <c>null</c> for a timeout.</param>
/// <param name="Message">The exception message, the abandonment note of <see cref="FuzzRunner.Abandoned"/>, or <c>null</c>.</param>
public sealed record FuzzFinding(string Target, int Iteration, FuzzOutcomeKind Kind, string Input, string? ExceptionType, string? Message)
{
    /// <summary>Gets the input bytes; WTF-8, so a lone surrogate survives (<see cref="FuzzInput.ToWtf8"/>).</summary>
    public byte[] InputBytes => FuzzInput.ToWtf8(this.Input);
}

/// <summary>The result of a run: counts, findings and the SHA-256 of the input sequence (reproducibility check).</summary>
/// <param name="Target">The target name.</param>
/// <param name="Iterations">The number of inputs executed; fewer than the budget when a worker was abandoned (<see cref="FuzzRunner.Abandoned"/>).</param>
/// <param name="Crashes">The number of crashes.</param>
/// <param name="Timeouts">The number of watchdog expiries.</param>
/// <param name="Findings">Every crash and timeout, in iteration order.</param>
/// <param name="Outcomes">The outcome of each input, in iteration order.</param>
/// <param name="InputSha256">Lower-case hex SHA-256 over the inputs (<see cref="FuzzInput.Sha256"/>).</param>
public sealed record FuzzReport(
    string Target, int Iterations, int Crashes, int Timeouts, IReadOnlyList<FuzzFinding> Findings, IReadOnlyList<FuzzResult> Outcomes, string InputSha256);

/// <summary>
/// Drives an <see cref="IFuzzTarget"/> for a fixed budget from a driver-owned <see cref="Random"/>(seed), so the same seed
/// gives the same inputs (HC-8). Corpus entries run verbatim first; then each input is a corpus mutant or a fresh
/// generation, chosen by the same <see cref="Random"/>. Inputs are generated on the calling thread and run one at a time.
/// </summary>
public static class FuzzRunner
{
    /// <summary>
    /// How long past the watchdog a worker may take to observe the cancelled token before it is abandoned. A cooperative
    /// target returns within it, so only a target that ignores the token (for example a parser loop) is abandoned.
    /// </summary>
    public static readonly TimeSpan AbandonGrace = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets the timeout of an input whose worker ignored the watchdog and was abandoned; the run stops after it, because the
    /// abandoned worker may still hold the target's state and a core.
    /// </summary>
    public static FuzzResult Abandoned { get; } =
        new(FuzzOutcomeKind.Timeout, Message: "the target ignored the watchdog; its worker was abandoned and the run stopped");

    /// <summary>Runs <paramref name="budget"/> iterations of <paramref name="target"/> from <paramref name="seed"/>.</summary>
    /// <param name="target">The target.</param>
    /// <param name="seed">The seed of the driver-owned random.</param>
    /// <param name="budget">The number of iterations; zero runs none.</param>
    /// <param name="corpus">Seed inputs (for example <c>testdata/fuzz/&lt;target&gt;/seeds.txt</c>), or <c>null</c> for the generator alone.</param>
    /// <param name="cancellationToken">Cancels the whole run; it is never counted as a timeout.</param>
    public static FuzzReport Run(IFuzzTarget target, int seed, int budget, IReadOnlyList<string>? corpus = null,
                                 CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(budget);
        var random = new Random(seed);
        var seeds = corpus ?? [];
        return Execute(target, Enumerable.Range(0, budget).Select(i => Next(target, random, i, seeds)), cancellationToken);
    }

    /// <summary>Runs each of <paramref name="inputs"/> once, in order (regression replay); the iteration is its index.</summary>
    public static FuzzReport Replay(IFuzzTarget target, IEnumerable<string> inputs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(inputs);
        return Execute(target, inputs, cancellationToken);
    }

    /// <summary>
    /// Runs one input under the target's watchdog and classifies the outcome. The target runs on a worker, so a target
    /// that ignores the token still yields <see cref="FuzzOutcomeKind.Timeout"/>: after the watchdog plus
    /// <see cref="AbandonGrace"/> the worker is abandoned and its result is <see cref="Abandoned"/>. Once the watchdog has
    /// fired, any outcome of the input, including an exception, is a <see cref="FuzzOutcomeKind.Timeout"/>.
    /// </summary>
    public static FuzzResult ExecuteOne(IFuzzTarget target, string input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var watchdog = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        watchdog.CancelAfter(target.Watchdog);
        var worker = Task.Run(() => target.Execute(input, watchdog.Token), CancellationToken.None);
        var limit = (int)Math.Min(int.MaxValue - 1, (target.Watchdog + AbandonGrace).TotalMilliseconds);
        if (Task.WaitAny([worker], limit, cancellationToken) < 0)
        {
            // The worker never observed the token; it keeps running, so its token source stays undisposed.
            return Abandoned;
        }

        using (watchdog)
        {
            try
            {
                var result = worker.GetAwaiter().GetResult();
                cancellationToken.ThrowIfCancellationRequested();
                return result.Kind is FuzzOutcomeKind.Ok or FuzzOutcomeKind.ExpectedError && watchdog.IsCancellationRequested
                    ? FuzzResult.Timeout
                    : result;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested && watchdog.IsCancellationRequested)
            {
                // Any exception after the watchdog fired is its consequence (for example an invariant comparing a
                // cancelled evaluation with a finished one), so it is a timeout, never a crash.
                return FuzzResult.Timeout;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                return FuzzResult.Crash(ex);
            }
        }
    }

    private static string Next(IFuzzTarget target, Random random, int iteration, IReadOnlyList<string> seeds)
    {
        if (iteration < seeds.Count)
        {
            return seeds[iteration];
        }

        return seeds.Count > 0 && random.Next(2) == 0
            ? FuzzMutator.Mutate(random, seeds[random.Next(seeds.Count)])
            : target.Generate(random, iteration);
    }

    private static FuzzReport Execute(IFuzzTarget target, IEnumerable<string> inputs, CancellationToken cancellationToken)
    {
        var findings = new List<FuzzFinding>();
        var outcomes = new List<FuzzResult>();
        var executed = new List<string>();
        int crashes = 0, timeouts = 0;
        foreach (var input in inputs)
        {
            var iteration = executed.Count;
            executed.Add(input);
            var result = ExecuteOne(target, input, cancellationToken);
            outcomes.Add(result);
            if (result.Kind is FuzzOutcomeKind.Crash or FuzzOutcomeKind.Timeout)
            {
                _ = result.Kind == FuzzOutcomeKind.Crash ? crashes++ : timeouts++;
                findings.Add(new FuzzFinding(target.Name, iteration, result.Kind, input, result.ExceptionType, result.Message));
            }

            if (ReferenceEquals(result, Abandoned))
            {
                break;
            }
        }

        return new FuzzReport(target.Name, executed.Count, crashes, timeouts, findings, outcomes, FuzzInput.Sha256(executed));
    }
}
