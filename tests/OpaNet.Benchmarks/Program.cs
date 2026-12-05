// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Benchmarks;

using BenchmarkDotNet.Running;

/// <summary>
/// Entry point: <c>dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter '*'</c>. Running benchmarks is
/// informational only (A19); the gate only compiles this project and runs <c>BenchmarkSmokeTests</c>.
/// </summary>
public static class Program
{
    /// <summary>Runs the benchmarks selected by the BenchmarkDotNet command line.</summary>
    /// <param name="args">BenchmarkDotNet switcher arguments (for example <c>--filter '*' --job short</c>).</param>
    public static void Main(string[] args) => BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
}
