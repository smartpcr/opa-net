// -----------------------------------------------------------------------
// <copyright file="HarnessDependencyClosureTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Reflection;
using System.Runtime.Loader;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Cli.Ledger;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Suites;

/// <summary>
/// The harness runs in BddSuite's load context, which pins JsonSchema.Net 7 and YamlDotNet 16; the product's closure
/// needs JsonSchema.Net 9 and YamlDotNet 18 and cannot share it (OpaNet.Acceptance.csproj). These tests load every
/// assembly the harness references, transitively, from this output, so a missing or mismatched dependency fails on
/// the gate instead of as a <see cref="FileNotFoundException"/> or <see cref="FileLoadException"/> in a later
/// handler, and they keep product assemblies out of the harness: the product closure loads only in its own
/// <see cref="ProductLoadContext"/> (Stage 2.3), from the product folder, which must leave BddSuite's versions alone.
/// </summary>
[TestClass]
public sealed class HarnessDependencyClosureTests
{
    private static readonly Assembly[] Roots =
    [
        typeof(OpaNetExtension).Assembly,
        typeof(Suite_RegoLanguage).Assembly,
        typeof(AcceptanceExpected).Assembly,
    ];

    [TestMethod]
    public void EveryReferenceOfTheHarness_LoadsAtTheReferencedVersionOrLater()
    {
        var failures = new List<string>();

        foreach (var (requester, reference) in Walk())
        {
            try
            {
                var loaded = Assembly.Load(reference);
                if (reference.Version is { } wanted && loaded.GetName().Version < wanted)
                {
                    failures.Add($"{requester} -> {reference.FullName}: loaded {loaded.GetName().Version}");
                }
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                failures.Add($"{requester} -> {reference.FullName}: {e.GetType().Name}: {e.Message}");
            }
        }

        failures.Should().BeEmpty("every assembly the harness references must load from its output");
    }

    [TestMethod]
    public void TheHarness_ReferencesNoProductAssembly()
    {
        var product = Walk()
            .Where(edge => IsProduct(edge.Reference.Name))
            .Select(edge => $"{edge.Requester} -> {edge.Reference.Name}")
            .Distinct()
            .ToList();

        product.Should().BeEmpty(
            "product assemblies need JsonSchema.Net 9 and YamlDotNet 18, which BddSuite's load context cannot hold; " +
            "load them through the Stage 2.3 product load context and adapt ServiceSeams there");
    }

    [TestMethod]
    public void TheHarnessRoots_DoNotReferenceConformanceCore()
    {
        // Only the roots' own metadata: Core is product (D-26 (d)) and reaches the harness solely through ProductBridge.
        var references = Roots
            .SelectMany(root => root.GetReferencedAssemblies().Select(reference => $"{root.GetName().Name} -> {reference.Name}"))
            .ToList();

        references.Should().NotBeEmpty();
        references.Should().NotContain(edge => edge.EndsWith(" -> OpaNet.Conformance.Core", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Walk_FollowsReferencesBeyondTheRoots()
    {
        var reached = Walk().Select(edge => edge.Reference.Name).ToHashSet(StringComparer.Ordinal);

        reached.Should().Contain(["Bdd.Suite", "YamlDotNet", "JsonSchema.Net", "OpaNet.TestFixtures", "NodaTime"]);
    }

    [TestMethod]
    public void TheProductClosure_LoadsInTheProductContext()
    {
        var context = ProductLoadContext.Shared;
        var bridge = context.LoadFromAssemblyPath(context.BridgePath);
        var failures = new List<string>();
        var loaded = new Dictionary<string, Assembly>(StringComparer.Ordinal);

        // Every OpaNet* assembly the bridge ships, including the ones it does not reference yet (the facade, the
        // builtin plug-ins), and everything they reference.
        var seeds = Directory.EnumerateFiles(Path.GetDirectoryName(context.BridgePath)!, "OpaNet*.dll")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(IsProduct)
            .Select(name => context.LoadFromAssemblyName(new AssemblyName(name!)))
            .ToList();
        foreach (var seed in seeds)
        {
            loaded[seed.GetName().Name!] = seed;
        }

        var queue = new Queue<Assembly>(seeds.Prepend(bridge));
        while (queue.TryDequeue(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (loaded.ContainsKey(reference.Name!))
                {
                    continue;
                }

                try
                {
                    var next = context.LoadFromAssemblyName(reference);
                    loaded[reference.Name!] = next;
                    if (AssemblyLoadContext.GetLoadContext(next) == context)
                    {
                        queue.Enqueue(next);
                    }
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    failures.Add($"{assembly.GetName().Name} -> {reference.FullName}: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        failures.Should().BeEmpty("every assembly the product references must load in the product context");
        var product = loaded.Values.Where(a => IsProduct(a.GetName().Name)).ToList();
        product.Select(a => a.GetName().Name).Should().Contain(["OpaNet", "OpaNet.Syntax", "OpaNet.Compiler", "OpaNet.Runtime", "OpaNet.Conformance.Core"]);
        product.Should().OnlyContain(a => AssemblyLoadContext.GetLoadContext(a) == context, "OpaNet* loads in the product context");
        loaded["JsonSchema.Net"].GetName().Version!.Major.Should().Be(9);
        loaded["YamlDotNet"].GetName().Version!.Major.Should().Be(18);
        AssemblyLoadContext.GetLoadContext(loaded["JsonSchema.Net"]).Should().BeSameAs(context);
    }

    [TestMethod]
    public void TheHarnessContext_KeepsBddSuitesJsonSchemaNet7()
    {
        var harness = AssemblyLoadContext.GetLoadContext(typeof(OpaNetExtension).Assembly)!;
        _ = ProductLoadContext.Host;

        harness.LoadFromAssemblyName(new AssemblyName("JsonSchema.Net")).GetName().Version!.Major.Should().Be(7);
        harness.LoadFromAssemblyName(new AssemblyName("YamlDotNet")).GetName().Version!.Major.Should().Be(16);
        harness.Assemblies.Select(a => a.GetName().Name).Should().NotContain(name => IsProduct(name));
    }

    [TestMethod]
    public void TheProductContext_SharesTheHarnessAndItsSeams()
    {
        var context = ProductLoadContext.Shared;

        context.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance")).Should().BeSameAs(typeof(OpaNetExtension).Assembly);
        context.LoadFromAssemblyName(new AssemblyName("NodaTime")).Should().BeSameAs(typeof(NodaTime.IClock).Assembly);
        context.LoadFromAssemblyName(new AssemblyName("Bdd.Suite")).Should().BeSameAs(typeof(Bdd.Suite.Actions.ActionRequest).Assembly);
        ProductLoadContext.Host.GetType().Assembly.Should().Match<Assembly>(a => AssemblyLoadContext.GetLoadContext(a) == context);
    }

    private static bool IsProduct(string? name) =>
        name is not null &&
        (name == "OpaNet" || name.StartsWith("OpaNet.", StringComparison.Ordinal)) &&
        !name.StartsWith("OpaNet.Acceptance", StringComparison.Ordinal) &&
        name != "OpaNet.TestFixtures";

    // Every (requester, reference) edge reachable from the roots; recurses only into assemblies of this output, not
    // into the shared framework.
    private static IEnumerable<(string Requester, AssemblyName Reference)> Walk()
    {
        var output = Path.GetFullPath(AppContext.BaseDirectory);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Assembly>(Roots);
        foreach (var root in Roots)
        {
            seen.Add(root.GetName().Name!);
        }

        while (queue.TryDequeue(out var assembly))
        {
            var requester = assembly.GetName().Name!;
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                yield return (requester, reference);
                if (!seen.Add(reference.Name!))
                {
                    continue;
                }

                Assembly loaded;
                try
                {
                    loaded = Assembly.Load(reference);
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(loaded.Location) &&
                    Path.GetFullPath(loaded.Location).StartsWith(output, StringComparison.OrdinalIgnoreCase))
                {
                    queue.Enqueue(loaded);
                }
            }
        }
    }
}
