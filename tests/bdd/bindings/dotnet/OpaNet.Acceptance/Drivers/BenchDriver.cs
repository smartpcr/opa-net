// -----------------------------------------------------------------------
// <copyright file="BenchDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>bench.run</c> (implementation plan Stage 6.6, NG-8): an in-process job over the <c>[Benchmark]</c> methods of
/// <c>tests/OpaNet.Benchmarks</c>, loaded in the product context. Each selected class gets its <c>[GlobalSetup]</c>, each
/// method its warmup and measured invocations (<c>dry</c>: one, no warmup; <c>short</c>: one warmup and three;
/// <c>default</c>: one warmup and fifteen), and the capture reports the mean per method. Timing is informational: no
/// value of <c>meanNs</c> fails the step. A filter that selects no method fails the step (<see cref="NoMatchMessage"/>).
/// A <c>[GlobalCleanup]</c> that throws sets <c>error</c> on every entry of its class, so <c>decisionsCorrect</c> is false.
/// </summary>
public sealed class BenchDriver : AcceptanceDriver
{
    /// <summary>The benchmark assembly, shipped in the product folder.</summary>
    public const string BenchmarkAssemblyName = "OpaNet.Benchmarks";

    /// <summary>The report <c>reportPath</c> names, under the report folder (BenchmarkDotNet's artifacts layout).</summary>
    public const string ReportFile = "BenchmarkDotNet.Artifacts/results/bench-report.json";

    private static readonly Dictionary<string, (int Warmup, int Measured)> Jobs = new(StringComparer.Ordinal)
    {
        ["dry"] = (0, 1),
        ["short"] = (1, 3),
        ["default"] = (1, 15),
    };

    private readonly string reportFolder;
    private readonly Func<IReadOnlyList<Type>> benchmarkTypes;

    /// <summary>Initializes a new instance of the <see cref="BenchDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="reportFolder">The folder the report is written under, such as the case's workspace.</param>
    /// <param name="benchmarkTypes">The classes to search; <see cref="ProductBenchmarkTypes"/> when <see langword="null"/>.</param>
    public BenchDriver(AcceptanceCase context, ServiceSeams seams, string reportFolder, Func<IReadOnlyList<Type>>? benchmarkTypes = null)
        : base(context, seams)
    {
        ArgumentException.ThrowIfNullOrEmpty(reportFolder);
        this.reportFolder = reportFolder;
        this.benchmarkTypes = benchmarkTypes ?? ProductBenchmarkTypes;
    }

    /// <summary>Gets the exported classes of <see cref="BenchmarkAssemblyName"/>, loaded in the product context.</summary>
    /// <returns>The classes.</returns>
    public static IReadOnlyList<Type> ProductBenchmarkTypes() =>
        ProductLoadContext.Shared.LoadFromAssemblyName(new AssemblyName(BenchmarkAssemblyName)).GetExportedTypes();

    /// <summary>
    /// Gets the failure of a filter that selects no <c>[Benchmark]</c> method (D-42 (a)): the step fails and writes no
    /// capture, rather than reporting an empty list that looks like a result.
    /// </summary>
    /// <param name="filter">The step's filter.</param>
    /// <returns>The message.</returns>
    public static string NoMatchMessage(string filter) => $"bench.run: filter '{filter}' matches no benchmark in {BenchmarkAssemblyName}";

    /// <summary>Runs <c>bench.run</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>reportPath, benchmarks, decisionsCorrect</c>.</returns>
    public OrderedMap Run(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var filter = step.RequiredText("filter");
        var job = step.Text("job") ?? "short";
        if (!Jobs.TryGetValue(job, out var counts))
        {
            throw step.Fail($"job '{job}' is not one of {string.Join(", ", Jobs.Keys)}");
        }

        if (step.Has("args"))
        {
            throw step.Fail("args (BenchmarkDotNet command-line options) are not supported by the in-process job");
        }

        var pattern = new Regex("^" + Regex.Escape(filter).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal) + "$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        var benchmarks = new List<OrderedMap>();
        foreach (var type in this.benchmarkTypes().Where(t => t.IsClass && !t.IsAbstract).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var methods = Marked(type, "BenchmarkAttribute").Where(m => pattern.IsMatch($"{type.FullName}.{m.Name}")).ToList();
            if (methods.Count == 0)
            {
                continue;
            }

            step.Request.Cancellation.ThrowIfCancellationRequested();
            var instance = Activator.CreateInstance(type)!;
            var setupError = InvokeAll(instance, Marked(type, "GlobalSetupAttribute"));
            var entries = methods.Select(method => setupError is null ? Measure(instance, method, counts.Warmup, counts.Measured) : Failed(type, method, setupError)).ToList();
            var cleanupError = CleanupAll(instance, Marked(type, "GlobalCleanupAttribute"));
            if (cleanupError is not null)
            {
                // A cleanup that fails (a temp directory left behind) makes every entry of its class unsuccessful; the
                // measured numbers stay, since timing is informational, but decisionsCorrect turns false.
                foreach (var entry in entries)
                {
                    entry.Set("error", entry.Value("error") is string error ? $"{error}; {cleanupError}" : cleanupError);
                }
            }

            benchmarks.AddRange(entries);
        }

        if (benchmarks.Count == 0)
        {
            throw ActionException.Failed(NoMatchMessage(filter));
        }

        var reportPath = Path.Combine(this.reportFolder, ReportFile.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        var report = new OrderedMap();
        report.Set("filter", filter);
        report.Set("job", job);
        report.Set("benchmarks", benchmarks.Cast<object?>().ToList());
        File.WriteAllText(reportPath, JsonText.Write(report, $"{step.Action} report"));

        return CaptureBuilder.For(step.Action)
            .Set("reportPath", reportPath)
            .Set("benchmarks", benchmarks.Cast<object?>().ToList())
            .Set("decisionsCorrect", benchmarks.All(b => b.Value("error") is null && b.Value("stable") is true))
            .Build();
    }

    // Attributes are matched by name, so the harness needs no BenchmarkDotNet reference of its own.
    private static IEnumerable<MethodInfo> Marked(Type type, string attribute) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetParameters().Length == 0 && m.GetCustomAttributesData().Any(a => a.AttributeType.Name == attribute))
            .OrderBy(m => m.MetadataToken);

    private static string? InvokeAll(object instance, IEnumerable<MethodInfo> methods)
    {
        foreach (var method in methods)
        {
            try
            {
                Await(method.Invoke(instance, null));
            }
            catch (Exception e)
            {
                return $"{method.Name}: {Unwrap(e).Message}";
            }
        }

        return null;
    }

    // Unlike setup, every cleanup method runs even after one fails, so one failure does not leave the others' state.
    private static string? CleanupAll(object instance, IEnumerable<MethodInfo> methods)
    {
        var errors = new List<string>();
        foreach (var method in methods)
        {
            try
            {
                Await(method.Invoke(instance, null));
            }
            catch (Exception e)
            {
                errors.Add($"GlobalCleanup {method.Name}: {Unwrap(e).Message}");
            }
        }

        return errors.Count == 0 ? null : string.Join("; ", errors);
    }

    private static OrderedMap Measure(object instance, MethodInfo method, int warmup, int measured)
    {
        var decisions = new List<string>();
        long elapsed = 0;
        try
        {
            for (var i = 0; i < warmup; i++)
            {
                Await(method.Invoke(instance, null));
            }

            for (var i = 0; i < measured; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var result = Await(method.Invoke(instance, null));
                elapsed += Stopwatch.GetTimestamp() - start;
                decisions.Add(Decision(result));
            }
        }
        catch (Exception e)
        {
            return Failed(method.DeclaringType!, method, Unwrap(e).Message);
        }

        var mean = elapsed * 1e9 / Stopwatch.Frequency / measured;
        return Entry(method.DeclaringType!, method, mean, measured, decisions[0], decisions.Distinct(StringComparer.Ordinal).Count() == 1, null);
    }

    private static OrderedMap Failed(Type type, MethodInfo method, string error) => Entry(type, method, 0d, 0, null, false, error);

    private static OrderedMap Entry(Type type, MethodInfo method, double meanNs, int invocations, string? decision, bool stable, string? error)
    {
        var entry = new OrderedMap();
        entry.Set("name", $"{type.FullName}.{method.Name}");
        entry.Set("method", method.Name);
        entry.Set("meanNs", meanNs);
        entry.Set("invocations", (long)invocations);
        entry.Set("decision", decision);
        entry.Set("stable", stable);
        entry.Set("error", error);
        return entry;
    }

    private static object? Await(object? result)
    {
        if (result is Task task)
        {
            task.GetAwaiter().GetResult();
            return task.GetType().IsGenericType ? task.GetType().GetProperty("Result")!.GetValue(task) : null;
        }

        return result;
    }

    // What a benchmark decided, comparable across invocations: a result set's Allowed and result count, a
    // collection's count, or the value itself (a type name for an object without a value-like ToString).
    private static string Decision(object? result)
    {
        if (result is null)
        {
            return "null";
        }

        var type = result.GetType();
        var allowed = type.GetProperty("Allowed")?.GetValue(result);
        var count = type.GetProperty("Count")?.GetValue(result) ?? (result as ICollection)?.Count ?? (type.GetProperty("Results")?.GetValue(result) as ICollection)?.Count;
        if (allowed is not null || count is not null)
        {
            return $"allowed={allowed ?? "-"}, count={count ?? "-"}";
        }

        return type.IsPrimitive || result is string or decimal ? Convert.ToString(result, System.Globalization.CultureInfo.InvariantCulture)! : type.FullName!;
    }

    private static Exception Unwrap(Exception e) => e is TargetInvocationException { InnerException: { } inner } ? Unwrap(inner) : e is AggregateException { InnerException: { } first } ? Unwrap(first) : e;
}
