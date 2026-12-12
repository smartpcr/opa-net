// -----------------------------------------------------------------------
// <copyright file="LoadLargeDataBenchmarks.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Benchmarks;

using System.Text.Json;
using BenchmarkDotNet.Attributes;
using OpaNet.Rego.Cli;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;

/// <summary>
/// The three load paths of a large data document (DAT-016, catalog PAR-STO-02): <see cref="RegoEngineBuilder.AddData"/>,
/// the data-file loader of <c>opanet eval -d</c> and the bundle-directory loader of <c>opanet eval -b</c>, all in
/// process. Each returns DAT-016's query result as JSON, <c>[100000,"u99999",10000]</c>; no timing threshold is set
/// (A19, NG-8).
/// </summary>
[MemoryDiagnoser]
public class LoadLargeDataBenchmarks
{
    /// <summary>The number of generated users.</summary>
    public const int UserCount = 100_000;

    /// <summary>DAT-016's query: the user count, the last id and the number of users with role <c>r3</c>.</summary>
    public const string Query = """[count(data.users), data.users[count(data.users) - 1].id, count([u | some u in data.users; "r3" in u.roles])]""";

    private string root = null!;
    private byte[] data = null!;

    /// <summary>Writes <c>data.json</c> and the <c>bundle/</c> directory (roots <c>users</c>) under a fresh temp directory.</summary>
    [GlobalSetup]
    public void Setup()
    {
        this.root = Directory.CreateTempSubdirectory("opanet-bench-").FullName;
        using (var buffer = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteStartArray("users");
                for (var i = 0; i < UserCount; i++)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", $"u{i}");
                    writer.WriteStartArray("roles");
                    writer.WriteStringValue($"r{i % 10}");
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            this.data = buffer.ToArray();
        }

        File.WriteAllBytes(Path.Combine(this.root, "data.json"), this.data);
        var bundle = Directory.CreateDirectory(Path.Combine(this.root, "bundle")).FullName;
        File.WriteAllBytes(Path.Combine(bundle, "data.json"), this.data);
        File.WriteAllText(Path.Combine(bundle, ".manifest"), """{"roots": ["users"]}""");
    }

    /// <summary>Deletes the temp directory <see cref="Setup"/> created.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        if (this.root is not null && Directory.Exists(this.root))
        {
            Directory.Delete(this.root, recursive: true);
        }
    }

    /// <summary>Loads the document with <see cref="RegoEngineBuilder.AddData"/> and evaluates the query.</summary>
    /// <returns>The query result as JSON.</returns>
    [Benchmark]
    public async Task<string> LoadLargeDataEngine()
    {
        using var document = JsonDocument.Parse(this.data);
        var engine = new RegoEngineBuilder().AddData(document).Build();
        var result = await engine.Prepare(Query).EvaluateAsync();
        return RegoJson.ToJsonString(result.Results[0].Expressions[0].Value);
    }

    /// <summary>Loads <c>data.json</c> as <c>opanet eval -d data.json</c> does and evaluates the query.</summary>
    /// <returns>The query result as JSON.</returns>
    [Benchmark]
    public string LoadLargeDataFile() => this.Eval("-d", "data.json");

    /// <summary>Loads the <c>bundle/</c> directory as <c>opanet eval -b bundle/</c> does and evaluates the query.</summary>
    /// <returns>The query result as JSON.</returns>
    [Benchmark]
    public string LoadLargeDataBundle() => this.Eval("-b", "bundle");

    private string Eval(string flag, string path)
    {
        var console = new StringConsole();
        var exit = CliApp.Run(["eval", flag, path, "--format", "json", Query], new CliRunContext(console, new PhysicalFileSystemView(this.root)));
        if (exit != 0)
        {
            throw new InvalidOperationException($"opanet eval {flag} {path} exited {exit}: {console.StdErr}");
        }

        using var output = JsonDocument.Parse(console.StdOut);
        var value = output.RootElement.GetProperty("result")[0].GetProperty("expressions")[0].GetProperty("value");
        return RegoJson.ToJsonString(RegoJson.FromJsonElement(value));
    }
}
