// -----------------------------------------------------------------------
// <copyright file="acceptance-test-host-projectSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:IMPLEMENT-E2E-USING-" is not a legal C# identifier (':' and '-'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpaNet.TestFixtures;
using Reqnroll;
using DesignerProgram = OpaNet.Rego.Designer.Program;
using MsTest = Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Step definitions for <c>acceptance-test-host-project.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Harness Foundation H0", Stage 1.1 Acceptance Test Host Project). The generated suites are reflected over in-process
/// (the E2E project references <c>OpaNet.Acceptance.MsTest</c>); the TRX scenarios run the real
/// <c>dotnet test --no-build</c> of each acceptance project into a <see cref="TempDirFixture"/> and parse the TRX it
/// writes (<c>service:vstest-trx</c>). Reqnroll creates a new instance per scenario; only the nested runs are cached
/// (per project, filter and unset variables) so scenarios that make the same run share it. The OTLP isolation scenario
/// invokes this assembly's own <c>[ModuleInitializer]</c> hook and starts the real designer host on <c>TestServer</c>.
/// </summary>
[Binding]
public sealed class AcceptanceTestHostProjectSteps
{
    private const string SuitesNamespace = "OpaNet.Acceptance.Suites";
    private const string GeneratedAssemblyName = "OpaNet.Acceptance.MsTest";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string FeatureTitle = "harness_foundation_h0_acceptance_test_host_project";
    private const string HostTelemetryType = "OpaNet.Rego.Designer.HostTelemetry";
    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(10);

    // The journal of an outer CI run must not receive lines from the nested runs, and an outer acceptance-process job
    // must not make the ci-only canary pass. Unsetting both always also lets ES-1.02 and ES-1.03 share one cached run.
    private static readonly string[] AlwaysUnset = ["OPANET_ACCEPTANCE_JOURNAL", "OPANET_ACCEPTANCE_PROCESS"];

    private static readonly HashSet<string> ExcludedScanDirectories = new(["bin", "obj", "node_modules"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PinMetadata = new(["Version", "VersionOverride"], StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, Lazy<Task<TrxRun>>> Runs = new(StringComparer.Ordinal);
    private static readonly Lazy<Assembly> GeneratedAssembly = new(LoadGeneratedAssembly);
    private static readonly object FixtureLock = new();
    private static TempDirFixture? runFixture;

    private readonly IReqnrollOutputHelper output;
    private readonly SortedSet<string> unsetVariables = new(StringComparer.Ordinal);

    // The OTLP scenario's process-wide variables, with their values before the scenario, restored after it.
    private readonly Dictionary<string, string?> savedVariables = new(StringComparer.Ordinal);

    private Assembly? generated;
    private List<Type> suiteClasses = [];
    private Assembly? msTestFramework;
    private Type? suiteClass;
    private HashSet<string> categories = [];
    private TrxRun? lastRun;
    private MethodInfo? moduleInitializer;
    private WebApplicationFactory<DesignerProgram>? designerHost;

    public AcceptanceTestHostProjectSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration =>
        typeof(AcceptanceTestHostProjectSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    [AfterTestRun]
    public static void DisposeRunFixture()
    {
        lock (FixtureLock)
        {
            runFixture?.Dispose();
            runFixture = null;
        }
    }

    [AfterScenario]
    [Scope(Feature = FeatureTitle)]
    public async Task RestoreAmbientTelemetryAsync()
    {
        if (this.designerHost is not null)
        {
            await this.designerHost.DisposeAsync();
            this.designerHost = null;
        }

        foreach (var (name, value) in this.savedVariables)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        this.savedVariables.Clear();
    }

    // ---------------- Generated suites compile on MSTest 3.6.4 ----------------
    [Given("the {string} assembly built in the configuration of this test run")]
    public void GivenTheGeneratedAssembly(string assemblyName)
    {
        this.generated = GeneratedAssembly.Value;
        this.generated.GetName().Name.Should().Be(assemblyName);
        this.output.WriteLine($"loaded {this.generated.Location}");
        this.generated.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            .Should().Be(BuildConfiguration, "the generated assembly is built with the configuration under test");
    }

    [When("the {string} namespace and the loaded MSTest framework assembly are reflected over")]
    public void WhenTheNamespaceIsReflectedOver(string ns)
    {
        this.generated.Should().NotBeNull();
        this.suiteClasses = this.generated!.GetTypes().Where(type => type.Namespace == ns).ToList();
        this.msTestFramework = typeof(MsTest.TestMethodAttribute).Assembly;
    }

    [Then("exactly {int} {string} test classes are found, one per suite file in {string}")]
    public void ThenExactlySuiteClassesAreFound(int count, string prefix, string suitesDirectory)
    {
        var suites = this.suiteClasses.Where(type => type.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        var suiteFiles = Directory.GetFiles(RepoPath(suitesDirectory), "*.yml");

        suiteFiles.Should().HaveCount(count, "{0} holds the suites the generator reads", suitesDirectory);
        suites.Should().HaveCount(count, "the generator emits one {0}<id> class per suite file", prefix);
        suites.Should().OnlyContain(type => type.GetCustomAttribute<MsTest.TestClassAttribute>() != null);
        suites.Should().OnlyContain(type => TestMethods(type).Any(), "every suite has at least one case");
    }

    [Then("the loaded MSTest framework assembly version is {string}")]
    public void ThenTheMsTestVersionIs(string version)
    {
        this.msTestFramework.Should().NotBeNull();
        var informational = this.msTestFramework!.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        informational.Should().NotBeNull();
        informational!.Split('+')[0].Should().Be(version, "MSTest stays at the repository's {0} (AD-2, HC-3)", version);
    }

    [Then("the generated assembly references the loaded MSTest framework assembly")]
    public void ThenTheGeneratedAssemblyReferencesTheLoadedMsTest()
    {
        var framework = this.msTestFramework!.GetName();
        this.generated!.GetReferencedAssemblies()
            .Should().Contain(
                reference => reference.Name == framework.Name && reference.Version == framework.Version,
                "the generated suites compile against the same {0} the test run loads", framework.Name);
    }

    [Then("no .csproj under the repository sets a PackageReference Version or VersionOverride")]
    public void ThenNoProjectPinsAPackageVersion()
    {
        var projects = ProjectFiles(RepoRoot).ToList();
        projects.Should().NotBeEmpty("the repository has .csproj files under {0}", RepoRoot);
        this.output.WriteLine($"scanned {projects.Count} .csproj files under {RepoRoot}");
        projects.SelectMany(PackageVersionPins).Should().BeEmpty(
            "package versions come only from Directory.Packages.props and Directory.Build.props (Stage 1.1 step 1, AD-2, HC-3)");
    }

    // ---------------- Every generated method carries its effective tags as categories ----------------
    [Given("the generated suite class for {string} with suite tags {string}")]
    public void GivenTheGeneratedSuiteClass(string suiteFile, string suiteTags)
    {
        var expected = SplitList(suiteTags);
        var yaml = File.ReadAllLines(RepoPath(suiteFile));
        var tagsLine = yaml.Single(line => line.StartsWith("tags:", StringComparison.Ordinal));
        var match = Regex.Match(tagsLine, @"^tags:\s*\[(?<tags>[^\]]*)\]\s*$");
        match.Success.Should().BeTrue("{0} declares its suite tags as a flow list", suiteFile);
        SplitList(match.Groups["tags"].Value).Should().Equal(expected, "the suite tags of {0}", suiteFile);

        // Located by the effective tags every case inherits, independent of the generator's class naming scheme.
        var candidates = GeneratedSuiteClasses()
            .Where(type => TestMethods(type).All(method => Categories(method).IsSupersetOf(expected)))
            .ToList();
        candidates.Should().ContainSingle("exactly one generated suite carries the suite tags {0}", suiteTags);
        this.suiteClass = candidates[0];
        this.output.WriteLine($"{suiteFile} -> {this.suiteClass.FullName}");
    }

    [When("the TestCategory attributes of the generated method for case {string} are read")]
    public void WhenTheTestCategoriesOfTheCaseAreRead(string caseId)
    {
        var methods = TestMethods(this.suiteClass!).Where(method => Categories(method).Contains(caseId)).ToList();
        methods.Should().ContainSingle("case {0} is generated as one test method", caseId);
        this.categories = Categories(methods[0]);
        this.output.WriteLine($"{methods[0].Name}: {string.Join(", ", this.categories.Order(StringComparer.Ordinal))}");
    }

    [Then("the category set contains {string}")]
    public void ThenTheCategorySetContains(string expected)
    {
        this.categories.Should().Contain(SplitList(expected));
    }

    // ---------------- Plain gate run (service:vstest-trx) ----------------
    [Given("the generated acceptance test methods carrying the {string} category are exactly the {int} methods of the cases of the closed stages in {string}")]
    public void GivenTheGeneratedMethodsCarryingAreTheClosedStageMethods(string category, int expected, string stagesFile)
    {
        var closed = ClosedStageActiveSet.ClosedStages(RepoPath(stagesFile));
        var methods = GeneratedSuiteClasses().SelectMany(TestMethods).ToList();
        methods.Should().NotBeEmpty();
        static string Name(MethodInfo method) => $"{method.DeclaringType!.Name}.{method.Name}";
        var carrying = methods.Where(method => Categories(method).Contains(category)).Select(Name).ToList();
        carrying.Should().BeEquivalentTo(
            methods.Where(method => Categories(method).Overlaps(closed)).Select(Name),
            "a case is switched on exactly when its stage is closed ({0})",
            string.Join(", ", closed.Order(StringComparer.Ordinal)));
        carrying.Should().HaveCount(expected);
    }

    [Given("{string} is committed in {string} with TestCategory {string}")]
    public void GivenTheClassIsCommitted(string className, string project, string category)
    {
        var source = RepoPath($"{BindingsDirectory}/{project}/{className}.cs");
        File.Exists(source).Should().BeTrue("{0} is committed in {1}", className, project);
        var text = File.ReadAllText(source);
        Regex.IsMatch(text, $@"\[TestCategory\(""{Regex.Escape(category)}""\)\]\s*public\s+sealed\s+class\s+{Regex.Escape(className)}\b")
            .Should().BeTrue("{0} is tagged [TestCategory(\"{1}\")] at class level", className, category);
    }

    [Given("{string} is unset for every dotnet test run of this scenario")]
    public void GivenTheVariableIsUnset(string variable)
    {
        this.unsetVariables.Add(variable);
    }

    [When("{string} runs under dotnet test with the TRX logger and no command-line filter")]
    public async Task WhenTheProjectRunsWithoutFilter(string project)
    {
        this.lastRun = await this.RunAsync(project, filter: null);
    }

    [When("{string} runs under dotnet test with the TRX logger and the filter {string}")]
    public async Task WhenTheProjectRunsWithFilter(string project, string filter)
    {
        this.lastRun = await this.RunAsync(project, filter);
    }

    [Then("the TRX for {string} reports total {int} and notExecuted {int}")]
    public void ThenTheTrxReportsTotal(string dll, int total, int notExecuted)
    {
        var run = this.RunFor(dll);
        run.Counter("total").Should().Be(total, run.Describe());
        run.Counter("notExecuted").Should().Be(notExecuted, run.Describe());
        run.Results.Should().HaveCount(total, run.Describe());
    }

    [Then("the TRX for {string} reports {int} executed, {int} failed and {int} inconclusive")]
    public void ThenTheTrxReportsExecuted(string dll, int executed, int failed, int inconclusive)
    {
        var run = this.RunFor(dll);
        run.Counter("executed").Should().Be(executed, run.Describe());
        run.Counter("failed").Should().Be(failed, run.Describe());
        run.Counter("inconclusive").Should().Be(inconclusive, run.Describe());
    }

    [Then("the TRX for {string} reports {int} failed out of at least {int} executed")]
    public void ThenTheTrxReportsFailedOutOf(string dll, int failed, int minimumExecuted)
    {
        var run = this.RunFor(dll);
        run.Counter("failed").Should().Be(failed, run.Describe());
        run.Counter("executed").Should().BeGreaterThanOrEqualTo(minimumExecuted, run.Describe());
        run.Results.Where(result => result.Outcome == "Failed").Should().HaveCount(failed, run.Describe());
    }

    [Then("the TRX for {string} contains no result for {string}")]
    public void ThenTheTrxContainsNoResultFor(string dll, string className)
    {
        var run = this.RunFor(dll);
        run.ResultsFor(className).Should().BeEmpty("{0} must never be selected here.\n{1}", className, run.Describe());
    }

    [Then("the TRX for {string} has exactly {int} {string} result for {string}")]
    public void ThenTheTrxHasExactlyResultsFor(string dll, int count, string outcome, string className)
    {
        var run = this.RunFor(dll);
        var results = run.ResultsFor(className).ToList();
        results.Should().HaveCount(count, run.Describe());
        results.Should().OnlyContain(result => result.Outcome == outcome, run.Describe());
    }

    [Then("that dotnet test run exited {int}")]
    public void ThenTheRunExited(int exitCode)
    {
        this.lastRun.Should().NotBeNull();
        this.lastRun!.ExitCode.Should().Be(exitCode, this.lastRun.Describe());
    }

    [Then("that dotnet test run exited non-zero")]
    public void ThenTheRunExitedNonZero()
    {
        this.lastRun.Should().NotBeNull();
        this.lastRun!.ExitCode.Should().NotBe(0, this.lastRun.Describe());
    }

    // ---------------- Runner OTLP variables do not reach the in-process host ----------------
    [Given("this E2E assembly declares a module initializer that calls {string}")]
    public void GivenTheAssemblyDeclaresAModuleInitializer(string callee)
    {
        var clear = typeof(AmbientOtlpEnvironment).GetMethod(nameof(AmbientOtlpEnvironment.Clear), BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)!;
        callee.Should().Be($"{nameof(AmbientOtlpEnvironment)}.{clear.Name}");

        // A module initializer runs only for the assembly that defines it, so the hook must be in this one (Stage 1.1).
        var assembly = typeof(AcceptanceTestHostProjectSteps).Assembly;
        var initializers = assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<ModuleInitializerAttribute>() is not null)
            .ToList();
        var hooks = initializers.Where(method => Calls(method, clear)).ToList();
        hooks.Should().ContainSingle(
            "{0} has one [ModuleInitializer] that calls {1}; found initializers: {2}",
            assembly.GetName().Name, callee, string.Join(", ", initializers.Select(m => $"{m.DeclaringType!.FullName}.{m.Name}")));
        this.moduleInitializer = hooks[0];
        this.moduleInitializer.GetParameters().Should().BeEmpty();
        this.output.WriteLine($"module initializer: {this.moduleInitializer.DeclaringType!.FullName}.{this.moduleInitializer.Name}");
    }

    [Given("the test process has no {string} variable left after this assembly loaded")]
    public void GivenNoOtlpVariableIsLeft(string prefix)
    {
        prefix.Should().Be(AmbientOtlpEnvironment.Prefix);
        OtlpVariables().Should().BeEmpty("the module initializer removed every {0}* variable when this assembly loaded", prefix);
    }

    [Given("the test process sets {string} to {string}")]
    public void GivenTheTestProcessSets(string name, string value)
    {
        this.savedVariables.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    [Given("environment-variable configuration would make the host export traces and metrics")]
    public void GivenEnvironmentConfigurationWouldExport()
    {
        // Control: the host reads unprefixed environment variables, so without the hook these values would reach it.
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        ExportedSignals(configuration).Should().Be((true, true));
    }

    [When("this E2E assembly's module initializer method runs")]
    public void WhenTheModuleInitializerRuns()
    {
        this.moduleInitializer.Should().NotBeNull();
        this.moduleInitializer!.Invoke(null, null);
    }

    [When("an in-process designer host is started on TestServer")]
    public void WhenADesignerHostIsStarted()
    {
        this.designerHost = new WebApplicationFactory<DesignerProgram>();
        this.designerHost.Server.Should().NotBeNull();
    }

    [Then("{string} are removed from the test process")]
    public void ThenTheVariablesAreRemoved(string names)
    {
        foreach (var name in SplitList(names))
        {
            Environment.GetEnvironmentVariable(name).Should().BeNull("the hook removes {0}", name);
        }

        OtlpVariables().Should().BeEmpty();
    }

    [Then("{string} is still {string} in the test process")]
    public void ThenTheVariableIsStill(string name, string value)
    {
        Environment.GetEnvironmentVariable(name).Should().Be(value, "the hook keeps OTEL_* variables other than {0}*", AmbientOtlpEnvironment.Prefix);
    }

    [Then("GET {string} on the in-process host returns {int}")]
    public async Task ThenGetReturns(string path, int status)
    {
        this.designerHost.Should().NotBeNull();
        using var client = this.designerHost!.CreateClient();
        using var response = await client.GetAsync(path);
        ((int)response.StatusCode).Should().Be(status, await response.Content.ReadAsStringAsync());
    }

    [Then("the in-process host's configuration has no {string}")]
    public void ThenTheHostConfigurationHasNo(string key)
    {
        this.HostConfiguration()[key].Should().BeNull();
    }

    [Then(@"^HostTelemetry\.ExportedSignals over the in-process host's configuration is \((true|false), (true|false)\)$")]
    public void ThenTheExportedSignalsAre(bool traces, bool metrics)
    {
        ExportedSignals(this.HostConfiguration()).Should().Be((traces, metrics));
    }

    private static List<string> OtlpVariables() =>
        Environment.GetEnvironmentVariables().Keys.Cast<string>()
            .Where(name => name.StartsWith(AmbientOtlpEnvironment.Prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

    // HostTelemetry is internal to the host, whose InternalsVisibleTo names only OpaNet.Designer.Host.Tests.
    private static (bool Traces, bool Metrics) ExportedSignals(IConfiguration configuration)
    {
        var method = typeof(DesignerProgram).Assembly.GetType(HostTelemetryType, throwOnError: true)!
            .GetMethod("ExportedSignals", BindingFlags.NonPublic | BindingFlags.Static, [typeof(IConfiguration)])
            ?? throw new MissingMethodException(HostTelemetryType, "ExportedSignals");
        return ((bool, bool))method.Invoke(null, [configuration])!;
    }

    // True when the method body has a call/callvirt (0x28/0x6F) whose token resolves to the target.
    private static bool Calls(MethodInfo method, MethodInfo target)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (var i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] is not (0x28 or 0x6F))
            {
                continue;
            }

            try
            {
                if (method.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1)) == target)
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                // Not a method token: the byte was part of another instruction's operand.
            }
        }

        return false;
    }

    private IConfiguration HostConfiguration()
    {
        this.designerHost.Should().NotBeNull();
        return this.designerHost!.Services.GetRequiredService<IConfiguration>();
    }

    private static List<Type> GeneratedSuiteClasses() =>
        GeneratedAssembly.Value.GetTypes()
            .Where(type => type.Namespace == SuitesNamespace && type.Name.StartsWith("Suite_", StringComparison.Ordinal))
            .ToList();

    private static Assembly LoadGeneratedAssembly()
    {
        // The project is built (not referenced) by this E2E project in the same configuration and target framework.
        var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
        var path = RepoPath($"{BindingsDirectory}/{GeneratedAssemblyName}/bin/{BuildConfiguration}/{targetFramework}/{GeneratedAssemblyName}.dll");
        File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", GeneratedAssemblyName, BuildConfiguration);
        return new GeneratedSuitesLoadContext(path).LoadFromAssemblyPath(path);
    }

    private static IEnumerable<MethodInfo> TestMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.GetCustomAttribute<MsTest.TestMethodAttribute>() is not null);

    private static HashSet<string> Categories(MethodInfo method) =>
        method.GetCustomAttributes<MsTest.TestCategoryAttribute>()
            .SelectMany(attribute => attribute.TestCategories)
            .ToHashSet(StringComparer.Ordinal);

    // Build output, packages and dot-directories (tool state, nested .worktree checkouts) are not this repository's projects.
    private static IEnumerable<string> ProjectFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.csproj"))
        {
            yield return file;
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(child);
            if (name.StartsWith('.') || ExcludedScanDirectories.Contains(name) ||
                new DirectoryInfo(child).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            foreach (var file in ProjectFiles(child))
            {
                yield return file;
            }
        }
    }

    // Parsed as XML (MSBuild names are case-insensitive) so comments that mention VersionOverride are not flagged.
    private static IEnumerable<string> PackageVersionPins(string projectFile)
    {
        var relative = Path.GetRelativePath(RepoRoot, projectFile);
        foreach (var item in XDocument.Load(projectFile).Descendants()
                     .Where(element => element.Name.LocalName.Equals("PackageReference", StringComparison.OrdinalIgnoreCase)))
        {
            var package = item.Attributes()
                .FirstOrDefault(a => a.Name.LocalName is "Include" or "Update" or "Remove")?.Value ?? "?";
            var pins = item.Attributes().Select(a => (a.Name.LocalName, a.Value))
                .Concat(item.Elements().Select(e => (e.Name.LocalName, e.Value)))
                .Where(pin => PinMetadata.Contains(pin.LocalName));
            foreach (var (metadata, value) in pins)
            {
                yield return $"{relative}: PackageReference {package} sets {metadata}=\"{value}\"";
            }
        }
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    private static string RunDirectory()
    {
        lock (FixtureLock)
        {
            runFixture ??= new TempDirFixture();
            var directory = Path.Combine(runFixture.Path, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private TrxRun RunFor(string dll)
    {
        this.lastRun.Should().NotBeNull("a dotnet test run precedes this step");
        this.lastRun!.NamesAssembly(dll).Should().BeTrue("the TRX must be the one written for {0}.\n{1}", dll, this.lastRun.Describe());
        return this.lastRun;
    }

    private async Task<TrxRun> RunAsync(string project, string? filter)
    {
        var unset = AlwaysUnset.Concat(this.unsetVariables).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var key = $"{project}|{filter}|{string.Join(',', unset)}";
        var run = await Runs.GetOrAdd(key, _ => new Lazy<Task<TrxRun>>(() => ExecuteAsync(project, filter, unset))).Value;
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}, counters {run.CounterSummary}");
        return run;
    }

    private static async Task<TrxRun> ExecuteAsync(string project, string? filter, IReadOnlyCollection<string> unset)
    {
        var resultsDirectory = RunDirectory();
        var projectFile = RepoPath($"{BindingsDirectory}/{project}/{project}.csproj");
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);

        // --no-build: the project is already built by this E2E project's ProjectReference in the same configuration, and
        // a nested build would race the outer gate for obj/. The project's VSTestTestCaseFilter is still evaluated.
        var info = new ProcessStartInfo(DotnetCommand())
        {
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        string[] args =
        [
            "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
            "--logger", "trx;LogFileName=run.trx", "--results-directory", resultsDirectory, "-nodeReuse:false",
        ];
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        if (filter is not null)
        {
            info.ArgumentList.Add("--filter");
            info.ArgumentList.Add(filter);
        }

        // The test host inherits MSBuild and VSTest variables from the outer `dotnet test`; the nested run starts clean.
        foreach (var name in info.Environment.Keys.ToList())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                unset.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";

        var command = $"dotnet {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}"
            + (unset.Count > 0 ? $" (unset: {string.Join(", ", unset)})" : string.Empty);

        using var process = Process.Start(info) ?? throw new InvalidOperationException("dotnet did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(RunTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{command} did not finish within {RunTimeout}.");
        }

        var console = await stdout + await stderr;
        var trx = Path.Combine(resultsDirectory, "run.trx");
        File.Exists(trx).Should().BeTrue("the TRX logger writes {0}.\n{1}", trx, Tail(console));
        return TrxRun.Parse(command, process.ExitCode, console, XDocument.Load(trx));
    }

    private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];

    /// <summary>
    /// Resolves the generated assembly's dependencies from its own deps.json, except the MSTest framework, which falls
    /// back to the test process so the steps reflect with the very attribute types the generated code was compiled
    /// against (and so the loaded framework is the one whose version the scenario checks).
    /// </summary>
    private sealed class GeneratedSuitesLoadContext(string mainAssemblyPath) : AssemblyLoadContext(GeneratedAssemblyName)
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name?.StartsWith("Microsoft.VisualStudio.TestPlatform.", StringComparison.Ordinal) == true)
            {
                return null;
            }

            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }

    private sealed record TrxResult(string ClassName, string TestName, string Outcome);

    private sealed record TrxRun(
        string Command,
        int ExitCode,
        string Console,
        IReadOnlyDictionary<string, int> Counters,
        IReadOnlyList<TrxResult> Results,
        IReadOnlyList<string> AssemblyMentions)
    {
        public string CounterSummary => string.Join(' ', this.Counters.Where(c => c.Value != 0).Select(c => $"{c.Key}={c.Value}"));

        public static TrxRun Parse(string command, int exitCode, string console, XDocument trx)
        {
            XNamespace ns = TrxNamespace;
            var counters = trx.Descendants(ns + "Counters").Single().Attributes()
                .ToDictionary(attribute => attribute.Name.LocalName, attribute => int.Parse(attribute.Value), StringComparer.Ordinal);
            var classes = trx.Descendants(ns + "UnitTest").ToDictionary(
                unitTest => (string)unitTest.Attribute("id")!,
                unitTest => (string?)unitTest.Element(ns + "TestMethod")?.Attribute("className") ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);
            var results = trx.Descendants(ns + "UnitTestResult")
                .Select(result => new TrxResult(
                    classes.GetValueOrDefault((string)result.Attribute("testId")!, string.Empty),
                    (string)result.Attribute("testName")!,
                    (string)result.Attribute("outcome")!))
                .ToList();

            // A TRX names its test container in each UnitTest's storage, or (when nothing ran) in the RunInfo text.
            var mentions = trx.Descendants(ns + "UnitTest").Select(unitTest => (string?)unitTest.Attribute("storage") ?? string.Empty)
                .Concat(trx.Descendants(ns + "RunInfo").Select(info => info.Value))
                .ToList();
            return new TrxRun(command, exitCode, console, counters, results, mentions);
        }

        public int Counter(string name) => this.Counters.TryGetValue(name, out var value) ? value : 0;

        public bool NamesAssembly(string dll)
        {
            var separators = new[] { '/', '\\' };
            return this.AssemblyMentions.Any(mention =>
                mention.Split(separators).Any(part => part.StartsWith(dll, StringComparison.OrdinalIgnoreCase)));
        }

        public IEnumerable<TrxResult> ResultsFor(string className) =>
            this.Results.Where(result =>
                result.ClassName == className ||
                result.ClassName.EndsWith("." + className, StringComparison.Ordinal) ||
                result.TestName.Contains(className, StringComparison.Ordinal));

        public string Describe() =>
            $"{this.Command} exited {this.ExitCode}; counters: {this.CounterSummary}; results: " +
            $"{string.Join(", ", this.Results.Select(r => $"{r.ClassName}.{r.TestName}={r.Outcome}"))}\n{Tail(this.Console)}";
    }
}
