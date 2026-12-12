// -----------------------------------------------------------------------
// <copyright file="BenchDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Collections;
using System.Text.Json;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.6: <c>bench.run</c> runs the <c>tests/OpaNet.Benchmarks</c> classes in process and reports numbers only;
/// no timing fails the step (NG-8).
/// </summary>
[TestClass]
public sealed class BenchDriverTests
{
    [TestMethod]
    public void DryRun_OfOneProductBenchmark_ReportsANumericMean_AndSucceeds()
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("bench.run", "filter: '*AuthzAdminAllowed*'\njob: dry", run);
        run.Begin(CaseKey.From(request));

        var capture = (OrderedMap)OpaNetActions.BenchRun(request)!;

        capture.Keys.Should().Equal(CaptureBuilder.For("bench.run").Keys);
        var benchmark = Benchmarks(capture).Single();
        benchmark.Value("name").Should().Be("OpaNet.Benchmarks.PolicyBenchmarks.AuthzAdminAllowed");
        benchmark.Value("meanNs").Should().BeOfType<double>().Which.Should().BeGreaterThanOrEqualTo(0d);
        benchmark.Value("invocations").Should().Be(1L);
        benchmark.Value("decision").Should().Be("allowed=True, count=1");
        capture.Value("decisionsCorrect").Should().Be(true);
        var report = (string)capture.Value("reportPath")!;
        using var json = JsonDocument.Parse(File.ReadAllText(report));
        json.RootElement.GetProperty("benchmarks")[0].GetProperty("meanNs").ValueKind.Should().Be(JsonValueKind.Number);
    }

    [TestMethod]
    public void Timing_NeverFailsTheStep_AndAShortJobMeasuresThreeStableInvocations()
    {
        var capture = Run("filter: '*Slow.Decide'\njob: short", typeof(Slow));

        var benchmark = Benchmarks(capture).Single();
        benchmark.Value("invocations").Should().Be(3L);
        benchmark.Value("meanNs").Should().BeOfType<double>();
        benchmark.Value("decision").Should().Be("42");
        capture.Value("decisionsCorrect").Should().Be(true);
        Slow.SetupCalls.Should().Be(1);
    }

    [TestMethod]
    public void AThrowingBenchmark_IsReported_NotThrown()
    {
        var capture = Run("filter: '*Flaky*'\njob: dry", typeof(Flaky));

        var benchmarks = Benchmarks(capture).ToDictionary(b => (string)b.Value("method")!);
        benchmarks["Throws"].Value("error").Should().Be("boom");
        benchmarks["Throws"].Value("meanNs").Should().Be(0d);
        capture.Value("decisionsCorrect").Should().Be(false);
    }

    [TestMethod]
    public void NoMatch_FailsTheStep_AndWritesNoCapture()
    {
        using var folder = new TempDirFixture();
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("bench.run", "filter: '*ParseLargeModule*'\njob: dry\ncaptureAs: bench", run);
        run.Begin(CaseKey.From(request));

        var act = () => OpaNetActions.BenchRun(request);

        act.Should().Throw<ActionException>().Which.Message.Should().Be("bench.run: filter '*ParseLargeModule*' matches no benchmark in OpaNet.Benchmarks");
        var driver = () => Run("filter: '*NoSuchBenchmark*'", folder.Path, typeof(Slow));
        driver.Should().Throw<ActionException>().Which.Message.Should().Be(BenchDriver.NoMatchMessage("*NoSuchBenchmark*"));
        Directory.EnumerateFileSystemEntries(folder.Path).Should().BeEmpty("no report is written for a filter that matches nothing");
    }

    [TestMethod]
    public void Dat016_LoadLargeData_ReportsItsThreeLoadPaths()
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("bench.run", "filter: '*LoadLargeData*'\njob: dry", run);
        run.Begin(CaseKey.From(request));

        var capture = (OrderedMap)OpaNetActions.BenchRun(request)!;

        Benchmarks(capture).Select(b => b.Value("method")).Should().BeEquivalentTo(["LoadLargeDataEngine", "LoadLargeDataFile", "LoadLargeDataBundle"]);
        Benchmarks(capture).Should().OnlyContain(b => (string?)b.Value("decision") == """[100000,"u99999",10000]""");
        File.Exists((string)capture.Value("reportPath")!).Should().BeTrue();
        capture.Value("decisionsCorrect").Should().Be(true);
    }

    [TestMethod]
    public void AThrowingCleanup_MarksItsClassUnsuccessful_AndStillRunsTheOtherCleanups()
    {
        using var folder = new TempDirFixture();
        Leaky.SecondCleanupCalls = 0;

        var capture = Run("filter: '*Leaky*'\njob: dry", folder.Path, typeof(Leaky), typeof(Slow));

        var leaky = Benchmarks(capture).Single(b => (string)b.Value("method")! == "Measured");
        leaky.Value("error").Should().Be("GlobalCleanup DeleteTemp: temp directory is locked");
        leaky.Value("meanNs").Should().BeOfType<double>();
        leaky.Value("invocations").Should().Be(1L);
        leaky.Value("decision").Should().Be("7");
        Leaky.SecondCleanupCalls.Should().Be(1);
        capture.Value("decisionsCorrect").Should().Be(false);
        File.ReadAllText((string)capture.Value("reportPath")!).Should().Contain("GlobalCleanup DeleteTemp: temp directory is locked");
    }

    [TestMethod]
    public void UnknownJobOrArgs_FailTheStep()
    {
        var job = () => Run("filter: '*'\njob: long", typeof(Slow));
        job.Should().Throw<ActionException>().Which.Message.Should().Contain("'job' is 'long'");
        var args = () => Run("filter: '*'\nargs: ['--memory']", typeof(Slow));
        args.Should().Throw<ActionException>().Which.Message.Should().Contain("args");
    }

    private static OrderedMap Run(string yaml, params Type[] types)
    {
        using var folder = new TempDirFixture();
        return Run(yaml, folder.Path, types);
    }

    private static OrderedMap Run(string yaml, string folder, params Type[] types)
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("bench.run", yaml, run);
        var context = run.Begin(CaseKey.From(request));
        return new BenchDriver(context, ServiceSeams.Default(), folder, () => types).Run(StepReader.For(request));
    }

    private static List<OrderedMap> Benchmarks(OrderedMap capture) => ((IList)capture.Value("benchmarks")!).Cast<OrderedMap>().ToList();

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class BenchmarkAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class GlobalSetupAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class GlobalCleanupAttribute : Attribute
    {
    }

    public sealed class Leaky
    {
        public static int SecondCleanupCalls { get; set; }

        [Benchmark]
        public int Measured() => 7;

        [GlobalCleanup]
        public void DeleteTemp() => throw new IOException("temp directory is locked");

        [GlobalCleanup]
        public void ReleaseHandles() => SecondCleanupCalls++;
    }

    public sealed class Slow
    {
        public static int SetupCalls { get; set; }

        [GlobalSetup]
        public void Setup() => SetupCalls++;

        [Benchmark]
        public async Task<int> Decide()
        {
            await Task.Yield();
            return 42;
        }
    }

    public sealed class Flaky
    {
        [Benchmark]
        public int Throws() => throw new InvalidOperationException("boom");
    }
}
