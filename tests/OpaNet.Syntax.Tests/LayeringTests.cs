// -----------------------------------------------------------------------
// <copyright file="LayeringTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Layering rules from architecture.md 1.1 and C-26. Each rule is checked twice:
/// against the declared project/package graph and against the built assemblies' references.
/// </summary>
/// <remarks>
/// The compiler only emits an AssemblyRef for assemblies whose types are used, so the
/// <see cref="System.Reflection.Assembly.GetReferencedAssemblies"/> checks pass vacuously
/// while the engine projects are empty. The declared graph comes from this test assembly's
/// <c>.deps.json</c>, which the SDK generates from every <c>ProjectReference</c> and
/// <c>PackageReference</c> whether or not any type is used.
/// </remarks>
[TestClass]
public sealed class LayeringTests
{
    private static readonly string[] ForbiddenEnginePrefixes =
    [
        "OpenTelemetry",
        "Microsoft.AspNetCore",
        "Microsoft.Extensions.Logging",
        "Serilog",
        "NLog",
        "log4net",
    ];

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> DeclaredGraph =
        new(LoadDeclaredGraph);

    public static IEnumerable<object[]> CoreEngineAssemblyNames =>
        new[] { EngineAssemblies.Syntax, EngineAssemblies.Compiler, EngineAssemblies.Runtime, EngineAssemblies.Facade }
            .Select(n => new object[] { n });

    [TestMethod]
    public void DeclaredGraph_ContainsKnownProjectReferences()
    {
        // Positive control: proves the graph is read correctly, so the negative checks below are not vacuous.
        DeclaredGraph.Value.Should().ContainKeys(EngineAssemblies.All);
        DirectDependencies(EngineAssemblies.LanguageServer)
            .Should().Contain([EngineAssemblies.Syntax, EngineAssemblies.Compiler]);
    }

    [TestMethod]
    public void LanguageServer_DoesNotDeclareRuntimeDependency()
    {
        TransitiveDependencies(EngineAssemblies.LanguageServer)
            .Should().NotContain(EngineAssemblies.Runtime);
    }

    [TestMethod]
    public void LanguageServer_DoesNotReferenceRuntime()
    {
        var references = EngineAssemblies.Load(EngineAssemblies.LanguageServer)
            .GetReferencedAssemblies()
            .Select(r => r.Name);

        references.Should().NotContain(EngineAssemblies.Runtime);
    }

    [TestMethod]
    public void Syntax_DeclaresNoOtherOpaNetDependency()
    {
        TransitiveDependencies(EngineAssemblies.Syntax)
            .Should().NotContain(n => n.StartsWith("OpaNet", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Syntax_ReferencesNoOtherOpaNetAssembly()
    {
        var references = EngineAssemblies.Load(EngineAssemblies.Syntax)
            .GetReferencedAssemblies()
            .Select(r => r.Name ?? string.Empty);

        references.Should().NotContain(n => n.StartsWith("OpaNet", StringComparison.Ordinal));
    }

    [TestMethod]
    [DynamicData(nameof(CoreEngineAssemblyNames))]
    public void EngineAssembly_DeclaresNoTelemetryWebOrLoggingDependency(string assemblyName)
    {
        var offending = TransitiveDependencies(assemblyName)
            .Where(IsForbiddenForEngine)
            .ToList();

        offending.Should().BeEmpty($"{assemblyName} must emit through System.Diagnostics only (C-26)");
    }

    [TestMethod]
    [DynamicData(nameof(CoreEngineAssemblyNames))]
    public void EngineAssembly_ReferencesNoTelemetryWebOrLoggingAssembly(string assemblyName)
    {
        var offending = EngineAssemblies.Load(assemblyName)
            .GetReferencedAssemblies()
            .Select(r => r.Name ?? string.Empty)
            .Where(IsForbiddenForEngine)
            .ToList();

        offending.Should().BeEmpty($"{assemblyName} must emit through System.Diagnostics only (C-26)");
    }

    private static bool IsForbiddenForEngine(string name) =>
        ForbiddenEnginePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<string> DirectDependencies(string library) =>
        DeclaredGraph.Value.TryGetValue(library, out var deps)
            ? deps
            : throw new AssertFailedException($"'{library}' is not in the declared dependency graph.");

    private static IReadOnlySet<string> TransitiveDependencies(string library)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(DirectDependencies(library));
        while (pending.Count > 0)
        {
            var next = pending.Pop();
            if (seen.Add(next) && DeclaredGraph.Value.TryGetValue(next, out var deps))
            {
                foreach (var dep in deps)
                {
                    pending.Push(dep);
                }
            }
        }

        return seen;
    }

    // Reads the SDK-generated <test assembly>.deps.json, the same build output the host uses to resolve
    // the engine assemblies that EngineAssemblies.Load returns. Keys are library names; values are the
    // libraries each one declares as dependencies.
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> LoadDeclaredGraph()
    {
        var testAssemblyName = typeof(LayeringTests).Assembly.GetName().Name;
        var depsPath = Path.Combine(AppContext.BaseDirectory, $"{testAssemblyName}.deps.json");

        using var document = JsonDocument.Parse(File.ReadAllText(depsPath));
        var target = document.RootElement.GetProperty("targets").EnumerateObject().First().Value;

        var graph = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in target.EnumerateObject())
        {
            var name = library.Name.Split('/')[0];
            var deps = library.Value.TryGetProperty("dependencies", out var d)
                ? d.EnumerateObject().Select(p => p.Name).ToList()
                : [];
            graph[name] = deps;
        }

        return graph;
    }
}
