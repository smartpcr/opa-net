// -----------------------------------------------------------------------
// <copyright file="ConformanceCorpus.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Reflection;
using OpaNet.TestFixtures;

/// <summary>
/// The corpus, exclusions and target embedded in this test assembly, loaded once and shared by every test
/// (data-row discovery alone would otherwise decode the archive once per row).
/// </summary>
public static class ConformanceCorpus
{
    private static readonly Assembly TestAssembly = typeof(ConformanceCorpus).Assembly;

    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> LazyFiles = new(() => LoadVerified(TestAssembly));

    private static readonly Lazy<IReadOnlyList<ConformanceCase>> LazyCases = new(() => ConformanceCaseLoader.LoadAll(Files));

    private static readonly Lazy<IReadOnlyDictionary<string, ConformanceCase>> LazyById =
        new(() => Cases.ToDictionary(c => c.Id, StringComparer.Ordinal));

    private static readonly Lazy<IReadOnlyList<Exclusion>> LazyExclusions = new(() => ExclusionsFile.Load(TestAssembly));

    private static readonly Lazy<IReadOnlyDictionary<string, Exclusion>> LazyExclusionsById = new(() =>
        ExclusionList.Where(e => e.Case is not null).DistinctBy(e => e.Case).ToDictionary(e => e.Case!, StringComparer.Ordinal));

    private static readonly Lazy<IReadOnlyList<ConformanceCase>> LazyCompileCases = new(() =>
        CompileCaseLoader.LoadAll(TestAssembly).Select(c => c.ToConformanceCase()).ToList());

    private static readonly Lazy<IReadOnlyList<ConformanceCase>> LazyScheduler = new(() => [SchedulerCase.Load(TestAssembly)]);

    /// <summary>
    /// Gets the engine under test: compile cases (<see cref="ConformanceSource.CompileCases"/>) run through the compiler
    /// with their own settings, every other case through the public facade, <see cref="FacadeConformanceTarget"/>
    /// (Stage 4.6, D-29 (d)). <see cref="NotReadyTarget"/> stays as the M0 zero-pass baseline used by the summary tests.
    /// </summary>
    public static IConformanceTarget Target { get; } = new RoutingConformanceTarget();

    /// <summary>Gets the raw corpus files (path -> bytes).</summary>
    public static IReadOnlyDictionary<string, byte[]> Files => LazyFiles.Value;

    /// <summary>Gets every case, in file then position order.</summary>
    public static IReadOnlyList<ConformanceCase> Cases => LazyCases.Value;

    /// <summary>Gets every case by <see cref="ConformanceCase.Id"/>.</summary>
    public static IReadOnlyDictionary<string, ConformanceCase> ById => LazyById.Value;

    /// <summary>Gets the committed <c>exclusions.json</c> entries.</summary>
    public static IReadOnlyList<Exclusion> ExclusionList => LazyExclusions.Value;

    /// <summary>Gets the exclusions by case id (the first entry wins; duplicates are reported by <c>ExclusionsFileTests</c>).</summary>
    public static IReadOnlyDictionary<string, Exclusion> Exclusions => LazyExclusionsById.Value;

    /// <summary>Gets the cases of one embedded <paramref name="source"/>.</summary>
    /// <param name="source">The case set to read.</param>
    /// <returns>Every case of <paramref name="source"/>, in file then position order.</returns>
    /// <exception cref="InvalidOperationException">The testdata of <paramref name="source"/> is not vendored yet.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="source"/> is not a defined value.</exception>
    public static IReadOnlyList<ConformanceCase> Load(ConformanceSource source) => source switch
    {
        ConformanceSource.Corpus => Cases,
        ConformanceSource.CompileCases => LazyCompileCases.Value,
        ConformanceSource.Scheduler => LazyScheduler.Value,
        ConformanceSource.Authz =>
            throw new InvalidOperationException(
                $"conformance source '{source.ToString().ToLowerInvariant()}' is not vendored in {TestAssembly.GetName().Name} yet; " +
                "only 'corpus', 'compilecases' and 'scheduler' are embedded."),
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown conformance source."),
    };

    /// <summary>
    /// Checks the embedded <c>cases.tar.gz</c> against <c>archive_sha256</c> in <c>SOURCE.txt</c> before decoding it,
    /// so a re-encoded or stale archive fails with a clear provenance error instead of an opaque gzip error.
    /// </summary>
    /// <exception cref="InvalidDataException">The embedded archive does not match <c>SOURCE.txt</c>.</exception>
    public static IReadOnlyDictionary<string, byte[]> LoadVerified(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var archive = EmbeddedCorpus.ReadBytes(assembly, EmbeddedCorpus.CasesResource);
        if (!EmbeddedCorpus.ReadSource(assembly).TryGetValue("archive_sha256", out var expected))
        {
            throw new InvalidDataException("SOURCE.txt has no 'archive_sha256'; re-run scripts/vendor-opa.ps1.");
        }

        var actual = EmbeddedCorpus.Sha256Hex(archive);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Embedded {EmbeddedCorpus.CasesResource} has SHA-256 {actual} but SOURCE.txt records {expected}. " +
                "The archive was likely re-encoded as text; restore it byte-for-byte or re-run scripts/vendor-opa.ps1.");
        }

        using var stream = new MemoryStream(archive, writable: false);
        return EmbeddedCorpus.ReadArchive(stream);
    }
}
