// -----------------------------------------------------------------------
// <copyright file="CliRunContextTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli.Tests;

using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NodaTime;
using OpaNet.Rego.Runtime;

/// <summary>
/// Stage 4.1 (AD-10, HC-19, S-12): the additive <see cref="CliApp.Run(string[], CliRunContext)"/> overload, the
/// three-argument overload delegating to it unchanged, and a run reading its environment and clock only from the context.
/// </summary>
[TestClass]
public sealed class CliRunContextTests
{
    private const string Probe = "OPANET_PROBE";
    private static readonly DateTimeOffset ContextInstant = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [TestMethod]
    [DataRow("eval -d policy.rego data.p")]
    [DataRow("eval -d policy.rego --format pretty data.p")]
    [DataRow("eval -d broken.rego data.b")]
    [DataRow("eval --no-such-flag data.p")]
    [DataRow("check broken.rego")]
    [DataRow("fmt policy.rego")]
    [DataRow("parse policy.rego")]
    public void ThreeArgumentOverload_DelegatesWithIdenticalOutput(string commandLine)
    {
        var args = commandLine.Split(' ');
        var oldConsole = new StringConsole();
        var newConsole = new StringConsole();

        var oldExit = CliApp.Run(args, oldConsole, Files());
        var newExit = CliApp.Run(args, new CliRunContext(newConsole, Files()));

        newExit.Should().Be(oldExit);
        newConsole.StdOut.Should().Be(oldConsole.StdOut);
        newConsole.StdErr.Should().Be(oldConsole.StdErr);
        (oldConsole.StdOut + oldConsole.StdErr).Should().NotBeEmpty();
    }

    [TestMethod]
    public void Environment_ComesOnlyFromTheContext()
    {
        var previous = Environment.GetEnvironmentVariable(Probe);
        Environment.SetEnvironmentVariable(Probe, "process");
        try
        {
            var injected = new CliRunContext(new StringConsole(), Files())
            {
                Environment = new Dictionary<string, string>(StringComparer.Ordinal) { [Probe] = "ctx" },
            };
            var omitted = new CliRunContext(new StringConsole(), Files());

            injected.Environment[Probe].Should().Be("ctx");
            omitted.Environment.Should().NotContainKey(Probe, "an omitted environment is empty, not the process's");
            CliApp.ProcessEnvironment()[Probe].Should().Be("process", "only the three-argument overload snapshots the process");
            CliApp.Run(["eval", "-d", "policy.rego", "data.p"], injected).Should().Be(ExitCodes.Ok);
            CliApp.Run(["eval", "-d", "policy.rego", "data.p"], omitted).Should().Be(ExitCodes.Ok);
            injected.Environment.Should().Equal(new Dictionary<string, string> { [Probe] = "ctx" }, "a run never writes the context's environment");
            omitted.Environment.Should().BeEmpty("a run never fills an omitted environment from the process");
        }
        finally
        {
            Environment.SetEnvironmentVariable(Probe, previous);
        }
    }

    [TestMethod]
    public void CliSources_ReadTheProcessEnvironmentOnlyInTheThreeArgumentOverload_AndNeverTheRealClock()
    {
        var sources = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "OpaNet.Cli"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllText, StringComparer.Ordinal);
        var environmentRead = new Regex(@"\bEnvironment\s*\.\s*(?:GetEnvironmentVariables?|ExpandEnvironmentVariables)\b");
        var realClock = new Regex(@"\b(?:DateTime(?:Offset)?\s*\.\s*(?:Utc)?Now|SystemClock|Stopwatch|Environment\s*\.\s*TickCount(?:64)?)\b");
        var systemTime = new Regex(@"\bTimeProvider\s*\.\s*System\b");

        sources.Should().ContainKeys("CliApp.cs", "CliRunContext.cs", "Commands.cs");
        sources.Where(s => environmentRead.IsMatch(s.Value)).Select(s => (s.Key, environmentRead.Matches(s.Value).Count))
            .Should().Equal(("CliApp.cs", 1));
        sources.Where(s => s.Value.Contains("ProcessEnvironment(", StringComparison.Ordinal)).Select(s => s.Key).Should().Equal("CliApp.cs");
        Regex.Matches(sources["CliApp.cs"], @"\bProcessEnvironment\s*\(").Should().HaveCount(2, "its declaration and the three-argument overload");
        sources.Where(s => realClock.IsMatch(s.Value)).Select(s => s.Key).Should().BeEmpty();
        sources.Where(s => systemTime.IsMatch(s.Value)).Select(s => s.Key).Should().Equal("CliRunContext.cs");
    }

    [TestMethod]
    public void TimeProvider_IsTheClockOfTheRunsBuiltins()
    {
        var console = new StringConsole();
        var context = new CliRunContext(console, Files())
        {
            TimeProvider = new FixedTimeProvider(ContextInstant),
            ConfigureBuiltins = registry => registry.Add(new NowBuiltin()),
        };

        var exit = CliApp.Run(["eval", "--capabilities", "now-caps.json", "--format", "pretty", NowBuiltin.Query], context);

        exit.Should().Be(ExitCodes.Ok, console.StdOut + console.StdErr);
        console.StdOut.Should().Be(Nanoseconds(ContextInstant) + "\n");
    }

    [TestMethod]
    public void Services_WinOverTimeProviderForBuiltins()
    {
        var servicesInstant = ContextInstant.AddDays(1);
        var console = new StringConsole();
        var context = new CliRunContext(console, Files())
        {
            TimeProvider = new FixedTimeProvider(ContextInstant),
            Services = BuiltinServices.Default with { Clock = new FixedClock(servicesInstant) },
            ConfigureBuiltins = registry => registry.Add(new NowBuiltin()),
        };

        var exit = CliApp.Run(["eval", "--capabilities", "now-caps.json", "--format", "pretty", NowBuiltin.Query], context);

        exit.Should().Be(ExitCodes.Ok, console.StdOut + console.StdErr);
        console.StdOut.Should().Be(Nanoseconds(servicesInstant) + "\n");
    }

    [TestMethod]
    public void ConfigureBuiltins_EditsTheRegistryOfEveryEngineOfTheRun()
    {
        var calls = 0;
        var console = new StringConsole();
        var context = new CliRunContext(console, Files())
        {
            ConfigureBuiltins = registry =>
            {
                calls++;
                registry.Remove("count");
            },
        };

        var exit = CliApp.Run(["eval", "count([1, 2])"], context);

        exit.Should().Be(ExitCodes.Error);
        console.StdOut.Should().Contain("undefined function count");
        calls.Should().Be(1);
        CliApp.Run(["eval", "count([1, 2])"], new CliRunContext(new StringConsole(), Files())).Should().Be(ExitCodes.Ok);
    }

    [TestMethod]
    public void PublicSurface_GainsOnlyTheContextAndItsOverload()
    {
        var assembly = typeof(CliApp).Assembly;
        var runs = typeof(CliApp).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)))
            .Order(StringComparer.Ordinal);

        assembly.GetExportedTypes().Select(t => t.Name).Order(StringComparer.Ordinal).Should().Equal(
            "CliApp", "CliRunContext", "ExitCodes", "IConsole", "IFileSystemView", "InMemoryFileSystemView",
            "PhysicalFileSystemView", "StringConsole", "SystemConsole");
        runs.Should().Equal("String[],CliRunContext", "String[],IConsole,IFileSystemView");
    }

    private static string Nanoseconds(DateTimeOffset instant) =>
        (instant.ToUnixTimeMilliseconds() * 1_000_000L).ToString(CultureInfo.InvariantCulture);

    private static InMemoryFileSystemView Files() =>
        new(new Dictionary<string, string>
        {
            ["policy.rego"] = "package p\n\nallow := true\n",
            ["broken.rego"] = "package b\n\nx if {\n",
            ["now-caps.json"] =
                "{\"builtins\": [{\"name\": \"" + NowBuiltin.BuiltinName + "\", \"decl\": {\"type\": \"function\", \"args\": [], \"result\": {\"type\": \"number\"}}}]}",
        });

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new AssertFailedException("OpaNet.sln not found above " + AppContext.BaseDirectory);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public Instant GetCurrentInstant() => Instant.FromDateTimeOffset(now);
    }

    // Returns the evaluation instant, which the evaluator reads once from the engine's BuiltinServices.Clock.
    private sealed class NowBuiltin : IBuiltinImplementation
    {
        public const string BuiltinName = "opanet_test_now_ns";
        public const string Query = BuiltinName + "()";

        public string Name => BuiltinName;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args) =>
            RegoNumber.FromInt64(context.Now.ToUnixTimeTicks() * 100);
    }
}
