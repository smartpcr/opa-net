// -----------------------------------------------------------------------
// <copyright file="HarnessDependencyClosureTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Reflection;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Cli.Ledger;
using OpaNet.Acceptance.Suites;

/// <summary>
/// The harness runs in BddSuite's load context, which pins JsonSchema.Net 7 and YamlDotNet 16; the product's closure
/// needs JsonSchema.Net 9 and YamlDotNet 18 and cannot share it (OpaNet.Acceptance.csproj). These tests load every
/// assembly the harness references, transitively, from this output, so a missing or mismatched dependency fails on
/// the gate instead of as a <see cref="FileNotFoundException"/> or <see cref="FileLoadException"/> in a later
/// handler, and they keep product assemblies out of the harness until Stage 2.3 loads them in their own context.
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
    public void Walk_FollowsReferencesBeyondTheRoots()
    {
        var reached = Walk().Select(edge => edge.Reference.Name).ToHashSet(StringComparer.Ordinal);

        reached.Should().Contain(["Bdd.Suite", "YamlDotNet", "JsonSchema.Net", "OpaNet.TestFixtures", "NodaTime"]);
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
