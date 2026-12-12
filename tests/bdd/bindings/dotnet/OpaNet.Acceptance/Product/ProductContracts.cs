// -----------------------------------------------------------------------
// <copyright file="ProductContracts.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Product;

using OpaNet.Acceptance.Support;

/// <summary>
/// What the drivers ask of the product, implemented by <c>OpaNet.Acceptance.ProductBridge</c> inside
/// <see cref="ProductLoadContext"/>. Only harness-owned types cross this boundary: product values travel as JSON text
/// and product diagnostics as <see cref="ProductError"/>.
/// </summary>
public interface IProductHost
{
    /// <summary>Parses and lowers a module (<c>Parser</c>, <c>AstLowerer</c>, <c>AstJsonWriter</c>).</summary>
    ParseOutcome Parse(ParseSpec spec);

    /// <summary>Formats a module (<c>Formatter</c>).</summary>
    FormatOutcome Format(FormatSpec spec);

    /// <summary>Compiles modules through <c>CompilerPipeline</c>, without building an engine.</summary>
    CompileOutcome Compile(CompileSpec spec);

    /// <summary>
    /// Builds an engine through <c>RegoEngineBuilder</c>, with <see cref="EngineSpec.Seams"/> adapted one to one to
    /// <c>BuiltinServices</c>. A build the product rejects is an outcome with errors and no engine.
    /// </summary>
    EngineBuildOutcome BuildEngine(EngineSpec spec);

    /// <summary>
    /// Runs one <c>opanet</c> command in-process through <c>CliApp.Run(args, CliRunContext)</c> with a
    /// <c>StringConsole</c>, and <see cref="CliSpec.Seams"/> adapted to <c>BuiltinServices</c>.
    /// </summary>
    CliOutcome RunCli(CliSpec spec);

    /// <summary>
    /// Reads the bundle folder <see cref="BundlePackSpec.Source"/> with <c>BundleReader</c> and writes it with
    /// <c>BundleWriter</c>. A bundle the product rejects is an outcome with an error and nothing written.
    /// </summary>
    BundlePackOutcome PackBundle(BundlePackSpec spec);

    /// <summary>
    /// Reads <see cref="BundleFilesSpec.Files"/> with <c>BundleReader</c> over an <c>InMemoryBundleSource</c> and
    /// writes the bundle with <c>BundleWriter</c>, unless the reader rejects the files or the writer would not keep one
    /// of them (a module or the manifest under its own path, a <c>data.json</c> merged into the root one); then
    /// nothing is written and <see cref="BundleFilesOutcome.Fallback"/> says why.
    /// </summary>
    BundleFilesOutcome WriteBundleFiles(BundleFilesSpec spec);

    /// <summary>Reads a bundle folder or <c>.tar.gz</c> with <c>BundleReader</c>; an error it raises is an outcome.</summary>
    BundleReadOutcome ReadBundle(BundleReadSpec spec);

    /// <summary>Creates an <c>InMemoryStore</c> over the JSON object <paramref name="dataJson"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="dataJson"/> is not a JSON object.</exception>
    IProductStore CreateStore(string dataJson);

    /// <summary>
    /// Runs the selected cases of <c>ConformanceCorpus.Load(ConformanceSource)</c> through <c>ConformanceRunner</c>
    /// against <c>FacadeConformanceTarget</c> with <c>ConformanceCorpus.Exclusions</c>, and tallies them with
    /// <c>ConformanceSummary.FromOutcomes</c> (architecture 2.11, D-26 (d)). A source that is not vendored, an unknown
    /// category or case id is an outcome with <see cref="ConformanceRunOutcome.Error"/>, not an exception.
    /// </summary>
    ConformanceRunOutcome RunConformance(ConformanceRunSpec spec);

    /// <summary>
    /// Starts the designer host on <c>TestServer</c> through <c>OpaNet.TestFixtures.Designer.DesignerHostFactory</c>
    /// (D-33 (d)): in-memory transport, no socket. <see cref="DesignerHostSpec.Seams"/> reach the host's evaluation
    /// engines through <c>EvalEngineCustomization</c>, and its <c>TimeProvider</c> when the case asks for fake time.
    /// </summary>
    /// <exception cref="InvalidOperationException">The host did not start; the message says why.</exception>
    IProductDesignerHost StartDesignerHost(DesignerHostSpec spec);

    /// <summary>
    /// Runs the <c>OpaNet.Fuzz</c> target <see cref="FuzzRunSpec.Target"/> through <c>FuzzRunner</c>: a seeded run of
    /// <see cref="FuzzRunSpec.Budget"/> inputs over the seed corpus, or a replay of the regression inputs. A target with
    /// no registered <c>IFuzzTarget</c>, or <c>hostApi</c> without a host client, is an outcome with
    /// <see cref="FuzzRunOutcome.Error"/>, not an exception.
    /// </summary>
    FuzzRunOutcome RunFuzz(FuzzRunSpec spec);

    /// <summary>Gets the names of every registered <c>OpaNet.Fuzz</c> target (<c>FuzzTargets.Names</c>), in registry order.</summary>
    IReadOnlyList<string> FuzzTargetNames { get; }

    /// <summary>
    /// Generates <paramref name="count"/> programs of the <c>OpaNet.Fuzz</c> Rego program generator from one
    /// <see cref="Random"/> seeded with <paramref name="seed"/>: each module, then its input document. The same seed gives
    /// the same programs. The <c>differential</c> target of <c>fuzz.run</c> (Stage 6.5) writes them for
    /// <c>scripts/fuzz-differential.ps1</c>.
    /// </summary>
    IReadOnlyList<FuzzProgram> GenerateFuzzPrograms(int seed, int count);
}

/// <summary>One generated program of <see cref="IProductHost.GenerateFuzzPrograms"/>.</summary>
/// <param name="Module">The Rego module text, in package <c>fuzz</c>.</param>
/// <param name="Input">The JSON input document text.</param>
public sealed record FuzzProgram(string Module, string Input);

/// <summary>
/// A started designer host on the product side (<c>DesignerHostFactory</c>). Only BCL types cross: the client and the
/// <c>/lsp</c> socket talk to the in-memory server. <see cref="IAsyncDisposable.DisposeAsync"/> stops the host.
/// </summary>
public interface IProductDesignerHost : IAsyncDisposable
{
    /// <summary>Gets the base address of the in-memory server, such as <c>http://localhost/</c>.</summary>
    Uri BaseAddress { get; }

    /// <summary>Returns a client whose requests go to the in-memory server; the caller disposes it.</summary>
    HttpClient CreateClient();

    /// <summary>Opens a WebSocket to <c>/lsp</c>; a refused upgrade throws.</summary>
    /// <param name="cancellationToken">Cancels the upgrade.</param>
    Task<System.Net.WebSockets.WebSocket> ConnectLspAsync(CancellationToken cancellationToken);
}

/// <summary>A <c>host.start</c> <c>mode: testServer</c> request.</summary>
/// <param name="Settings">In-memory configuration overrides, such as <c>Workspace:Root</c> and <c>Designer:*</c>.</param>
/// <param name="Seams">
/// The builtin services the host's evaluation engines get, and the fake <c>TimeProvider</c> (with any
/// <c>services.autoAdvanceMs</c> already set as its <c>AutoAdvanceAmount</c>, D-44 (c)).
/// </param>
/// <param name="WebRootPath">The static-file root, or <see langword="null"/> for the host project's <c>wwwroot</c>.</param>
/// <param name="TestBuiltins">
/// <c>services.customBuiltins</c> (D-17 (b), D-44 (c)): registered and declared in every evaluation engine the host
/// builds, through an <c>EvalEngineCustomization</c>.
/// </param>
/// <param name="Probe">Records test builtin entries; required when <paramref name="TestBuiltins"/> is non-empty.</param>
public sealed record DesignerHostSpec(
    IReadOnlyDictionary<string, string?> Settings,
    ServiceSeams Seams,
    string? WebRootPath = null,
    IReadOnlyList<TestBuiltinSpec>? TestBuiltins = null,
    Drivers.TestBuiltinProbe? Probe = null);

/// <summary>
/// A built engine (<c>RegoEngine</c>) on the product side. <see cref="IDisposable.Dispose"/> drops the bridge's
/// reference to it; the product engine itself is not disposable.
/// </summary>
public interface IProductEngine : IDisposable
{
    /// <summary>Gets <c>RegoEngine.DefaultRegoVersion</c>, such as <c>V2</c>.</summary>
    string DefaultRegoVersion { get; }

    /// <summary>Gets the builtin names of the resolved capabilities profile.</summary>
    IReadOnlyList<string> Profile { get; }

    /// <summary>Gets the builtins the compiled policy calls.</summary>
    IReadOnlyList<string> RequiredBuiltins { get; }

    /// <summary>Gets the compiler stages that ran.</summary>
    IReadOnlyList<string> Stages { get; }

    /// <summary>Gets the evaluations still running; each holds a <c>rego.eval</c> span and a dedicated thread.</summary>
    int RunningEvaluations { get; }

    /// <summary>
    /// Gets the clock the engine's <c>BuiltinServices</c> holds, the only clock the product's evaluator reads
    /// (D-16): the case's <c>ScriptedClock</c>, never <c>SystemClock.Instance</c>.
    /// </summary>
    NodaTime.IClock ServicesClock { get; }

    /// <summary>
    /// Gets the outbound HTTP handler the engine's <c>BuiltinServices</c> holds, the one <c>http.send</c> will use:
    /// the <c>services.http</c> stub's or scripted handler, or <see langword="null"/> when outbound HTTP is off.
    /// </summary>
    HttpMessageHandler? ServicesHttp { get; }

    /// <summary>Gets a value indicating whether the <c>RegoEngine</c> is still reachable (a weak reference).</summary>
    bool EngineAlive { get; }

    /// <summary>Prepares <paramref name="query"/> once for <c>engine.evalMany</c>; the result is safe to evaluate concurrently.</summary>
    /// <param name="query">The query text.</param>
    /// <param name="error">The first compile error when the query does not prepare.</param>
    /// <returns>The prepared query, or <see langword="null"/> with <paramref name="error"/> set.</returns>
    IProductQuery? Prepare(string query, out ProductError? error);

    /// <summary>Prepares <see cref="EvalSpec.Query"/> and evaluates it <see cref="EvalSpec.Repeat"/> times.</summary>
    /// <remarks>
    /// Evaluations of one engine run one at a time so <see cref="EvalOutcome.BuiltinCalls"/> is exact; this is a limit
    /// of the bridge, not of the product. <c>engine.evalMany</c> must not be built on this method.
    /// </remarks>
    Task<EvalOutcome> EvaluateAsync(EvalSpec spec, CancellationToken cancellationToken);
}

/// <summary>An <c>engine.build</c> request.</summary>
/// <param name="Modules">The modules.</param>
/// <param name="RegoVersion">The baseline Rego version as given; the product rejects anything but 1 and 2.</param>
/// <param name="Capabilities"><c>supported</c>, <c>v1.23.0</c>, or capabilities JSON; <see langword="null"/> for <c>supported</c>.</param>
/// <param name="Data">Data documents in <c>AddData</c> order.</param>
/// <param name="Bundles">Full paths of bundle directories or <c>.tar.gz</c> files.</param>
/// <param name="Schemas">Schema JSON by reference.</param>
/// <param name="Seams">The deterministic services the builtins run against.</param>
/// <param name="TestBuiltins">The <c>customBuiltins</c> to register and declare (D-17 (b)); none when <see langword="null"/>.</param>
/// <param name="Probe">Records the entries into <paramref name="TestBuiltins"/>; required when there are any.</param>
public sealed record EngineSpec(
    IReadOnlyList<ModuleSource> Modules,
    int RegoVersion,
    string? Capabilities,
    IReadOnlyList<DataMount> Data,
    IReadOnlyList<string> Bundles,
    IReadOnlyList<KeyValuePair<string, string>> Schemas,
    ServiceSeams Seams,
    IReadOnlyList<TestBuiltinSpec>? TestBuiltins = null,
    Drivers.TestBuiltinProbe? Probe = null);

/// <summary>One <c>AddData</c> call.</summary>
/// <param name="Json">The document.</param>
/// <param name="Path">The mount path (<c>a/b</c>), or <see langword="null"/> for the root of <c>data</c>.</param>
public sealed record DataMount(string Json, string? Path);

/// <summary>The outcome of a build.</summary>
/// <param name="Engine">The engine, or <see langword="null"/> when the build failed.</param>
/// <param name="Errors">Why the build failed.</param>
/// <param name="Profile">The builtin names of the capabilities profile the build used.</param>
/// <param name="MissingBuiltins">Builtins the profile names that the registry lacks (<c>opanet_missing_builtins</c>).</param>
public sealed record EngineBuildOutcome(IProductEngine? Engine, IReadOnlyList<ProductError> Errors, IReadOnlyList<string> Profile, IReadOnlyList<string> MissingBuiltins);

/// <summary>An <c>engine.eval</c> request (<c>EvalOptions</c> and the input).</summary>
/// <param name="Query">The query.</param>
/// <param name="InputJson">The input document, or <see langword="null"/> to leave <c>input</c> undefined.</param>
/// <param name="Trace"><c>off</c>, <c>notes</c> or <c>full</c>.</param>
/// <param name="Timeout"><c>EvalOptions.Timeout</c>.</param>
/// <param name="Now"><c>EvalOptions.Now</c>.</param>
/// <param name="Seed"><c>EvalOptions.Seed</c>.</param>
/// <param name="StrictBuiltinErrors"><c>EvalOptions.StrictBuiltinErrors</c>.</param>
/// <param name="Metrics"><c>EvalOptions.Metrics</c>.</param>
/// <param name="Repeat">How many evaluations of the one prepared query; the outcome is the last one's.</param>
public sealed record EvalSpec(
    string Query,
    string? InputJson,
    string Trace,
    TimeSpan? Timeout,
    DateTimeOffset? Now,
    int? Seed,
    bool StrictBuiltinErrors,
    bool Metrics,
    int Repeat);

/// <summary>The outcome of the last evaluation.</summary>
/// <param name="ResultsJson">Each result row as <c>{ "expressions": [...], "bindings": {...} }</c>.</param>
/// <param name="Error">The compile or evaluation error, or <see langword="null"/>.</param>
/// <param name="TraceJson">The trace events as a JSON array, or <see langword="null"/> when tracing was off.</param>
/// <param name="MetricsJson">The metrics as a JSON object, or <see langword="null"/> when not requested.</param>
/// <param name="BuiltinCalls">Calls per builtin name during the last evaluation.</param>
/// <param name="DurationMs">How long the last evaluation took; reported only, never asserted.</param>
/// <param name="Query">The prepared query's text (<c>PreparedQuery.Query</c>), or <see langword="null"/> when it did not prepare.</param>
public sealed record EvalOutcome(
    IReadOnlyList<string> ResultsJson,
    ProductError? Error,
    string? TraceJson,
    string? MetricsJson,
    IReadOnlyDictionary<string, long> BuiltinCalls,
    double DurationMs,
    string? Query = null);

/// <summary>A module by file name.</summary>
/// <param name="Path">The module's file name, as diagnostics report it.</param>
/// <param name="Text">The Rego source.</param>
public sealed record ModuleSource(string Path, string Text);

/// <summary>A <c>syntax.parse</c> request.</summary>
/// <param name="Source">The module.</param>
/// <param name="RegoVersion">The baseline Rego version, 1 or 2.</param>
/// <param name="IncludeLocations">Whether the AST JSON carries node locations.</param>
/// <param name="IncludeComments">Whether the AST JSON carries the module's comments.</param>
public sealed record ParseSpec(ModuleSource Source, int RegoVersion, bool IncludeLocations, bool IncludeComments);

/// <summary>The outcome of a parse.</summary>
/// <param name="Errors">Parse and lowering errors.</param>
/// <param name="AstJson">The AST as <c>opa parse --format json</c> writes it, or <see langword="null"/> on errors.</param>
/// <param name="RoundTripEqual">Whether printing the lossless tree gives back the input.</param>
/// <param name="ErrorNodeCount">The error nodes in the lossless tree.</param>
public sealed record ParseOutcome(IReadOnlyList<ProductError> Errors, string? AstJson, bool RoundTripEqual, int ErrorNodeCount);

/// <summary>A <c>syntax.format</c> request.</summary>
/// <param name="Source">The module.</param>
/// <param name="RegoVersion">The baseline Rego version, 1 or 2.</param>
/// <param name="StartLine">The first 1-based line of a range format, or <see langword="null"/> for the whole module.</param>
/// <param name="EndLine">The last 1-based line of a range format.</param>
public sealed record FormatSpec(ModuleSource Source, int RegoVersion, int? StartLine = null, int? EndLine = null);

/// <summary>The outcome of a format.</summary>
/// <param name="Formatted">The formatted text; the input when it does not parse.</param>
/// <param name="Idempotent">Whether formatting <paramref name="Formatted"/> again gives it back.</param>
/// <param name="Errors">The parse errors that kept the input unformatted.</param>
public sealed record FormatOutcome(string Formatted, bool Idempotent, IReadOnlyList<ProductError> Errors);

/// <summary>A <c>compile.check</c> request.</summary>
/// <param name="Modules">The modules.</param>
/// <param name="RegoVersion">The baseline Rego version, 1 or 2.</param>
/// <param name="Capabilities">
/// <c>supported</c>, <c>v1.23.0</c>, or the JSON text of a capabilities file; <see langword="null"/> for <c>supported</c>.
/// </param>
/// <param name="Schemas">Schema JSON by reference (<c>input</c>, <c>user</c>, <c>schema.kube.pod</c>).</param>
/// <param name="PrintStatements">Whether <c>print</c> calls are kept.</param>
/// <param name="StopAfter">A stage to stop after, or <see langword="null"/>.</param>
/// <param name="Query">A query to compile against the modules, or <see langword="null"/>.</param>
public sealed record CompileSpec(
    IReadOnlyList<ModuleSource> Modules,
    int RegoVersion,
    string? Capabilities,
    IReadOnlyList<KeyValuePair<string, string>> Schemas,
    bool PrintStatements,
    string? StopAfter,
    string? Query);

/// <summary>The outcome of a compilation.</summary>
/// <param name="Errors">Parse, schema and compile errors, sorted as upstream sorts them.</param>
/// <param name="RequiredBuiltins">The builtins the modules call (<c>BuildRequiredCapabilities</c>).</param>
/// <param name="Stages">The compiler stages that ran, in order.</param>
public sealed record CompileOutcome(IReadOnlyList<ProductError> Errors, IReadOnlyList<string> RequiredBuiltins, IReadOnlyList<string> Stages);

/// <summary>A <c>cli.run</c> request (<c>CliRunContext</c>).</summary>
/// <param name="Args">The command line, without the program name.</param>
/// <param name="WorkingDirectory">
/// The folder a <c>PhysicalFileSystemView</c> resolves paths against, or <see langword="null"/> for an
/// <c>InMemoryFileSystemView</c> holding <paramref name="MemoryFiles"/>.
/// </param>
/// <param name="MemoryFiles">The in-memory files by path; used only without <paramref name="WorkingDirectory"/>.</param>
/// <param name="Stdin">The standard input, or <see langword="null"/> for none.</param>
/// <param name="Environment">The run's environment; never the process environment.</param>
/// <param name="Seams">The builtin services and the <c>TimeProvider</c> of the run.</param>
/// <param name="TestBuiltins">The <c>customBuiltins</c> to register through <c>IBuiltinRegistryBuilder</c>; none when <see langword="null"/>.</param>
/// <param name="Probe">Records the entries into <paramref name="TestBuiltins"/>; required when there are any.</param>
/// <param name="Cancellation">Cancels the run.</param>
/// <param name="Console">
/// The console a background run (<c>cli.start</c>) writes to, readable while it runs; a fresh <c>StringConsole</c>
/// when <see langword="null"/>. The outcome's output is read from it either way.
/// </param>
public sealed record CliSpec(
    IReadOnlyList<string> Args,
    string? WorkingDirectory,
    IReadOnlyList<KeyValuePair<string, string>>? MemoryFiles,
    string? Stdin,
    IReadOnlyDictionary<string, string> Environment,
    ServiceSeams Seams,
    IReadOnlyList<TestBuiltinSpec>? TestBuiltins = null,
    Drivers.TestBuiltinProbe? Probe = null,
    CancellationToken Cancellation = default,
    SynchronizedConsole? Console = null);

/// <summary>The outcome of a command.</summary>
/// <param name="ExitCode">The exit code <c>CliApp.Run</c> returned.</param>
/// <param name="Stdout">Everything written to standard output.</param>
/// <param name="Stderr">Everything written to standard error.</param>
public sealed record CliOutcome(int ExitCode, string Stdout, string Stderr);

/// <summary>A <c>bundle.write</c> of a workspace folder.</summary>
/// <param name="Source">The full path of the bundle folder.</param>
/// <param name="Output">The full path of the folder or archive to write.</param>
/// <param name="Directory">Whether to write a folder (<c>WriteDirectory</c>) rather than a <c>.tar.gz</c> (<c>Write</c>).</param>
public sealed record BundlePackSpec(string Source, string Output, bool Directory);

/// <summary>The outcome of a pack.</summary>
/// <param name="Entries">The paths <c>BundleWriter.ToEntries</c> wrote, in ordinal order.</param>
/// <param name="Error">Why <c>BundleReader</c> or <c>BundleWriter</c> rejected the folder, or <see langword="null"/>.</param>
public sealed record BundlePackOutcome(IReadOnlyList<string> Entries, ProductError? Error);

/// <summary>A <c>bundle.write</c> of <c>files</c> and <c>manifest</c>.</summary>
/// <param name="Files">The bundle files and their bytes; the manifest is the <c>.manifest</c> file.</param>
/// <param name="Output">The full path of the folder or archive to write.</param>
/// <param name="Directory">Whether to write a folder (<c>WriteDirectory</c>) rather than a <c>.tar.gz</c> (<c>Write</c>).</param>
public sealed record BundleFilesSpec(IReadOnlyList<KeyValuePair<string, byte[]>> Files, string Output, bool Directory);

/// <summary>The outcome of a <see cref="IProductHost.WriteBundleFiles"/>.</summary>
/// <param name="Entries">The paths <c>BundleWriter</c> wrote, in ordinal order; empty when it wrote nothing.</param>
/// <param name="Fallback">
/// Why <c>BundleWriter</c> was not used (the reader's error, or a file the writer would not keep), so the caller
/// writes the files as given; <see langword="null"/> when the product wrote the bundle.
/// </param>
/// <param name="Error">Why <c>BundleWriter</c> failed to write a bundle it accepted, or <see langword="null"/>.</param>
public sealed record BundleFilesOutcome(IReadOnlyList<string> Entries, string? Fallback, ProductError? Error);

/// <summary>A <c>bundle.read</c> request.</summary>
/// <param name="Path">The full path of a bundle folder or <c>.tar.gz</c>.</param>
/// <param name="RegoVersion">The default Rego version for modules the manifest does not version, 1 or 2.</param>
public sealed record BundleReadSpec(string Path, int RegoVersion);

/// <summary>The outcome of a read.</summary>
/// <param name="Error">The <c>RegoBundleException</c> or the first <c>RegoCompileException</c> error, or <see langword="null"/>.</param>
/// <param name="ManifestJson">The manifest as <c>{ revision, roots, rego_version?, file_rego_versions?, metadata? }</c>, or <see langword="null"/> on error.</param>
/// <param name="DataJson">The bundle's merged data, or <see langword="null"/> on error.</param>
/// <param name="Modules">The module paths, in the order the bundle holds them.</param>
public sealed record BundleReadOutcome(ProductError? Error, string? ManifestJson, string? DataJson, IReadOnlyList<string> Modules);

/// <summary>A <c>conformance.run</c> request.</summary>
/// <param name="Source">The case set in lower case: <c>corpus</c>, <c>compilecases</c>, <c>scheduler</c>, <c>authz</c> or <c>integration</c>.</param>
/// <param name="Categories">Corpus directory names (the first segment of a case's file); every case under each one runs.</param>
/// <param name="Cases">Case ids (<c>file#note</c>) to run.</param>
/// <param name="All">Whether every case of <paramref name="Source"/> runs.</param>
/// <param name="IgnoreExclusions">Whether excluded cases run as well.</param>
/// <param name="Now">The clock the cases must see, or <see langword="null"/> for the corpus clock.</param>
/// <param name="Cancellation">Stops the run between two cases.</param>
public sealed record ConformanceRunSpec(
    string Source,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Cases,
    bool All,
    bool IgnoreExclusions,
    DateTimeOffset? Now,
    CancellationToken Cancellation);

/// <summary>The outcome of a <see cref="IProductHost.RunConformance"/>, the <c>ConformanceSummary</c> counts and every case's outcome.</summary>
/// <param name="Error">Why nothing ran (a source that is not vendored, an unknown category or case id), or <see langword="null"/>.</param>
/// <param name="UnsupportedParameter">The step parameter the target cannot honour (<c>now</c>), or <see langword="null"/>.</param>
/// <param name="FileCount"><c>ConformanceSummary.FileCount</c>.</param>
/// <param name="CaseCount"><c>ConformanceSummary.CaseCount</c>.</param>
/// <param name="Pass"><c>ConformanceSummary.PassCount</c>.</param>
/// <param name="Fail"><c>ConformanceSummary.FailCount</c>.</param>
/// <param name="Inconclusive"><c>ConformanceSummary.InconclusiveCount</c>.</param>
/// <param name="Excluded"><c>ConformanceSummary.ExcludedCount</c>.</param>
/// <param name="Skipped"><c>ConformanceSummary.SkippedCount</c>.</param>
/// <param name="Unsupported"><c>ConformanceSummary.UnsupportedCount</c>.</param>
/// <param name="ErrorTextCases"><c>ConformanceSummary.ErrorTextCaseCount</c>.</param>
/// <param name="ErrorTextPass"><c>ConformanceSummary.ErrorTextPassCount</c>.</param>
/// <param name="Results">One result per case run, in corpus order.</param>
public sealed record ConformanceRunOutcome(
    string? Error,
    string? UnsupportedParameter,
    int FileCount,
    int CaseCount,
    int Pass,
    int Fail,
    int Inconclusive,
    int Excluded,
    int Skipped,
    int Unsupported,
    int ErrorTextCases,
    int ErrorTextPass,
    IReadOnlyList<ConformanceCaseResult> Results)
{
    /// <summary>Returns an outcome where nothing ran.</summary>
    /// <param name="error">Why.</param>
    /// <param name="unsupportedParameter">The parameter the target cannot honour, if that is why.</param>
    public static ConformanceRunOutcome Rejected(string? error, string? unsupportedParameter = null) =>
        new(error, unsupportedParameter, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, []);
}

/// <summary>One case's <c>ConformanceOutcome</c>.</summary>
/// <param name="Id">The case id, <c>file#note</c>.</param>
/// <param name="Kind">The <c>ConformanceOutcomeKind</c> in lower case: <c>passed</c>, <c>failed</c>, <c>excluded</c>, <c>unsupported</c>, <c>inconclusive</c> or <c>skipped</c>.</param>
/// <param name="Message">The failure text or reason (<c>unsupported_builtin: &lt;name&gt;</c>, naming only the first), or <see langword="null"/> when passed.</param>
/// <param name="MissingBuiltins">
/// Every builtin the case references that the facade does not support, in ordinal order, when <paramref name="Kind"/> is
/// <c>unsupported</c>; empty otherwise.
/// </param>
public sealed record ConformanceCaseResult(string Id, string Kind, string? Message, IReadOnlyList<string> MissingBuiltins);

/// <summary>A <c>fuzz.run</c> request.</summary>
/// <param name="Target">The fuzz target name (<c>parser</c>, <c>compiler</c>, <c>evaluator</c>, <c>json</c>, <c>hostApi</c>, ...).</param>
/// <param name="Seed">The seed of the driver-owned <see cref="Random"/>.</param>
/// <param name="Budget">The number of generated inputs; ignored by a replay.</param>
/// <param name="SeedsPath">The target's <c>seeds.txt</c>, or <see langword="null"/> for the generator alone.</param>
/// <param name="Replay">The regression input files to replay in order, or <see langword="null"/> for a seeded run.</param>
/// <param name="Host">The started designer host's client for <c>hostApi</c>, or <see langword="null"/>.</param>
/// <param name="Cancellation">Stops the run between two inputs.</param>
public sealed record FuzzRunSpec(
    string Target,
    int Seed,
    int Budget,
    string? SeedsPath,
    IReadOnlyList<string>? Replay,
    HttpClient? Host,
    CancellationToken Cancellation);

/// <summary>The outcome of a <see cref="IProductHost.RunFuzz"/>, the <c>FuzzReport</c> counts and findings.</summary>
/// <param name="Error">Why nothing ran (no registered target, no host for <c>hostApi</c>), or <see langword="null"/>.</param>
/// <param name="Iterations">The inputs executed.</param>
/// <param name="Crashes">The inputs that crashed.</param>
/// <param name="Timeouts">The inputs whose watchdog expired.</param>
/// <param name="Findings">One per crash or timeout, in iteration order.</param>
/// <param name="InputSha256">The SHA-256 of the executed input sequence.</param>
public sealed record FuzzRunOutcome(
    string? Error,
    int Iterations,
    int Crashes,
    int Timeouts,
    IReadOnlyList<FuzzRunFinding> Findings,
    string InputSha256)
{
    /// <summary>
    /// Gets the outcome of each executed input, in order: <c>ok</c>, <c>error:&lt;code&gt;</c>, <c>crash</c> or
    /// <c>timeout</c> (the <c>expectedOutcome</c> vocabulary of a regression's <c>.meta.json</c>, Stage 6.4).
    /// </summary>
    public IReadOnlyList<string> Outcomes { get; init; } = [];

    /// <summary>Returns an outcome where nothing ran.</summary>
    /// <param name="error">Why.</param>
    public static FuzzRunOutcome Rejected(string error) => new(error, 0, 0, 0, [], string.Empty);
}

/// <summary>One <c>FuzzFinding</c>.</summary>
/// <param name="Iteration">The zero-based iteration that produced it.</param>
/// <param name="Kind"><c>crash</c> or <c>timeout</c>.</param>
/// <param name="ExceptionType">The full name of the escaped exception, or <see langword="null"/> for a timeout.</param>
/// <param name="Message">The exception message, or <see langword="null"/>.</param>
/// <param name="Input">The input text.</param>
/// <param name="InputBytes">The input's WTF-8 bytes, lone surrogates kept.</param>
public sealed record FuzzRunFinding(int Iteration, string Kind, string? ExceptionType, string? Message, string Input, byte[] InputBytes);
