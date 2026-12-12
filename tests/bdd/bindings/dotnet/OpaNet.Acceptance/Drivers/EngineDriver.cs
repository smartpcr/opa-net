// -----------------------------------------------------------------------
// <copyright file="EngineDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>engine.build</c>, <c>engine.eval</c>, <c>engine.inspect</c> and <c>engine.dispose</c> over the embedding facade
/// (<c>RegoEngineBuilder</c>, <c>RegoEngine</c>, <c>PreparedQuery</c>; architecture 2.6). Build and evaluation errors
/// are capture data; an option the facade cannot honour fails the step (F-13).
/// </summary>
public sealed partial class EngineDriver : AcceptanceDriver
{
    /// <summary>The product stage that owns the embedding options the facade does not take yet.</summary>
    public const string OptionsOwner = "PG-17";

    /// <summary>The plug-in packages the builder always registers; <c>builtinPackages</c> must name all of them.</summary>
    public static readonly IReadOnlySet<string> BuiltinPackages = new HashSet<string>(["crypto", "net", "graphql", "jsonschema"], StringComparer.Ordinal);

    /// <summary>How long <c>engine.dispose</c> waits for activities and threads to settle when the step has no <c>timeoutSec</c>.</summary>
    public static readonly TimeSpan DefaultSettle = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan SettlePoll = TimeSpan.FromMilliseconds(50);

    // services keys that need a TimeProvider seam the facade does not have (D-17 (d)).
    private static readonly string[] TimeSeamKeys = ["timeProvider", "autoAdvance", "autoAdvanceMs", "advanceTimeMs"];

    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="EngineDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services; <c>engine.build</c> builds its own from <c>services</c>.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public EngineDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>
    /// Runs <c>engine.build</c>; a rebuild under the same name that builds replaces and disposes the previous engine,
    /// and one that fails leaves a previously built engine in place.
    /// </summary>
    /// <returns>The capture: <c>ok, name, errors, errorCount, profile, missingBuiltins</c>.</returns>
    public OrderedMap Build(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        step.Unsupported("printStatements", OptionsOwner)
            .Unsupported("interQueryCache", OptionsOwner)
            .Unsupported("strict", CompileDriver.UnsupportedOwner)
            .Unsupported("unsafeBuiltins", CompileDriver.UnsupportedOwner);
        if (step.TextList("builtinPackages") is { } packages)
        {
            if (packages.FirstOrDefault(p => !BuiltinPackages.Contains(p)) is { } unknown)
            {
                throw step.Fail($"parameter 'builtinPackages': unknown package '{unknown}'; expected {string.Join(", ", BuiltinPackages)}");
            }

            // The builder always registers all four packages; a narrower list would run with builtins it excludes.
            if (!BuiltinPackages.SetEquals(packages))
            {
                throw HandlerErrors.Unsupported(step.Action, "builtinPackages", OptionsOwner);
            }
        }

        var testBuiltins = step.TestBuiltins("customBuiltins");

        // BuiltinServices takes a NodaTime clock only and EvalOptions.Timeout runs on a real CancelAfter: the facade
        // has no TimeProvider seam to hand a fake one to (PG-17, D-17 (d)).
        var rawServices = step.Map("services");
        if (rawServices is not null && TimeSeamKeys.FirstOrDefault(k => rawServices.Keys.Contains(k, StringComparer.Ordinal)) is { } timeKey)
        {
            throw HandlerErrors.Unsupported(step.Action, "services." + timeKey, OptionsOwner);
        }

        var services = ServicesSpec.Parse(rawServices, $"{step.Action}.services");

        var name = step.Text("name") ?? "default";
        var modules = this.ReadModules(step);
        List<string> bundles = [.. (step.TextList("bundles") ?? []).Select(path => this.ExistingPath(step, "bundles", path))];

        // The facade always type-checks METADATA annotations, while the catalog default is false. Absent or false
        // therefore asks for something the facade cannot do, but only modules that carry annotations would notice.
        if (step.Bool("typeCheckAnnotations") != true && HasAnnotations(modules, bundles))
        {
            throw HandlerErrors.Unsupported(step.Action, "typeCheckAnnotations", OptionsOwner);
        }

        var probe = testBuiltins.Count > 0
            ? new TestBuiltinProbe(testBuiltins.Select(b => b.Name), testBuiltins.Where(b => b.Behavior == TestBuiltinSpec.Block).Select(b => b.Name))
            : null;
        var spec = new EngineSpec(
            modules,
            step.Int32("regoVersion") ?? 2,
            this.ReadCapabilities(step),
            this.ReadData(step),
            bundles,
            this.ReadSchemas(step),
            ServiceSeams.From(services, stub => HttpStubDriver.ClientHandler(this.Case, stub)),
            testBuiltins,
            probe);
        // Taken before the build, so a rego.compile activity the build leaves running is counted too.
        var leftBehind = LeftBehindProbe.Start();
        EngineBuildOutcome outcome;
        using (this.Case.StartTrace(step.Action))
        {
            outcome = this.product.BuildEngine(spec);
        }

        var key = EngineEntry.KeyOf(name);
        var capture = CaptureBuilder.For(step.Action)
            .Set("ok", outcome.Errors.Count == 0)
            .Set("name", name)
            .Errors(outcome.Errors)
            .Set("errorCount", (long)outcome.Errors.Count)
            .Set("profile", outcome.Profile.Cast<object?>().ToList())
            .Set("missingBuiltins", outcome.MissingBuiltins.Cast<object?>().ToList())
            .Build();

        // A host swaps in a new engine only once it builds: a failed rebuild leaves the engine already serving that
        // name in place, as a write transaction that never commits leaves the store unchanged (STO-006).
        if (outcome.Engine is null && this.Case.Items.TryGetValue(key, out var serving) && serving is EngineEntry { Engine: not null })
        {
            return capture;
        }

        var version = 1;
        if (this.Case.Items.TryRemove(key, out var previous) && previous is EngineEntry old)
        {
            version = old.Version + 1;
            this.Case.Resources.Remove(old);
            old.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        var options = new OrderedMap();
        options.Set("name", name);
        options.Set("version", (long)version);
        options.Set("defaultRegoVersion", outcome.Engine?.DefaultRegoVersion);
        options.Set("capabilities", step.Text("capabilities") ?? "supported");
        options.Set("modules", modules.Select(m => (object?)Map(("name", m.Path), ("text", m.Text))).ToList());
        options.Set("dataMounts", (long)spec.Data.Count);
        options.Set("bundles", step.TextList("bundles")?.Cast<object?>().ToList() ?? []);

        var entry = new EngineEntry(name, version, outcome.Engine, outcome.Errors, spec.Seams, options, leftBehind, probe);
        this.Case.Items[key] = entry;
        if (entry.Engine is not null)
        {
            this.Case.Resources.Push($"engine {name}", entry, () => entry.StillRunning);
        }

        return capture;
    }

    /// <summary>Runs <c>engine.eval</c>: prepares the query and evaluates it <c>repeat</c> times.</summary>
    /// <returns>The capture: the catalog's twelve keys.</returns>
    public OrderedMap Eval(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var entry = this.Entry(step);
        var engine = entry.Engine
            ?? throw step.Fail($"engine '{entry.Name}' did not build: {string.Join("; ", entry.BuildErrors.Select(e => e.Message))}");
        var cancelOn = step.Text("cancelWhenBuiltinEntered");
        if (cancelOn is not null && entry.Probe?.Contains(cancelOn) != true)
        {
            throw step.Fail($"parameter 'cancelWhenBuiltinEntered': '{cancelOn}' is not a test builtin of engine '{entry.Name}'; register it in engine.build customBuiltins");
        }
        var spec = new EvalSpec(
            step.RequiredText("query"),
            this.ReadInput(step),
            ReadTrace(step),
            step.Integer("timeoutMs") is { } timeout ? TimeSpan.FromMilliseconds(timeout) : null,
            // Exact formats only, as for services.clock: a free-form parse would fill a partial value from the real
            // calendar and the local offset (HC-8).
            step.Text("now") is { } now ? ServicesSpec.Instant(now, $"{step.Action}.now") : null,
            step.Int32("seed"),
            step.Bool("strictBuiltinErrors") ?? false,
            step.Bool("metrics") ?? false,
            step.Int32("repeat") is { } repeat and > 0 ? repeat : step.Has("repeat") ? throw step.Fail("parameter 'repeat' must be at least 1") : 1);

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(step.Request.Cancellation);
        if (step.Integer("cancelAfterMs") is { } after)
        {
            if (after <= 0)
            {
                cancel.Cancel();
            }
            else
            {
                cancel.CancelAfter(TimeSpan.FromMilliseconds(after));
            }
        }

        EvalOutcome outcome;
        using (this.Case.StartTrace(step.Action))
        {
            outcome = EvaluateCancellable(engine, spec, cancel, entry.Probe, cancelOn);
        }

        if (step.Request.Cancellation.IsCancellationRequested)
        {
            throw HandlerErrors.TimedOut(step.Request, "engine.eval");
        }

        var results = outcome.ResultsJson.Select(JsonText.Read).ToList();
        // Off means no trace at all (OPA's nil Explanation), not an empty one (BLT-039).
        var trace = outcome.TraceJson is { } traceJson ? (List<object?>)JsonText.Read(traceJson)! : null;
        var traceCounts = new OrderedMap();
        foreach (var group in (trace ?? []).OfType<OrderedMap>().GroupBy(e => (string)e.Value("op")!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            traceCounts.Set(group.Key, (long)group.Count());
        }

        var counts = new Dictionary<string, long>(outcome.BuiltinCalls, StringComparer.Ordinal);
        foreach (var testBuiltin in entry.Probe?.Names ?? [])
        {
            // A test builtin the evaluation never reached is reported as 0, so a short-circuit is assertable.
            counts.TryAdd(testBuiltin, 0L);
        }

        var calls = new OrderedMap();
        foreach (var (builtin, count) in counts.OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            calls.Set(builtin, count);
        }

        var capture = CaptureBuilder.For(step.Action)
            .Set("defined", outcome.Error is null && results.Count > 0)
            .Set("value", results is [OrderedMap { } only] && only.Value("expressions") is List<object?> { Count: 1 } expressions ? expressions[0] : null)
            .Set("results", results)
            .Set("resultCount", (long)results.Count)
            .Set("error", null)
            .Set("trace", trace)
            .Set("metrics", outcome.MetricsJson is { } metrics ? JsonText.Read(metrics) : null)
            // The product erases print() at compile time and the facade has no printStatements switch (PG-17, D-16).
            .Set("printOutput", new List<object?>())
            .Set("durationMs", outcome.DurationMs)
            .Set("traceCounts", traceCounts)
            .Set("builtinCalls", calls)

            // OpaNet has no nondeterministic-builtin cache (OPA's NDBuiltinCache); nothing is ever cached.
            .Set("ndCacheEntries", 0L)
            .Set("query", outcome.Query);
        if (outcome.Error is { } error)
        {
            capture.Error(error);
        }

        return capture.Build();
    }

    /// <summary>Runs <c>engine.inspect</c> for <c>options</c>, <c>profile</c>, <c>requiredCapabilities</c> or <c>stages</c>.</summary>
    /// <returns>The facts asked for.</returns>
    public OrderedMap Inspect(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var entry = this.Entry(step);
        var what = step.RequiredText("what");
        if (what == "options")
        {
            return entry.Options;
        }

        var engine = entry.Engine
            ?? throw step.Fail($"engine '{entry.Name}' did not build; only 'what: options' can be inspected");
        return what switch
        {
            "profile" => Map(("profile", engine.Profile.Cast<object?>().ToList()), ("count", (long)engine.Profile.Count)),
            "requiredCapabilities" => Map(("builtins", engine.RequiredBuiltins.Cast<object?>().ToList())),
            "stages" => Map(("stages", engine.Stages.Cast<object?>().ToList())),
            // The product stage whose cases first reach annotations or ruleIndex implements them (D-17 (c), HD-10).
            "annotations" or "ruleIndex" => throw step.Fail($"'what: {what}' is not supported by OpaNet yet"),
            _ => throw step.Fail($"parameter 'what': unknown value '{what}'; expected one of annotations, ruleIndex, requiredCapabilities, options, profile, stages"),
        };
    }

    /// <summary>
    /// Runs <c>engine.dispose</c>: takes the engine off the case, releases it and, with <c>collect</c>, forces a full
    /// collection and reports whether the <c>RegoEngine</c> became unreachable. It then reports what the product left
    /// behind (<see cref="LeftBehindProbe"/>): <c>liveActivities</c>, the <c>OpaNet.Rego</c> activities started since
    /// <c>engine.build</c> that have not stopped, and <c>threadDelta</c>, the threads in use (idle thread-pool workers
    /// and the evaluator's parked workers excluded) minus their count at
    /// <c>engine.build</c>. Both are polled until no activity is live and the delta is at most 0, for up to 90% of the
    /// step's <c>timeoutSec</c> (<see cref="DefaultSettle"/> without one); the last sample is reported.
    /// </summary>
    /// <returns>The capture: <c>disposed, unreachable, liveActivities, threadDelta</c>.</returns>
    public OrderedMap Dispose(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var entry = this.Entry(step);
        this.Case.Items.TryRemove(EngineEntry.KeyOf(entry.Name), out _);
        this.Case.Resources.Remove(entry);
        entry.DisposeAsync().AsTask().GetAwaiter().GetResult();
        if (step.Bool("collect") ?? true)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        var settle = Stopwatch.StartNew();
        var budget = SettleBudget(step);
        int liveActivities;
        int threadDelta;
        while (true)
        {
            liveActivities = entry.LeftBehind.LiveActivities;
            threadDelta = entry.LeftBehind.ThreadDelta;
            if ((liveActivities == 0 && threadDelta <= 0) || settle.Elapsed >= budget)
            {
                break;
            }

            if (step.Request.Cancellation.WaitHandle.WaitOne(SettlePoll))
            {
                throw HandlerErrors.TimedOut(step.Request, "engine.dispose");
            }
        }

        return CaptureBuilder.For(step.Action)
            .Set("disposed", true)
            .Set("unreachable", entry.Engine is null || !entry.Engine.EngineAlive)
            .Set("liveActivities", (long)liveActivities)
            .Set("threadDelta", (long)threadDelta)
            .Build();
    }

    // cancelWhenBuiltinEntered: the evaluation's own source is cancelled once the builtin is entered during this
    // evaluation; the step's timeoutSec (linked into cancel) bounds the wait for that entry.
    private static EvalOutcome EvaluateCancellable(IProductEngine engine, EvalSpec spec, CancellationTokenSource cancel, TestBuiltinProbe? probe, string? cancelOn)
    {
        if (probe is null || cancelOn is null)
        {
            return engine.EvaluateAsync(spec, cancel.Token).GetAwaiter().GetResult();
        }

        using var stopWatching = new CancellationTokenSource();
        var watcher = probe.WhenEntered(cancelOn, probe.Entries(cancelOn), stopWatching.Token).ContinueWith(
            entered =>
            {
                if (entered.IsCompletedSuccessfully)
                {
                    cancel.Cancel();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
        try
        {
            return engine.EvaluateAsync(spec, cancel.Token).GetAwaiter().GetResult();
        }
        finally
        {
            // Stopped and awaited before the caller disposes cancel.
            stopWatching.Cancel();
            watcher.GetAwaiter().GetResult();
        }
    }

    // timeoutSec is a runtime key (StepReader.RuntimeKeys); the 10% margin leaves the runtime's own deadline unhit.
    private static TimeSpan SettleBudget(StepReader step) => step.Request.Step?.Value("timeoutSec") switch
    {
        long seconds => TimeSpan.FromSeconds(Math.Max(0, seconds * 0.9)),
        int seconds => TimeSpan.FromSeconds(Math.Max(0, seconds * 0.9)),
        double seconds => TimeSpan.FromSeconds(Math.Max(0, seconds * 0.9)),
        _ => DefaultSettle,
    };

    private static bool HasAnnotations(List<ModuleSource> modules, List<string> bundles) =>
        modules.Any(m => MetadataComment().IsMatch(m.Text)) || bundles.Any(BundleHasAnnotations);

    // A bundle directory or .tar.gz; an unreadable archive is left to the build, which reports it as an error.
    private static bool BundleHasAnnotations(string path)
    {
        if (Directory.Exists(path))
        {
            return Directory.EnumerateFiles(path, "*.rego", SearchOption.AllDirectories).Any(f => MetadataComment().IsMatch(File.ReadAllText(f)));
        }

        try
        {
            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var tar = new TarReader(gzip);
            while (tar.GetNextEntry() is { } entry)
            {
                if ((entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                    && entry.Name.EndsWith(".rego", StringComparison.Ordinal)
                    && entry.DataStream is { } data)
                {
                    using var reader = new StreamReader(data, leaveOpen: true);
                    if (MetadataComment().IsMatch(reader.ReadToEnd()))
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or FormatException)
        {
        }

        return false;
    }

    [GeneratedRegex(@"^[ \t]*#[ \t]*METADATA[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex MetadataComment();

    private static OrderedMap Map(params (string Key, object? Value)[] entries)
    {
        var map = new OrderedMap();
        foreach (var (key, value) in entries)
        {
            map.Set(key, value);
        }

        return map;
    }

    private static string ReadTrace(StepReader step)
    {
        var raw = step.Has("trace") ? step.Request.Step!.Value("trace") : null;
        return raw switch
        {
            null or false or "false" or "off" => "off",
            "notes" or "full" => (string)raw,
            true => "full",
            _ => throw step.Fail($"parameter 'trace' is '{raw}'; expected off, notes or full"),
        };
    }

    private EngineEntry Entry(StepReader step)
    {
        var name = step.Text("engine") ?? "default";
        return this.Case.Items.TryGetValue(EngineEntry.KeyOf(name), out var value) && value is EngineEntry entry
            ? entry
            : throw step.Fail($"no engine named '{name}' was built in this case");
    }

    // input (null is a value), inputPath (a JSON file), noInput or none of them (input undefined).
    private string? ReadInput(StepReader step)
    {
        if (step.Bool("noInput") == true)
        {
            return null;
        }

        if (step.Has("input"))
        {
            return JsonText.Write(step.Request.Step!.Value("input"), $"{step.Action}.input");
        }

        return step.Text("inputPath") is { } path ? this.ReadFile(step, "inputPath", path) : null;
    }

    // data mounts at the root; options.addData entries ({ value, path? }) and dataPaths files follow in order.
    private List<DataMount> ReadData(StepReader step)
    {
        var mounts = new List<DataMount>();
        if (step.Has("data"))
        {
            mounts.Add(new DataMount(JsonText.Write(step.Request.Step!.Value("data"), $"{step.Action}.data"), null));
        }

        foreach (var path in step.TextList("dataPaths") ?? [])
        {
            // JSON files only; directories and YAML wait for the switch-on stage that first reaches them (D-17 (g)).
            if (Directory.Exists(this.ResolvePath(step, "dataPaths", path))
                || path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
            {
                throw step.Fail($"parameter 'dataPaths': {path} is a directory or YAML file; only JSON files are implemented in the C# binding yet");
            }

            mounts.Add(new DataMount(this.ReadFile(step, "dataPaths", path), null));
        }

        var options = step.Map("options");
        foreach (var key in options?.Keys ?? [])
        {
            if (key != "addData")
            {
                throw HandlerErrors.Unsupported(step.Action, $"options.{key}", OptionsOwner);
            }

            var list = options!.Value(key) as System.Collections.IList ?? throw step.Fail("parameter 'options.addData' must be a list of { value, path }");
            for (var i = 0; i < list.Count; i++)
            {
                var where = $"options.addData[{i}]";
                var add = list[i] as OrderedMap ?? throw step.Fail($"parameter '{where}' must be a map {{ value, path }}");
                if (add.Keys.FirstOrDefault(k => k is not ("value" or "path")) is { } unknown)
                {
                    throw step.Fail($"parameter '{where}.{unknown}' is unknown; an addData entry is {{ value, path }}");
                }

                if (!add.Has("value"))
                {
                    throw step.Fail($"parameter '{where}.value' is required");
                }

                // A mistyped path must not silently become a root mount.
                var path = add.Value("path") switch
                {
                    null => null,
                    string text => text,
                    var other => throw step.Fail($"parameter '{where}.path' must be a string, not {other.GetType().Name} '{other}'"),
                };
                mounts.Add(new DataMount(JsonText.Write(add.Value("value"), $"{step.Action}.{where}.value"), path));
            }
        }

        return mounts;
    }

    private string ExistingPath(StepReader step, string name, string path)
    {
        var full = this.ResolvePath(step, name, path);
        return File.Exists(full) || Directory.Exists(full) ? full : throw step.Fail($"parameter '{name}': {full} does not exist");
    }
}
