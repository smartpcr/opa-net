// -----------------------------------------------------------------------
// <copyright file="AcceptanceBinding.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;

using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using FluentAssertions;

/// <summary>
/// Late-bound access to the acceptance binding, the Bdd.Suite runtime and the harness unit-test helpers, shared by every
/// "Engine and Fixture Actions H1" step class. They are loaded once per test run, in a single
/// <see cref="AssemblyLoadContext"/>, from <c>OpaNet.Acceptance.UnitTest</c>'s output folder (built by this project's
/// build-order reference in the same configuration); this project keeps their YamlDotNet and JsonSchema.Net ranges out of
/// its graph (NU1608), so only BCL types cross the context boundary. Reflection exceptions are unwrapped so the binding's
/// own exception surfaces unchanged.
/// </summary>
internal static class AcceptanceBinding
{
    public const string HostAssemblyName = "OpaNet.Acceptance.UnitTest";

    /// <summary>The <c>OpaNetActions</c> method of each implemented opanet action the H1 scenarios drive.</summary>
    private static readonly Dictionary<string, string> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = "CaseBegin",
        ["case.end"] = "CaseEnd",
        ["fixture.workspace"] = "FixtureWorkspace",
        ["fixture.writeFiles"] = "FixtureWriteFiles",
        ["fixture.copy"] = "FixtureCopy",
        ["fixture.generate"] = "FixtureGenerate",
        ["fs.read"] = "FileSystemRead",
        ["fs.list"] = "FileSystemList",
        ["engine.build"] = "EngineBuild",
        ["engine.eval"] = "EngineEval",
        ["engine.dispose"] = "EngineDispose",
        ["compile.check"] = "CompileCheck",
        ["syntax.format"] = "SyntaxFormat",

        // Stage 3.3 (H2): ConformanceDriver and GoldenDriver.
        ["conformance.run"] = "ConformanceRun",
        ["golden.compare"] = "GoldenCompare",

        // Stage 4.2 (H3): CliDriver and BundleDriver.
        ["cli.run"] = "CliRun",
        ["bundle.write"] = "BundleWrite",
        ["bundle.read"] = "BundleRead",
        ["bundle.sign"] = "BundleSign",

        // Stage 4.3 (H3): KeyMaterialDriver.
        ["fixture.keys"] = "FixtureKeys",
        ["fixture.certificates"] = "FixtureCertificates",
        ["fixture.jwt"] = "FixtureJwt",
        ["fixture.patchJson"] = "FixturePatchJson",

        // Stage 5.5 (H4): TelemetryDriver, StoreDriver and EngineDriver.EvalMany.
        ["telemetry.listen"] = "TelemetryListen",
        ["telemetry.collect"] = "TelemetryCollect",
        ["store.create"] = "StoreCreate",
        ["store.transact"] = "StoreTransact",
        ["store.contend"] = "StoreContend",
        ["engine.evalMany"] = "EngineEvalMany",
    };

    private static readonly Lazy<string> HostPath = new(FindHostPath);
    private static readonly Lazy<BindingLoadContext> LoadContext = new(() => new BindingLoadContext(HostPath.Value));
    private static readonly Lazy<IReadOnlyList<Assembly>> Assemblies = new(Load);
    private static readonly Lazy<string> Failed = new(() => (string)Get(CallStatic("Bdd.Suite.Actions.ActionException", "Failed", "probe")!, "Reason")!);

    /// <summary>The repository root: the first folder above the test output that holds <c>OpaNet.sln</c>.</summary>
    public static string RepoRoot { get; } = FindRepoRoot();

    /// <summary>The load context the binding, its runtime and the unit-test helpers are loaded in.</summary>
    public static AssemblyLoadContext Context => LoadContext.Value;

    /// <summary>The full path of <c>OpaNet.Acceptance.UnitTest</c>'s output folder.</summary>
    public static string OutputDirectory => Path.GetDirectoryName(Path.GetFullPath(HostPath.Value))!;

    /// <summary>The <c>OpaNet.Acceptance.UnitTest</c> assembly, which embeds the catalog copy <c>CatalogShape</c> checks against.</summary>
    public static Assembly Host => Assemblies.Value.Single(assembly => assembly.GetName().Name == HostAssemblyName);

    /// <summary>The <c>OpaNet.Acceptance</c> assembly the handlers run from, which embeds the corpus they copy.</summary>
    public static Assembly BindingAssembly => Assemblies.Value.Single(assembly => assembly.GetName().Name == "OpaNet.Acceptance");

    /// <summary>The <c>Reason</c> of <c>ActionException.Failed</c>.</summary>
    public static string FailedReason => Failed.Value;

    /// <summary>The name of the variable that roots case workspaces (<c>AcceptanceRun.FsRootVariable</c>).</summary>
    public static string FsRootVariable => (string)Constant("OpaNet.Acceptance.Hosting.AcceptanceRun", "FsRootVariable")!;

    public static Type Type(string fullName) =>
        Assemblies.Value.Select(assembly => assembly.GetType(fullName)).FirstOrDefault(type => type is not null)
        ?? throw new InvalidOperationException($"{fullName} is not in {string.Join(", ", Assemblies.Value.Select(a => a.GetName().Name))}.");

    public static string? TypeName(object value) => value.GetType().FullName;

    public static bool IsActionException(Exception exception) =>
        exception.GetType().FullName == "Bdd.Suite.Actions.ActionException";

    public static object New(string typeName, params object?[] args)
    {
        var type = Type(typeName);
        var constructor = Resolve(type.GetConstructors(), args, typeName);
        return Unwrap(() => constructor.Invoke(Complete(constructor, args)))!;
    }

    public static object? Get(object target, string name) =>
        (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).GetValue(target);

    public static object? Constant(string typeName, string name) =>
        Type(typeName).GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
        ?? throw new InvalidOperationException($"{typeName}.{name} is not a public constant.");

    public static object? Call(object target, string name, params object?[] args)
    {
        var method = Resolve(target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name), args, name);
        return Unwrap(() => method.Invoke(target, Complete(method, args)));
    }

    public static object? CallStatic(string typeName, string name, params object?[] args)
    {
        var method = Resolve(Type(typeName).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name), args, $"{typeName}.{name}");
        return Unwrap(() => method.Invoke(null, Complete(method, args)));
    }

    /// <summary>An <c>ActionRequest</c> built by the harness's own <c>FakeActionRequest</c> from a step written as YAML.</summary>
    public static object FakeRequest(string action, string yaml, object? run = null, string caseName = "case") =>
        CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, run, caseName)!;

    /// <summary>Starts an <c>AcceptanceRun</c> the way <c>OpaNetExtension.Start</c> does, with a scenario-owned environment.</summary>
    public static object StartRun(Func<string, string?> environment) =>
        CallStatic("OpaNet.Acceptance.Hosting.AcceptanceRun", "Start", new Dictionary<string, string>(StringComparer.Ordinal), environment, RepoRoot)!;

    /// <summary>Runs the opanet handler registered for <paramref name="action"/>, which must be implemented, not a stub.</summary>
    public static object? Handler(string action, object request)
    {
        Handlers.Should().ContainKey(action, "the scenarios drive only the handlers implemented so far");
        ((IEnumerable<string>)Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        return CallStatic("OpaNet.Acceptance.OpaNetActions", Handlers[action], request);
    }

    /// <summary>A YAML double-quoted scalar holding <paramref name="text"/> exactly.</summary>
    public static string Quote(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

    private static T Resolve<T>(IEnumerable<T> candidates, object?[] args, string what)
        where T : MethodBase =>
        candidates.FirstOrDefault(candidate =>
        {
            var parameters = candidate.GetParameters();
            return parameters.Length >= args.Length &&
                parameters.Skip(args.Length).All(p => p.HasDefaultValue) &&
                parameters.Zip(args).All(pair => pair.Second is null
                    ? !pair.First.ParameterType.IsValueType || Nullable.GetUnderlyingType(pair.First.ParameterType) is not null
                    : pair.First.ParameterType.IsInstanceOfType(pair.Second));
        }) ?? throw new MissingMethodException($"No overload of {what} takes ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}).");

    private static object?[] Complete(MethodBase method, object?[] args) =>
        [.. args, .. method.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)];

    private static object? Unwrap(Func<object?> invoke)
    {
        try
        {
            return invoke();
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static IReadOnlyList<Assembly> Load()
    {
        var context = LoadContext.Value;
        return
        [
            context.LoadFromAssemblyPath(HostPath.Value),
            context.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance")),
            context.LoadFromAssemblyName(new AssemblyName("Bdd.Suite")),
        ];
    }

    private static string FindHostPath()
    {
        var configuration = typeof(AcceptanceBinding).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");
        var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
        var path = Path.Combine(RepoRoot, "tests", "bdd", "bindings", "dotnet", HostAssemblyName, "bin", configuration, targetFramework, $"{HostAssemblyName}.dll");
        File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", HostAssemblyName, configuration);
        return path;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    /// <summary>Deletes a directory on dispose when it still exists.</summary>
    internal sealed class DeleteDirectory(string path) : IDisposable
    {
        public void Dispose()
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>Resolves the harness's dependencies (Bdd.Suite, YamlDotNet 16, JsonSchema.Net 7, NodaTime, MSTest) from its deps.json.</summary>
    private sealed class BindingLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.EngineAndFixtureActionsH1")
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }
}
