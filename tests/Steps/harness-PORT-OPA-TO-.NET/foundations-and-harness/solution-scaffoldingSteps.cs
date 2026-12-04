// -----------------------------------------------------------------------
// <copyright file="solution-scaffoldingSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.foundations_and_harness;

using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>solution-scaffolding.feature</c> (Stage 1.1, scenarios E2E-P1-01..04).
/// Reqnroll creates a new instance per scenario, so instance state never leaks between scenarios.
/// </summary>
[Binding]
public sealed class SolutionScaffoldingSteps
{
    private const string WorkflowResourcePrefix = ".github/";

    private static readonly string[] ForbiddenEnginePrefixes =
    [
        "OpenTelemetry",
        "Microsoft.AspNetCore",
        "Microsoft.Extensions.Logging",
        "Serilog",
    ];

    private readonly List<string> engineAssemblyNames = [];
    private readonly Dictionary<string, string?> frameworkNames = new(StringComparer.Ordinal);

    private string? layeringSubject;
    private IReadOnlyList<string> subjectReferences = [];
    private IReadOnlySet<string> subjectDeclared = new HashSet<string>();

    private TempDirFixture? fixture;
    private string? fixturePath;
    private string? writtenFile;
    private bool fileExistedBeforeDispose;
    private string? writtenContentBeforeDispose;

    private string? workflowName;
    private string? workflowText;
    private List<WorkflowStep> workflowSteps = [];

    [AfterScenario]
    public void DisposeFixture() => this.fixture?.Dispose();

    // ---------------- E2E-P1-01 net10-only outputs ----------------
    [Given("the built OpaNet engine assemblies")]
    public void GivenTheBuiltOpaNetEngineAssemblies(DataTable table)
    {
        this.engineAssemblyNames.AddRange(table.Rows.Select(r => r["Assembly"]));
        this.engineAssemblyNames.Should().NotBeEmpty();
    }

    [When("each engine assembly is loaded and its TargetFrameworkAttribute is read")]
    public void WhenEachEngineAssemblyIsLoaded()
    {
        foreach (var name in this.engineAssemblyNames)
        {
            var assembly = Assembly.Load(new AssemblyName(name));
            assembly.GetName().Name.Should().Be(name);
            this.frameworkNames[name] = assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
        }
    }

    [Then("every FrameworkName equals {string}")]
    public void ThenEveryFrameworkNameEquals(string expected)
    {
        this.frameworkNames.Should().HaveCount(this.engineAssemblyNames.Count);
        foreach (var (name, framework) in this.frameworkNames)
        {
            framework.Should().Be(expected, $"{name} must target net10.0 only (D2, C-20)");
        }
    }

    [Then("no FrameworkName starts with {string}")]
    public void ThenNoFrameworkNameStartsWith(string prefix)
    {
        this.frameworkNames.Values.Should().NotContain(f => f == null || f.StartsWith(prefix, StringComparison.Ordinal));
    }

    // ---------------- E2E-P1-02 LSP layering boundary ----------------
    [Given("the built {string} assembly")]
    public void GivenTheBuiltAssembly(string assemblyName)
    {
        this.layeringSubject = assemblyName;
        Assembly.Load(new AssemblyName(assemblyName)).Should().NotBeNull();
    }

    [When("its referenced assemblies and declared dependencies are enumerated")]
    public void WhenItsReferencesAreEnumerated()
    {
        var subject = this.layeringSubject!;
        this.subjectReferences = ReferencedAssemblyNames(subject);
        this.subjectDeclared = TransitiveDeclaredDependencies(subject);
    }

    [Then("the language server declares a dependency on {string} and {string}")]
    public void ThenTheLanguageServerDeclaresDependencyOn(string first, string second)
    {
        // Positive control: the declared graph is read correctly, so the negative checks are not vacuous.
        this.subjectDeclared.Should().Contain([first, second]);
    }

    [Then("no reference or declared dependency named {string} exists")]
    public void ThenNoReferenceNamedExists(string forbidden)
    {
        this.subjectReferences.Should().NotContain(forbidden, $"{this.layeringSubject} must not reference the evaluator");
        this.subjectDeclared.Should().NotContain(forbidden, $"{this.layeringSubject} must not depend on the evaluator, even transitively");
    }

    // The legacy wording stays bound until the feature line is updated to the logging-inclusive text.
    [Then("none of these engine libraries references an OpenTelemetry, ASP.NET Core or logging assembly")]
    [Then("none of these engine libraries references an OpenTelemetry or ASP.NET Core assembly")]
    public void ThenNoEngineLibraryReferencesTelemetryOrWeb(DataTable table)
    {
        var libraries = table.Rows.Select(r => r["Assembly"]).ToList();
        libraries.Should().NotBeEmpty();
        foreach (var library in libraries)
        {
            var offending = ReferencedAssemblyNames(library)
                .Concat(TransitiveDeclaredDependencies(library))
                .Where(n => ForbiddenEnginePrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            offending.Should().BeEmpty($"{library} must emit through System.Diagnostics only (C-26)");
        }
    }

    // ---------------- E2E-P1-03 temp dir fixture lifecycle ----------------
    [Given("a new TempDirFixture")]
    public void GivenANewTempDirFixture()
    {
        this.fixture = new TempDirFixture();
        this.fixturePath = this.fixture.Path;
        Directory.Exists(this.fixturePath).Should().BeTrue("the fixture creates its directory on construction");
    }

    [When("a test writes {string} into it and disposes the fixture")]
    public void WhenATestWritesIntoItAndDisposes(string fileName)
    {
        const string content = "package scaffolding\n\nimport rego.v2\n\nallow if true\n";
        this.writtenFile = this.fixture!.WriteFile(fileName, content);
        this.fileExistedBeforeDispose = File.Exists(this.writtenFile);
        this.writtenContentBeforeDispose = File.ReadAllText(this.writtenFile);

        this.fixture.Dispose();
        this.fixture = null;
    }

    [Then("the file existed under the OS temp directory {string} root during the test")]
    public void ThenTheFileExistedUnderTempRoot(string rootName)
    {
        var expectedRoot = Path.Combine(Path.GetFullPath(Path.GetTempPath()), rootName);

        this.fileExistedBeforeDispose.Should().BeTrue();
        this.writtenContentBeforeDispose.Should().Contain("package scaffolding");
        Path.GetDirectoryName(this.writtenFile).Should().Be(this.fixturePath);
        Path.GetDirectoryName(Path.GetFullPath(this.fixturePath!)).Should().Be(
            Path.TrimEndingDirectorySeparator(expectedRoot),
            "the fixture directory is a direct <guid> child of Path.GetTempPath()/opanet-tests");
        Guid.TryParse(Path.GetFileName(this.fixturePath), out _).Should().BeTrue("the leaf directory is a per-test guid");
    }

    [Then("the fixture directory no longer exists after dispose")]
    public void ThenTheFixtureDirectoryNoLongerExists()
    {
        File.Exists(this.writtenFile).Should().BeFalse();
        Directory.Exists(this.fixturePath).Should().BeFalse();
    }

    // ---------------- E2E-P1-04 publication gated ----------------
    [Given("the committed workflow {string} embedded in the test assembly")]
    public void GivenTheCommittedWorkflow(string workflowPath)
    {
        workflowPath.Should().StartWith(WorkflowResourcePrefix);
        this.workflowName = workflowPath;
        this.workflowText = EmbeddedResources.ReadText(
            typeof(SolutionScaffoldingSteps).Assembly,
            workflowPath[WorkflowResourcePrefix.Length..]);
        this.workflowText.Should().NotBeNullOrWhiteSpace();
    }

    [Given("a workflow text with a {string} step that has no publication if:")]
    public void GivenASyntheticUngatedWorkflow(string pushCommand)
    {
        this.workflowName = "synthetic.yml";
        this.workflowText = $"""
            jobs:
              publish:
                steps:
                  - name: Build
                    run: dotnet build
                  - name: Push
                    if: github.ref == 'refs/heads/main'
                    run: {pushCommand} ./packages/*.nupkg
            """;
    }

    [When("the workflow is split into {string} step blocks as plain text")]
    public void WhenTheWorkflowIsSplit(string marker)
    {
        this.workflowSteps = SplitSteps(this.workflowText!, marker).ToList();
        this.workflowSteps.Should().NotBeEmpty($"{this.workflowName} must contain '{marker}' step blocks");
    }

    [Then("the workflow has at least one step whose run contains {string}")]
    public void ThenTheWorkflowHasAPushStep(string command)
    {
        this.workflowSteps.Should().Contain(s => s.Body.Contains(command, StringComparison.Ordinal));
    }

    [Then("every step whose run contains {string} has an if: containing {string}")]
    public void ThenEveryPushStepIsGated(string command, string gate)
    {
        UngatedSteps(this.workflowSteps, command, gate).Should().BeEmpty(
            $"every step in {this.workflowName} that runs '{command}' must be gated on {gate}");
    }

    [Then("the guard reports the step {string} as ungated")]
    public void ThenTheGuardReportsUngated(string stepName)
    {
        UngatedSteps(this.workflowSteps, "dotnet nuget push", "vars.OPANET_PUBLISH_ENABLED == 'true'")
            .Should().Equal(stepName);
    }

    private static IEnumerable<string> UngatedSteps(IEnumerable<WorkflowStep> steps, string command, string gate) =>
        steps
            .Where(s => s.Body.Contains(command, StringComparison.Ordinal))
            .Where(s => !(s.Lines
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.StartsWith("if:", StringComparison.Ordinal))
                ?.Contains(gate, StringComparison.Ordinal) ?? false))
            .Select(s => s.Name);

    private static IEnumerable<WorkflowStep> SplitSteps(string yaml, string marker)
    {
        WorkflowStep? current = null;
        foreach (var line in yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith(marker, StringComparison.Ordinal))
            {
                if (current is not null)
                {
                    yield return current;
                }

                current = new WorkflowStep(trimmed[marker.Length..].Trim());
            }

            current?.Lines.Add(line);
        }

        if (current is not null)
        {
            yield return current;
        }
    }

    private static IReadOnlyList<string> ReferencedAssemblyNames(string assemblyName) =>
        Assembly.Load(new AssemblyName(assemblyName))
            .GetReferencedAssemblies()
            .Select(r => r.Name ?? string.Empty)
            .ToList();

    // The compiler emits an AssemblyRef only for used types, so GetReferencedAssemblies alone is vacuous while
    // the engine projects are near-empty. The SDK-generated .deps.json of this test assembly records every
    // declared ProjectReference/PackageReference, so it is checked as well.
    private static IReadOnlySet<string> TransitiveDeclaredDependencies(string library)
    {
        var graph = DeclaredGraph.Value;
        graph.Should().ContainKey(library, "every engine library is in the test assembly's .deps.json");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(graph[library]);
        while (pending.Count > 0)
        {
            var next = pending.Pop();
            if (seen.Add(next) && graph.TryGetValue(next, out var deps))
            {
                foreach (var dep in deps)
                {
                    pending.Push(dep);
                }
            }
        }

        return seen;
    }

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> DeclaredGraph = new(() =>
    {
        var name = typeof(SolutionScaffoldingSteps).Assembly.GetName().Name;
        var depsPath = Path.Combine(AppContext.BaseDirectory, $"{name}.deps.json");

        using var document = JsonDocument.Parse(File.ReadAllText(depsPath));
        var target = document.RootElement.GetProperty("targets").EnumerateObject().First().Value;

        var graph = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in target.EnumerateObject())
        {
            graph[entry.Name.Split('/')[0]] = entry.Value.TryGetProperty("dependencies", out var d)
                ? d.EnumerateObject().Select(p => p.Name).ToList()
                : [];
        }

        return graph;
    });

    private sealed class WorkflowStep(string name)
    {
        public string Name { get; } = name;

        public List<string> Lines { get; } = [];

        public string Body => string.Join('\n', this.Lines);
    }
}
