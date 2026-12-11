// -----------------------------------------------------------------------
// <copyright file="SchedulerCase.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Reflection;
using System.Text.RegularExpressions;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;

/// <summary>
/// Ports upstream <c>TestScheduler</c> (<c>v1/test/scheduler/scheduler_test.go</c>, PAR-ENG-04) to one
/// <see cref="ConformanceCase"/>. The policy and the requested pod are the Go raw-string constants <c>policy</c> and
/// <c>requestedPod</c> of the vendored <c>scheduler_test.go</c>; the data is <c>testdata/data_10nodes_30pods.json</c>.
/// Upstream asserts that <c>data.opa.test.scheduler.fit</c> holds exactly 10 weights, each
/// <c>5.0138888888888888886</c>; the case wants that object, keyed by every node name the policy does not blacklist.
/// </summary>
public static partial class SchedulerCase
{
    /// <summary>Logical-name prefix of the embedded scheduler sources.</summary>
    public const string ResourcePrefix = EmbeddedCorpus.ResourcePrefix + "scheduler/";

    /// <summary>The weight upstream expects for every node.</summary>
    public const string ExpectedWeight = "5.0138888888888888886";

    /// <summary>The number of weights upstream expects.</summary>
    public const int ExpectedNodeCount = 10;

    private const string TestFile = "scheduler_test.go";

    private const string DataFile = "testdata/data_10nodes_30pods.json";

    // The only node the upstream policy's `blacklisted` set names.
    private const string BlacklistedNode = "127.0.0.1";

    /// <summary>Builds the scheduler case from the sources embedded in <paramref name="assembly"/>.</summary>
    /// <exception cref="InvalidDataException">A source is missing or no longer has the upstream shape.</exception>
    public static ConformanceCase Load(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var files = EmbeddedCorpus.LoadDirectory(assembly, ResourcePrefix);
        if (!files.TryGetValue(TestFile, out var test) || !files.TryGetValue(DataFile, out var dataBytes))
        {
            throw new InvalidDataException(
                $"'{ResourcePrefix}{TestFile}' and '{ResourcePrefix}{DataFile}' must be embedded in {assembly.GetName().Name}; re-run scripts/vendor-opa.ps1.");
        }

        var constants = RawStringConstants().Matches(EmbeddedCorpus.Text(test))
            .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["text"].Value, StringComparer.Ordinal);
        var policy = constants.GetValueOrDefault("policy") ?? throw new InvalidDataException($"{TestFile} has no 'policy' constant.");
        var pod = constants.GetValueOrDefault("requestedPod") ?? throw new InvalidDataException($"{TestFile} has no 'requestedPod' constant.");
        var data = RegoJson.Parse(dataBytes) as RegoObject ?? throw new InvalidDataException($"{DataFile} is not a JSON object.");

        var weight = RegoNumber.Parse(ExpectedWeight);
        var nodes = NodeNames(data).Where(n => n != BlacklistedNode).ToList();
        if (nodes.Count != ExpectedNodeCount)
        {
            throw new InvalidDataException($"{DataFile} names {nodes.Count} schedulable nodes; upstream TestScheduler expects {ExpectedNodeCount}.");
        }

        var fit = RegoObject.FromStringKeys(nodes.Select(n => new KeyValuePair<string, RegoValue>(n, weight)));
        return new ConformanceCase
        {
            File = TestFile,
            Index = 0,
            Id = $"{TestFile}#TestScheduler",
            Note = "TestScheduler",
            Query = "x = data.opa.test.scheduler.fit",
            Modules = [policy],
            Data = data,
            Input = RegoJson.Parse(pod),
            WantResult = [RegoObject.FromStringKeys([new("x", fit)])],
        };
    }

    private static IEnumerable<string> NodeNames(RegoObject data) =>
        data.Get("nodes") is RegoObject nodes
            ? nodes.Values.Select(n => (n as RegoObject)?.Get("metadata") is RegoObject meta && meta.Get("name") is RegoString name
                ? name.Value
                : throw new InvalidDataException($"{DataFile}: a node has no metadata.name."))
            : throw new InvalidDataException($"{DataFile} has no 'nodes' object.");

    [GeneratedRegex(@"^\s*(?<name>\w+)\s*=\s*`(?<text>[^`]*)`", RegexOptions.Multiline)]
    private static partial Regex RawStringConstants();
}
