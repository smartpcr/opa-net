// -----------------------------------------------------------------------
// <copyright file="ObservedSuiteRun.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.MsTest;

using System.Collections.Concurrent;
using Bdd.Suite.Execution;
using Bdd.Suite.Extensions;
using Bdd.Suite.Paths;
using Bdd.Suite.Schema;
using Bdd.Suite.Testing;

/// <summary>
/// The run the generated MSTest code drives in place of <see cref="BddSuiteRun"/> (D-18, approved by operator answer
/// <c>generated-run-case-identity</c>): the third AD-14 rewrite in <c>OpaNet.Acceptance.MsTest.csproj</c> turns every
/// <c>global::Bdd.Suite.Testing.BddSuiteRun.</c> of the generated files into <c>global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.</c>.
/// It has the same members and behaviour as <see cref="BddSuiteRun"/> of Smartpcr.BddSuite.Testing 0.8.1 (run settings
/// win over the environment, one trace write at <see cref="Stop"/>), built only on public API, except that the run's
/// <see cref="RunOptions.Observer"/> is a <see cref="CaseIdentityObserver"/>, so the runtime gives every step its
/// <c>ActionRequest.Ref</c> and <c>case.begin</c> its case. Removal trigger: an upstream release that sets <c>Ref</c>
/// in generated runs; then drop the third rewrite and this class.
/// </summary>
public static class ObservedSuiteRun
{
    private static readonly ConcurrentDictionary<string, SuiteSchema> Schemas = new(StringComparer.Ordinal);

    private static readonly object Gate = new();

    private static RunContext? current;

    /// <summary>Gets the run <see cref="Start"/> created.</summary>
    /// <exception cref="InvalidOperationException">No run has started.</exception>
    public static RunContext Context => current ?? throw new InvalidOperationException(
        "No suite run has started: the generated run hook (BddSuite.Run.g.cs) calls ObservedSuiteRun.Start first.");

    /// <summary>
    /// Starts the run. A run setting (<paramref name="settings"/>) wins over the environment variable of the same name,
    /// exactly as in <see cref="BddSuiteRun.Start"/>.
    /// </summary>
    /// <param name="settings">Reads a run setting (MSTest <c>TestContext.Properties</c>); <see langword="null"/> when unset.</param>
    /// <param name="extensions">The extensions whose actions the suites call.</param>
    public static void Start(Func<string, string?> settings, params IExtension[] extensions)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (Gate)
        {
            current = Create(name => settings(name) ?? Environment.GetEnvironmentVariable(name), extensions, Console.Out);
        }
    }

    /// <summary>Opens one suite of the run, as <see cref="BddSuiteRun.Open"/> does.</summary>
    /// <param name="suitePath">The suite file the generator read.</param>
    /// <param name="schemaRoot">The schema folder the generator read.</param>
    /// <param name="guarded">Whether the suite is guarded.</param>
    /// <param name="cases">Each generated test method and the expanded case it runs.</param>
    /// <returns>The suite's tests, over a session of <see cref="Context"/>.</returns>
    public static SuiteTests Open(string suitePath, string schemaRoot, bool guarded, params (string Method, string Case)[] cases)
    {
        var (suite, schemas) = RepositoryPaths.Locate(
            suitePath,
            schemaRoot,
            RepositoryPaths.AssemblyDirectory(AppContext.BaseDirectory, typeof(BddSuiteRun).Assembly.Location));
        var schema = Schemas.GetOrAdd(Path.GetFullPath(schemas), SuiteSchema.Load);
        return new SuiteTests(SuiteSession.OpenFile(suite, schema, Context, guarded), cases);
    }

    /// <summary>Writes the run's trace once, when a trace file is set, and ends the run.</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            current?.WriteTrace();
            current = null;
        }
    }

    /// <summary>
    /// Builds the run as <c>RunContext.FromValues</c> of Smartpcr.BddSuite 0.8.1 does, from the same
    /// <c>BDD_SUITE_*</c> values, and adds the <see cref="CaseIdentityObserver"/> it cannot set.
    /// </summary>
    private static RunContext Create(Func<string, string?> lookup, IEnumerable<IExtension> extensions, TextWriter progress)
    {
        var composite = Composite.Compose(extensions);
        var prefix = composite.EnvPrefix;
        string Read(string name) => lookup(prefix + name)?.Trim() ?? string.Empty;

        var optionValues = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in composite.Options)
        {
            var value = Read("OPTION_" + RunContext.OptionVariable(option.Flag));
            if (value.Length > 0)
            {
                optionValues[option.Flag] = value;
            }
        }

        var options = new RunOptions
        {
            Tags = Read("TAGS").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            DryRun = string.Equals(Read("DRY_RUN"), "1", StringComparison.Ordinal),
            RecordPath = Read("RECORD_PATH"),
            Observer = new CaseIdentityObserver(),
        };
        return RunContext.Create(
            options,
            composite,
            optionValues,
            allowGuarded: string.Equals(Read("ALLOW_GUARDED"), "1", StringComparison.Ordinal),
            traceFile: Read("TRACE_FILE"),
            progress: string.Equals(Read("PROGRESS"), "1", StringComparison.Ordinal) ? progress : null);
    }
}
