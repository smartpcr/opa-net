// -----------------------------------------------------------------------
// <copyright file="WorkflowGuardTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Every workflow step that pushes NuGet packages is gated on <c>vars.OPANET_PUBLISH_ENABLED == 'true'</c>,
/// because the <c>OpaNet</c> package depends on not-yet-published engine packages. The workflows are read
/// as plain text from embedded resources; no YAML parser is referenced at this stage.
/// </summary>
[TestClass]
public sealed class WorkflowGuardTests
{
    private const string PushCommand = "dotnet nuget push";
    private const string PublishGate = "vars.OPANET_PUBLISH_ENABLED == 'true'";

    // architecture.md 1.2: every packable library plus the OpaNet.Cli tool package (command opanet).
    private static readonly string[] PackageIds =
    [
        "OpaNet.Syntax",
        "OpaNet.Compiler",
        "OpaNet.Runtime",
        "OpaNet.Builtins.Crypto",
        "OpaNet.Builtins.Net",
        "OpaNet.Builtins.GraphQL",
        "OpaNet.Builtins.JsonSchema",
        "OpaNet.Bundles",
        "OpaNet",
        "OpaNet.LanguageServer",
        "OpaNet.Cli",
    ];

    public static IEnumerable<object[]> WorkflowResources =>
    [
        ["workflows/build.yml"],
        ["workflows/release.yml"],
    ];

    [TestMethod]
    [DynamicData(nameof(WorkflowResources))]
    public void EveryNuGetPushStep_IsGatedOnPublishVariable(string resourceName)
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName);

        var pushSteps = SplitSteps(text).Where(s => s.Body.Contains(PushCommand, StringComparison.Ordinal)).ToList();

        pushSteps.Should().NotBeEmpty($"{resourceName} is expected to contain a step that runs '{PushCommand}'");
        foreach (var step in pushSteps)
        {
            var condition = step.Lines
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.StartsWith("if:", StringComparison.Ordinal));

            condition.Should().NotBeNull($"step '{step.Name}' in {resourceName} pushes packages and must have an 'if:'");
            condition.Should().Contain(PublishGate, $"step '{step.Name}' in {resourceName} must be gated on publication approval");
        }
    }

    [TestMethod]
    [DynamicData(nameof(WorkflowResources))]
    public void PackStep_PacksEveryPackableProject_AndVerifiesEachPackage(string resourceName)
    {
        var steps = SplitSteps(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName)).ToList();

        var packSteps = steps.Where(s => s.Body.Contains("dotnet pack", StringComparison.Ordinal)).ToList();
        packSteps.Should().ContainSingle($"{resourceName} packs in one step");
        var packed = Regex.Matches(packSteps[0].Body, @"src/(?<id>[A-Za-z.]+)/\k<id>\.csproj")
            .Select(m => m.Groups["id"].Value)
            .ToList();
        packed.Should().HaveCountGreaterThan(1, "the pack step must pack more than one project");
        packed.Should().BeEquivalentTo(PackageIds, $"{resourceName} packs each packable project of architecture.md 1.2 plus OpaNet.Cli");

        var verify = steps.Where(s => s.Body.Contains("scripts/verify-packages.ps1", StringComparison.Ordinal)).ToList();
        verify.Should().ContainSingle($"{resourceName} verifies the packed set with scripts/verify-packages.ps1");
        var expected = Regex.Match(verify[0].Body, @"-ExpectedPackageId\s+(?<ids>[A-Za-z.,]+)").Groups["ids"].Value;
        expected.Split(',').Should().BeEquivalentTo(PackageIds, "verify-packages.ps1 must expect exactly the packed set");
    }

    [TestMethod]
    public void SplitSteps_SeparatesBlocksAtEachNameEntry()
    {
        const string yaml = """
            jobs:
              build:
                steps:
                  - name: First
                    run: echo one
                  - name: Push
                    if: vars.OPANET_PUBLISH_ENABLED == 'true'
                    run: dotnet nuget push x.nupkg
            """;

        var steps = SplitSteps(yaml).ToList();

        steps.Select(s => s.Name).Should().Equal("First", "Push");
        steps[0].Body.Should().NotContain(PushCommand);
        steps[1].Body.Should().Contain(PushCommand).And.Contain(PublishGate);
    }

    private static IEnumerable<WorkflowStep> SplitSteps(string yaml)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        WorkflowStep? current = null;
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("- name:", StringComparison.Ordinal))
            {
                if (current is not null)
                {
                    yield return current;
                }

                current = new WorkflowStep(trimmed["- name:".Length..].Trim());
            }

            current?.Lines.Add(line);
        }

        if (current is not null)
        {
            yield return current;
        }
    }

    private sealed class WorkflowStep(string name)
    {
        public string Name { get; } = name;

        public List<string> Lines { get; } = [];

        public string Body => string.Join('\n', this.Lines);
    }
}
