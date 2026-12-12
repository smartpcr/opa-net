// -----------------------------------------------------------------------
// <copyright file="BenchmarkSmokeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using System.Reflection;
using BenchmarkDotNet.Attributes;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Benchmarks;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;

/// <summary>
/// E2E-P9-12 (A19): every <c>[Benchmark]</c> body of <c>tests/OpaNet.Benchmarks</c> computes the right decision when
/// invoked once without the BenchmarkDotNet harness. No timing is asserted; no performance target is set.
/// </summary>
[TestClass]
public sealed class BenchmarkSmokeTests
{
    private PolicyBenchmarks benchmarks = null!;

    [TestInitialize]
    public void Initialize()
    {
        this.benchmarks = new PolicyBenchmarks();
        this.benchmarks.Setup();
    }

    [TestMethod]
    public void EveryBenchmarkMethod_IsCoveredBySmokeTest()
    {
        // Every class BenchmarkSwitcher.FromAssembly (Program.cs) runs, not PolicyBenchmarks alone.
        var benchmarkNames = typeof(PolicyBenchmarks).Assembly.GetExportedTypes()
            .Where(t => t.IsClass && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Where(m => m.GetCustomAttribute<BenchmarkAttribute>() is not null)
            .Select(m => m.Name);
        var smokeNames = typeof(BenchmarkSmokeTests)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<TestMethodAttribute>() is not null)
            .Select(m => m.Name);

        benchmarkNames.Should().BeEquivalentTo(
            smokeNames.Where(n => n != nameof(this.EveryBenchmarkMethod_IsCoveredBySmokeTest)),
            "each [Benchmark] method needs a smoke test of the same name asserting its result");
    }

    [TestMethod]
    public async Task CompilePolicySet()
    {
        var engine = this.benchmarks.CompilePolicySet();

        engine.DefaultRegoVersion.Should().Be(RegoVersion.V2);
        var result = await engine.Prepare("data.authz.allow").EvaluateAsync(RegoJson.Parse(PolicySet.AdminInput));
        result.Allowed.Should().BeTrue();
    }

    [TestMethod]
    public async Task AuthzAdminAllowed()
    {
        var result = await this.benchmarks.AuthzAdminAllowed();

        result.Allowed.Should().BeTrue();
    }

    [TestMethod]
    public async Task AuthzSuspendedUndefined()
    {
        var result = await this.benchmarks.AuthzSuspendedUndefined();

        result.IsUndefined.Should().BeTrue();
        result.Allowed.Should().BeFalse();
    }

    [TestMethod]
    public async Task RbacGrantAllowed()
    {
        var result = await this.benchmarks.RbacGrantAllowed();

        result.Allowed.Should().BeTrue();
    }

    [TestMethod]
    public async Task InventoryPackage()
    {
        var result = await this.benchmarks.InventoryPackage();

        result.Results.Should().ContainSingle().Which.Expressions.Should().ContainSingle();
        var value = result.Results[0].Expressions[0].Value;
        RegoJson.ToJsonString(value).Should().Be(
            RegoJson.ToJsonString(RegoJson.Parse("""{"expensive":["chair","desk"],"total":466}""")));
    }

    [TestMethod]
    public Task LoadLargeDataEngine() => AssertLoadLargeData(b => b.LoadLargeDataEngine());

    [TestMethod]
    public Task LoadLargeDataFile() => AssertLoadLargeData(b => Task.FromResult(b.LoadLargeDataFile()));

    [TestMethod]
    public Task LoadLargeDataBundle() => AssertLoadLargeData(b => Task.FromResult(b.LoadLargeDataBundle()));

    // [TestInitialize] builds only PolicyBenchmarks, so each LoadLargeData test runs its own setup and cleanup.
    private static async Task AssertLoadLargeData(Func<LoadLargeDataBenchmarks, Task<string>> benchmark)
    {
        var benchmarks = new LoadLargeDataBenchmarks();
        try
        {
            benchmarks.Setup();
            var result = await benchmark(benchmarks);

            result.Should().Be("""[100000,"u99999",10000]""");
        }
        finally
        {
            benchmarks.Cleanup();
        }
    }
}
