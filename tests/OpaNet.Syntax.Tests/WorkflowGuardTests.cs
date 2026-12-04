// -----------------------------------------------------------------------
// <copyright file="WorkflowGuardTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Reflection;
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
