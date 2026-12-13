// -----------------------------------------------------------------------
// <copyright file="ConformanceSource.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

/// <summary>
/// The embedded case set <see cref="ConformanceCorpus.Load(ConformanceSource)"/> reads (architecture 2.11); the
/// <c>source</c> of a <c>conformance.run</c> step names it in lower case.
/// </summary>
public enum ConformanceSource
{
    /// <summary>The vendored OPA 1.23.0 <c>cases.tar.gz</c> corpus (<c>corpus</c>, the default).</summary>
    Corpus = 0,

    /// <summary>OPA's <c>compilecases</c> testdata (<c>compilecases</c>).</summary>
    CompileCases = 1,

    /// <summary>OPA's <c>scheduler</c> testdata (<c>scheduler</c>).</summary>
    Scheduler = 2,

    /// <summary>The port of OPA's <c>v1/test/authz</c> workload, generated in memory (<c>authz</c>).</summary>
    Authz = 3,
}
