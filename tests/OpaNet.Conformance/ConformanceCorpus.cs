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

    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> LazyFiles = new(() => EmbeddedCorpus.Load(TestAssembly));

    private static readonly Lazy<IReadOnlyList<ConformanceCase>> LazyCases = new(() => ConformanceCaseLoader.LoadAll(Files));

    private static readonly Lazy<IReadOnlyDictionary<string, ConformanceCase>> LazyById =
        new(() => Cases.ToDictionary(c => c.Id, StringComparer.Ordinal));

    private static readonly Lazy<IReadOnlyList<Exclusion>> LazyExclusions = new(() => ExclusionsFile.Load(TestAssembly));

    private static readonly Lazy<IReadOnlyDictionary<string, Exclusion>> LazyExclusionsById = new(() =>
        ExclusionList.Where(e => e.Case is not null).DistinctBy(e => e.Case).ToDictionary(e => e.Case!, StringComparer.Ordinal));

    /// <summary>Gets the engine under test. Milestone M0: <see cref="NotReadyTarget"/>.</summary>
    public static IConformanceTarget Target { get; } = new NotReadyTarget();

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
}
