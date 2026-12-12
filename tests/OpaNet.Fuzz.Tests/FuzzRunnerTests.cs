// -----------------------------------------------------------------------
// <copyright file="FuzzRunnerTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Tests;

using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>Stage 6.3: the fuzz runner contract, its determinism and the committed seeds (FUZ-001..FUZ-006).</summary>
[TestClass]
public sealed class FuzzRunnerTests
{
    [TestMethod]
    public void SameSeedGivesTheSameCompilerProgramSequence()
    {
        var first = FuzzRunner.Run(FuzzTargets.Create("compiler"), seed: 11, budget: 500);
        var second = FuzzRunner.Run(FuzzTargets.Create("compiler"), seed: 11, budget: 500);

        first.Iterations.Should().Be(500);
        second.InputSha256.Should().Be(first.InputSha256);
        second.Outcomes.Should().Equal(first.Outcomes);
        FuzzRunner.Run(new PlantedTarget(), seed: 11, budget: 500).InputSha256.Should().NotBe(first.InputSha256);
    }

    [TestMethod]
    public void APlantedCrashIsReportedWithItsIterationInputAndExceptionType()
    {
        var report = FuzzRunner.Run(new PlantedTarget(), seed: 42, budget: 10);

        report.Iterations.Should().Be(10);
        report.Crashes.Should().Be(1);
        report.Timeouts.Should().Be(0);
        var finding = report.Findings.Should().ContainSingle().Subject;
        finding.Target.Should().Be("planted");
        finding.Iteration.Should().Be(3);
        finding.Input.Should().Be("boom");
        finding.InputBytes.Should().Equal(Encoding.UTF8.GetBytes("boom"));
        finding.ExceptionType.Should().Be(typeof(InvalidOperationException).FullName);
        report.Outcomes[3].ToString().Should().Be("crash");
        report.Outcomes[0].ToString().Should().Be("ok");
    }

    [TestMethod]
    public void AWatchdogExpiryIsCountedAsATimeoutNotACrash()
    {
        var report = FuzzRunner.Run(new HangingTarget(), seed: 1, budget: 3);

        report.Timeouts.Should().Be(3);
        report.Crashes.Should().Be(0);
        report.Findings.Should().OnlyContain(f => f.Kind == FuzzOutcomeKind.Timeout && f.ExceptionType == null);
    }

    [TestMethod]
    public void AnInvariantFailureCausedByTheWatchdogIsATimeoutNotACrash()
    {
        var report = FuzzRunner.Run(new HangingTarget(throwInvariant: true), seed: 1, budget: 3);

        report.Timeouts.Should().Be(3);
        report.Crashes.Should().Be(0);
        report.Findings.Should().OnlyContain(f => f.Kind == FuzzOutcomeKind.Timeout && f.ExceptionType == null);
    }

    [TestMethod]
    public void ATargetThatIgnoresTheWatchdogIsATimeoutWithItsInputAndStopsTheRun()
    {
        using var stuck = new StuckTarget();

        var report = FuzzRunner.Run(stuck, seed: 1, budget: 3, corpus: ["a", "stuck", "never"]);

        report.Iterations.Should().Be(2, "the run stops after abandoning the worker");
        report.Timeouts.Should().Be(1);
        report.Crashes.Should().Be(0);
        report.Outcomes.Should().Equal(FuzzResult.Ok, FuzzRunner.Abandoned);
        var finding = report.Findings.Should().ContainSingle().Subject;
        finding.Kind.Should().Be(FuzzOutcomeKind.Timeout);
        finding.Iteration.Should().Be(1);
        finding.Input.Should().Be("stuck");
        finding.InputBytes.Should().Equal(Encoding.UTF8.GetBytes("stuck"));
        finding.ExceptionType.Should().BeNull();
        stuck.Executed.Should().Equal("a", "stuck");
    }

    [TestMethod]
    public void CancellingTheRunPropagatesInsteadOfCountingTimeouts()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var run = () => FuzzRunner.Run(new HangingTarget(), seed: 1, budget: 3, cancellationToken: cancel.Token);

        run.Should().Throw<OperationCanceledException>();
    }

    [TestMethod]
    public void ReplayRunsEachInputOnceAndCorpusSeedsRunFirstVerbatim()
    {
        var replay = FuzzRunner.Replay(new PlantedTarget(), ["a", "boom", "b"]);
        var seeded = FuzzRunner.Run(new PlantedTarget(), seed: 5, budget: 4, corpus: ["boom", "x"]);

        replay.Iterations.Should().Be(3);
        replay.Findings.Should().ContainSingle().Which.Iteration.Should().Be(1);
        seeded.Findings.Should().Contain(f => f.Iteration == 0 && f.Input == "boom");
    }

    [TestMethod]
    public void FindingBytesKeepALoneSurrogate()
    {
        FuzzInput.ToWtf8("a\uD800").Should().Equal(0x61, 0xED, 0xA0, 0x80);
        FuzzInput.ToWtf8("\U0001F600").Should().Equal(Encoding.UTF8.GetBytes("\U0001F600"));
        foreach (var text in new[] { "a\uD800", "\uDC00x\uD800", "\U0001F600\u00e9\uFEFF\0" })
        {
            FuzzInput.FromWtf8(FuzzInput.ToWtf8(text)).Should().Be(text);
        }

        FuzzInput.FromWtf8([0x80, 0xC0, 0x80, 0xE2, 0x82]).Should().Be(new string('\uFFFD', 5), "stray, overlong and truncated bytes");
    }

    [TestMethod]
    public void EverySeedFileIsAsciiJsonStringLiteralsAndTheParserSeedsCarryTheEdgeCharacters()
    {
        foreach (var target in FuzzTargets.Names)
        {
            var path = RepoFile(FuzzSeeds.RelativePath(target));
            File.ReadAllBytes(path).Should().OnlyContain(b => b < 0x80, $"{target}/seeds.txt is ASCII text");
            FuzzSeeds.Read(path).Should().NotBeEmpty();
        }

        var parser = string.Concat(FuzzSeeds.Read(RepoFile("testdata/fuzz/parser/seeds.txt")));
        parser.Should().Contain("\uFEFF").And.Contain("\u0000").And.Contain("\uD800");
        FuzzSeeds.DecodeLiteral("\"\\ud800\"").Should().Be("\uD800");
        FuzzSeeds.DecodeLiteral("not a literal").Should().BeNull();
        FluentActions.Invoking(() => FuzzSeeds.Parse(["\"ok\"", "bad"])).Should().Throw<FormatException>().WithMessage("line 2 *");
    }

    [TestMethod]
    public void ParserSeedsRunWithoutCrashes()
    {
        var report = FuzzRunner.Run(FuzzTargets.Create("parser"), seed: 1, budget: 1000, Seeds("parser"));

        report.Iterations.Should().Be(1000);
        report.Findings.Should().BeEmpty(Describe(report));
    }

    [TestMethod]
    [DataRow("compiler", 200)]
    [DataRow("evaluator", 100)]
    [DataRow("json", 1000)]
    public void TargetSeedsRunWithoutFindings(string target, int budget)
    {
        var report = FuzzRunner.Run(FuzzTargets.Create(target), seed: 42, budget: budget, Seeds(target));

        report.Iterations.Should().Be(budget);
        report.Findings.Should().BeEmpty(Describe(report));
    }

    internal static IReadOnlyList<string> Seeds(string target) => FuzzSeeds.Read(RepoFile(FuzzSeeds.RelativePath(target)));

    internal static string Describe(FuzzReport report) =>
        string.Join("; ", report.Findings.Take(5).Select(f => $"#{f.Iteration} {f.Kind} {f.ExceptionType}: {f.Message} <{f.Input}>"));

    private static string RepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return Path.Combine(dir.FullName, relative);
            }
        }

        throw new InvalidOperationException("OpaNet.sln not found above the test output");
    }

    private sealed class PlantedTarget : IFuzzTarget
    {
        public string Name => "planted";

        public string Generate(Random random, int iteration) => iteration == 3 ? "boom" : $"in{random.Next(100)}";

        public FuzzResult Execute(string input, CancellationToken cancellationToken) =>
            input == "boom" ? throw new InvalidOperationException("planted") : FuzzResult.Ok;
    }

    /// <summary>Waits for the watchdog, then cancels; or, like a cancelled evaluation compared with a finished one, fails an invariant.</summary>
    private sealed class HangingTarget(bool throwInvariant = false) : IFuzzTarget
    {
        public string Name => "hanging";

        public TimeSpan Watchdog => TimeSpan.FromMilliseconds(1);

        public string Generate(Random random, int iteration) => "x";

        public FuzzResult Execute(string input, CancellationToken cancellationToken)
        {
            cancellationToken.WaitHandle.WaitOne();
            if (throwInvariant)
            {
                throw new FuzzInvariantException("ok differs from error:eval_cancel_error");
            }

            cancellationToken.ThrowIfCancellationRequested();
            return FuzzResult.Ok;
        }
    }

    /// <summary>Blocks on "stuck" without looking at the token, like a looping parser; disposing releases the worker.</summary>
    private sealed class StuckTarget : IFuzzTarget, IDisposable
    {
        private readonly ManualResetEventSlim release = new();

        public string Name => "stuck";

        public TimeSpan Watchdog => TimeSpan.FromMilliseconds(50);

        public List<string> Executed { get; } = [];

        public string Generate(Random random, int iteration) => "x";

        public FuzzResult Execute(string input, CancellationToken cancellationToken)
        {
            lock (this.Executed)
            {
                this.Executed.Add(input);
            }

            if (input == "stuck")
            {
                this.release.Wait(CancellationToken.None);
            }

            return FuzzResult.Ok;
        }

        public void Dispose() => this.release.Set();
    }
}
