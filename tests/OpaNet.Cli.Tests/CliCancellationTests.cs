// -----------------------------------------------------------------------
// <copyright file="CliCancellationTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary><see cref="CliRunContext.Cancellation"/>: a cancelled run exits with <see cref="ExitCodes.Cancelled"/>.</summary>
[TestClass]
public sealed class CliCancellationTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    [TestMethod]
    [DataRow("eval data.p.allow -d policy.rego")]
    [DataRow("fmt policy.rego")]
    [DataRow("check policy.rego")]
    [DataRow("parse policy.rego")]
    [DataRow("build -b policy.rego -o out.tar.gz")]
    public void CancelledBeforeTheRun_ExitsCancelledWithoutOutput(string commandLine)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var console = new StringConsole();

        var exit = CliApp.Run(commandLine.Split(' '), new CliRunContext(console, Files()) { Cancellation = cancellation.Token });

        exit.Should().Be(ExitCodes.Cancelled);
        console.StdOut.Should().BeEmpty();
        console.StdErr.Should().Be("error: cancelled\n");
    }

    [TestMethod]
    public void CancelledDuringEvaluation_ExitsCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        using var builtin = new BlockingBuiltin();
        var console = new StringConsole();
        var context = new CliRunContext(console, Files())
        {
            Cancellation = cancellation.Token,
            ConfigureBuiltins = registry => registry.Add(builtin),
        };

        var run = Task.Run(() => CliApp.Run(["eval", "--capabilities", "block-caps.json", BlockingBuiltin.Query], context));
        builtin.Entered.Wait(Budget).Should().BeTrue("the evaluation reaches the blocking builtin");
        run.IsCompleted.Should().BeFalse();
        cancellation.Cancel();

        run.Wait(Budget).Should().BeTrue("a cancelled evaluation ends");
        run.Result.Should().Be(ExitCodes.Cancelled);
        console.StdOut.Should().BeEmpty();
        console.StdErr.Should().Be("error: cancelled\n");
    }

    [TestMethod]
    public void CancelledBetweenFiles_KeepsTheOutputSoFarAndStops()
    {
        using var cancellation = new CancellationTokenSource();
        var console = new StringConsole();

        // The first read cancels the run: fmt finishes that file and stops before the next one.
        var files = new CancellingView(Files(), cancellation);
        var exit = CliApp.Run(["fmt", "policy.rego", "other.rego"], new CliRunContext(console, files) { Cancellation = cancellation.Token });

        exit.Should().Be(ExitCodes.Cancelled);
        console.StdOut.Should().Be("package p\n\nallow := true\n");
        console.StdErr.Should().Be("error: cancelled\n");
        files.Reads.Should().Equal("policy.rego");
    }

    [TestMethod]
    [DataRow("build -b policy.rego -o out.tar.gz", "policy.rego")]
    [DataRow("build policy.rego -o out.tar.gz", "policy.rego")]
    [DataRow("build -b bundle -o out.tar.gz", "bundle/a.rego")]
    public void CancelledBuild_StopsReadingAndWritesNoBundle(string commandLine, string firstRead)
    {
        using var cancellation = new CancellationTokenSource();
        var console = new StringConsole();

        // The first read cancels the build: it reads no further file, compiles nothing and writes no archive.
        var files = new CancellingView(Files(), cancellation);
        var exit = CliApp.Run(commandLine.Split(' '), new CliRunContext(console, files) { Cancellation = cancellation.Token });

        exit.Should().Be(ExitCodes.Cancelled, console.StdErr);
        console.StdOut.Should().BeEmpty();
        console.StdErr.Should().Be("error: cancelled\n");
        files.Reads.Should().Equal(firstRead);
        files.Writes.Should().BeEmpty();
        files.FileExists("out.tar.gz").Should().BeFalse();
    }

    [TestMethod]
    public void UncancelledBuild_StillWritesTheBundle()
    {
        var files = Files();
        var console = new StringConsole();

        var exit = CliApp.Run(["build", "-b", "bundle", "-o", "out.tar.gz"], new CliRunContext(console, files) { Cancellation = CancellationToken.None });

        exit.Should().Be(ExitCodes.Ok, console.StdErr);
        files.FileExists("out.tar.gz").Should().BeTrue();
    }

    [TestMethod]
    public void CancelledEval_StopsBetweenBundleFiles()
    {
        using var cancellation = new CancellationTokenSource();
        var console = new StringConsole();

        var files = new CancellingView(Files(), cancellation);
        var exit = CliApp.Run(["eval", "-b", "bundle", "data.a.x"], new CliRunContext(console, files) { Cancellation = cancellation.Token });

        exit.Should().Be(ExitCodes.Cancelled, console.StdErr);
        console.StdOut.Should().BeEmpty();
        files.Reads.Should().Equal("bundle/a.rego");
    }

    [TestMethod]
    public void UncancelledEvaluationError_IsStillAnError()
    {
        var console = new StringConsole();

        var exit = CliApp.Run(["eval", "-d", "conflict.rego", "data.c.x"], new CliRunContext(console, Files()) { Cancellation = CancellationToken.None });

        exit.Should().Be(ExitCodes.Error, console.StdOut + console.StdErr);
        console.StdOut.Should().Contain("eval_conflict_error");
        console.StdErr.Should().NotContain("cancelled");
    }

    private static InMemoryFileSystemView Files() =>
        new(new Dictionary<string, string>
        {
            ["policy.rego"] = "package p\n\nallow := true\n",
            ["other.rego"] = "package o\n\nx := 1\n",
            ["conflict.rego"] = "package c\n\nx := y if y := 1\n\nx := y if y := 2\n",
            ["bundle/a.rego"] = "package a\n\nx := 1\n",
            ["bundle/b.rego"] = "package b\n\ny := 2\n",
            ["block-caps.json"] =
                "{\"builtins\": [{\"name\": \"" + BlockingBuiltin.BuiltinName + "\", \"decl\": {\"type\": \"function\", \"args\": [], \"result\": {\"type\": \"boolean\"}}}]}",
        });

    // Signals its entry, then waits on the evaluation's token until the run is cancelled.
    private sealed class BlockingBuiltin : IBuiltinImplementation, IDisposable
    {
        public const string BuiltinName = "opanet_test_block";
        public const string Query = BuiltinName + "()";

        public ManualResetEventSlim Entered { get; } = new();

        public string Name => BuiltinName;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args)
        {
            this.Entered.Set();
            context.CancellationToken.WaitHandle.WaitOne();
            context.CancellationToken.ThrowIfCancellationRequested();
            return RegoBoolean.True;
        }

        public void Dispose() => this.Entered.Dispose();
    }

    private sealed class CancellingView(IFileSystemView inner, CancellationTokenSource cancellation) : IFileSystemView
    {
        public List<string> Reads { get; } = [];

        public List<string> Writes { get; } = [];

        public bool FileExists(string path) => inner.FileExists(path);

        public bool DirectoryExists(string path) => inner.DirectoryExists(path);

        public byte[] ReadAllBytes(string path)
        {
            this.Reads.Add(path);
            cancellation.Cancel();
            return inner.ReadAllBytes(path);
        }

        public void WriteAllBytes(string path, byte[] content)
        {
            this.Writes.Add(path);
            inner.WriteAllBytes(path, content);
        }

        public IReadOnlyList<string> EnumerateFiles(string directory) => inner.EnumerateFiles(directory);
    }
}
