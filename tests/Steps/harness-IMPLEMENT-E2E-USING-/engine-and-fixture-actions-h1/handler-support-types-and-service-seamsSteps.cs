// -----------------------------------------------------------------------
// <copyright file="handler-support-types-and-service-seamsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;

using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Xml.Linq;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>handler-support-types-and-service-seams.feature</c> (story harness:IMPLEMENT-E2E-USING-,
/// Phase "Engine and Fixture Actions H1", Stage 2.1 Handler Support Types and Service Seams). The built
/// <c>OpaNet.Acceptance</c> binding, its <c>Smartpcr.BddSuite</c> runtime and the <c>OpaNet.Acceptance.UnitTest</c>
/// helpers (<c>FakeActionRequest</c>, <c>CatalogShape</c> and its embedded catalog copy) are loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder in the shared <see cref="AssemblyLoadContext"/> of
/// <see cref="AcceptanceBinding"/> (this project keeps their YamlDotNet and JsonSchema.Net ranges out of its graph,
/// NU1608) and driven through it: the
/// real <c>StepReader</c>, <c>ServicesSpec</c>, <c>ServiceSeams</c>, <c>CaptureBuilder</c>, <c>AcceptanceRun</c> and the
/// <c>case.begin</c> / <c>case.end</c> handlers. Only BCL types cross the context boundary.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class HandlerSupportTypesAndServiceSeamsSteps
{
    private const string FeatureTitle = "engine_and_fixture_actions_h1_handler_support_types_and_service_seams";

    private readonly List<IDisposable> disposables = [];

    private object? request;
    private string? unsupportedOwner;
    private Exception? failure;

    private object? seams;
    private readonly List<DateTimeOffset> clockReads = [];
    private readonly List<DateTimeOffset> timeProviderReads = [];

    private object? defaultRequest;
    private object? defaultSeams;
    private readonly List<DateTimeOffset> defaultClockReads = [];
    private readonly List<DateTimeOffset> defaultTimeProviderReads = [];
    private readonly List<DateTimeOffset> wallClockReads = [];

    private List<string> keysWithoutMissing = [];
    private Dictionary<string, object?> sampleValues = [];
    private string? captureAction;
    private object? capture;

    private string? fsRoot;
    private object? run;
    private string? workspacePath;
    private object? endCapture;

    private List<Assembly> closureRoots = [];
    private List<ClosureEdge> closure = [];

    [AfterScenario]
    public void DisposeScenarioResources()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Unsupported parameter fails the step ----------------

    [Given("a fake {string} step with {string}")]
    public void GivenAFakeStep(string action, string yaml)
    {
        this.request = AcceptanceBinding.FakeRequest(action, yaml);
        AcceptanceBinding.Get(this.request, "Action").Should().Be(action);
    }

    [Given("the embedded catalog declares the parameter {string} for {string}")]
    public void GivenTheCatalogDeclaresTheParameter(string parameter, string action)
    {
        var spec = EmbeddedCatalog.Spec(action);
        AcceptanceBinding.Call(spec, "Param", parameter).Should().NotBeNull("{0} declares {1}, so only the driver can refuse it", action, parameter);
    }

    [When("StepReader validates the step and the driver marks {string} unsupported until {string}")]
    public void WhenStepReaderValidatesAndMarksUnsupported(string parameter, string owner)
    {
        this.unsupportedOwner = owner;
        var reader = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", this.request!)!;
        try
        {
            AcceptanceBinding.Call(reader, "Unsupported", parameter, owner);
        }
        catch (Exception exception) when (AcceptanceBinding.IsActionException(exception))
        {
            this.failure = exception;
        }
    }

    [Then("ActionException.Failed is thrown with the message {string}")]
    public void ThenActionExceptionFailedIsThrown(string message)
    {
        this.AssertFailed();
        this.failure!.Message.Should().Be(message);
    }

    [Then("the same validation passes for a fake {string} step without {string}")]
    public void ThenTheSameValidationPassesWithout(string action, string parameter)
    {
        var plain = AcceptanceBinding.FakeRequest(action, string.Empty);
        var reader = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", plain)!;
        AcceptanceBinding.Call(reader, "Unsupported", parameter, this.unsupportedOwner!).Should().BeSameAs(reader, "an absent parameter is not refused");
        AcceptanceBinding.Call(reader, "Has", parameter).Should().Be(false);
    }

    [Then("StepReader fails a fake {string} step with {string} naming {string} and {string}")]
    public void ThenStepReaderFailsAnUndeclaredParameter(string action, string yaml, string named, string declares)
    {
        var undeclared = AcceptanceBinding.FakeRequest(action, yaml);
        var act = () => AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", undeclared);

        var thrown = act.Should().Throw<Exception>().Which;
        AcceptanceBinding.IsActionException(thrown).Should().BeTrue("StepReader.For throws an ActionException, got {0}", thrown.GetType().FullName);
        AcceptanceBinding.Get(thrown, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        thrown.Message.Should().StartWith($"{action}: ").And.Contain($"unknown parameter(s) {named}").And.Contain(declares);
    }

    // ---------------- Clock service never reads the real clock ----------------

    [Given("a second fake {string} step without {string}")]
    public void GivenASecondFakeStepWithout(string action, string parameter)
    {
        this.defaultRequest = AcceptanceBinding.FakeRequest(action, string.Empty);
        AcceptanceBinding.Get(this.defaultRequest, "Action").Should().Be(action);
        var reader = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", this.defaultRequest)!;
        AcceptanceBinding.Call(reader, "Has", parameter).Should().Be(false);
    }

    [When("ServiceSeams builds the seams from each step's services")]
    public void WhenServiceSeamsBuildsTheSeams()
    {
        var services = ServicesOf(this.request!, out var action);
        services.Should().NotBeNull("the first step gives services");
        this.seams = SeamsFrom(services, action);

        var none = ServicesOf(this.defaultRequest!, out var defaultAction);
        none.Should().BeNull("the second step gives no services");
        this.defaultSeams = SeamsFrom(none, defaultAction);
    }

    [When("each seams' IClock and TimeProvider are read twice, at least {int} second of wall time apart")]
    public async Task WhenTheClocksAreReadTwice(int seconds)
    {
        var clock = AcceptanceBinding.Get(this.seams!, "Clock")!;
        var time = (TimeProvider)AcceptanceBinding.Get(this.seams!, "TimeProvider")!;
        var defaultClock = AcceptanceBinding.Get(this.defaultSeams!, "Clock")!;
        var defaultTime = (TimeProvider)AcceptanceBinding.Get(this.defaultSeams!, "TimeProvider")!;

        void ReadAll()
        {
            this.clockReads.Add(ReadClock(clock));
            this.timeProviderReads.Add(time.GetUtcNow());
            this.defaultClockReads.Add(ReadClock(defaultClock));
            this.defaultTimeProviderReads.Add(defaultTime.GetUtcNow());
            this.wallClockReads.Add(DateTimeOffset.UtcNow);
        }

        var started = Stopwatch.GetTimestamp();
        ReadAll();
        await Task.Delay(TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(50));
        ReadAll();

        Stopwatch.GetElapsedTime(started).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(seconds), "the reads are one second of wall time apart");
    }

    [Then("both IClock reads return exactly {string}")]
    public void ThenBothClockReadsReturn(string instant)
    {
        var expected = ParseInstant(instant);
        this.clockReads.Should().HaveCount(2).And.AllSatisfy(read =>
        {
            read.Should().Be(expected);
            read.Offset.Should().Be(TimeSpan.Zero);
        });
    }

    [Then("the IClock is a ScriptedClock that served {int} reads")]
    public void ThenTheClockIsAScriptedClock(int reads)
    {
        var clock = AcceptanceBinding.Get(this.seams!, "Clock")!;
        AcceptanceBinding.TypeName(clock).Should().Be("OpaNet.Acceptance.Support.ScriptedClock", "the seam is the harness's scripted clock, never NodaTime's SystemClock");
        AcceptanceBinding.Get(clock, "Reads").Should().Be(reads);
    }

    [Then("the seams' TimeProvider returns exactly {string} on both reads")]
    public void ThenTheTimeProviderReturns(string instant)
    {
        var expected = ParseInstant(instant);
        var time = AcceptanceBinding.Get(this.seams!, "TimeProvider")!;
        time.Should().NotBeSameAs(TimeProvider.System);
        this.timeProviderReads.Should().Equal(expected, expected);
    }

    [Then("the default seams' IClock and TimeProvider return ServiceSeams.DefaultInstant {string} on both reads, never the real time")]
    public void ThenTheDefaultSeamsReturnTheDefaultInstant(string instant)
    {
        var expected = ParseInstant(instant);
        ((DateTimeOffset)AcceptanceBinding.Constant("OpaNet.Acceptance.Support.ServiceSeams", "DefaultInstant")!).Should().Be(expected);

        this.defaultClockReads.Should().Equal(expected, expected);
        this.defaultClockReads.Should().AllSatisfy(read => read.Offset.Should().Be(TimeSpan.Zero));
        AcceptanceBinding.Get(this.defaultSeams!, "TimeProvider").Should().NotBeSameAs(TimeProvider.System);
        this.defaultTimeProviderReads.Should().Equal(expected, expected);

        this.wallClockReads.Should().HaveCount(2);
        foreach (var (wall, index) in this.wallClockReads.Select((wall, index) => (wall, index)))
        {
            this.defaultClockReads[index].Should().NotBeCloseTo(wall, TimeSpan.FromMinutes(1), "the default clock never reads the real clock");
            this.defaultTimeProviderReads[index].Should().NotBeCloseTo(wall, TimeSpan.FromMinutes(1), "the default TimeProvider never reads the real clock");
        }
    }

    [Then("the default IClock is a ScriptedClock that served {int} reads")]
    public void ThenTheDefaultClockIsAScriptedClock(int reads)
    {
        var clock = AcceptanceBinding.Get(this.defaultSeams!, "Clock")!;
        AcceptanceBinding.TypeName(clock).Should().Be("OpaNet.Acceptance.Support.ScriptedClock", "the default seam is the harness's scripted clock, never NodaTime's SystemClock");
        AcceptanceBinding.Get(clock, "Reads").Should().Be(reads);
    }

    // ---------------- Capture shape is enforced ----------------

    [Given("a CaptureBuilder for {string} declaring every catalog capture key except {string}, each set to a value of its declared type")]
    public void GivenACaptureBuilderMissingAKey(string action, string missing)
    {
        this.captureAction = action;
        var declared = EmbeddedCatalog.CaptureTypes(action);
        declared.Keys.Should().Contain(missing, "the embedded catalog declares {0} for {1}", missing, action);
        EmbeddedCatalog.CaptureKeys(action).Should().Equal(declared.Keys, "ActionCatalog and the UnitTest catalog copy agree on the keys");

        this.sampleValues = declared.ToDictionary(pair => pair.Key, pair => EmbeddedCatalog.SampleOf(pair.Value), StringComparer.Ordinal);
        this.keysWithoutMissing = declared.Keys.Where(key => key != missing).ToList();

        var builder = AcceptanceBinding.New("OpaNet.Acceptance.Support.CaptureBuilder", action, this.keysWithoutMissing, false);
        foreach (var key in this.keysWithoutMissing)
        {
            AcceptanceBinding.Call(builder, "Set", key, this.sampleValues[key]);
        }

        this.capture = AcceptanceBinding.Call(builder, "Build")!;
        AcceptanceBinding.Call(this.capture, "Has", missing).Should().Be(false);
    }

    [When("CatalogShape.AssertMatches checks the built capture against the embedded catalog copy")]
    public void WhenCatalogShapeAssertMatchesChecks()
    {
        try
        {
            AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", this.captureAction!, this.capture!);
        }
        catch (Exception exception)
        {
            this.failure = exception;
        }
    }

    [Then("it fails with an MSTest assertion naming {string}")]
    public void ThenItFailsWithAnAssertionNaming(string key)
    {
        this.failure.Should().NotBeNull("CatalogShape.AssertMatches fails the test when a declared key is missing");
        this.failure!.GetType().FullName.Should().Be("Microsoft.VisualStudio.TestTools.UnitTesting.AssertFailedException");
        this.failure.Message.Should().Contain($"The capture of '{this.captureAction}' does not match actions.catalog.yaml").And.Contain($"'{key}'");
    }

    [Then("CatalogShape.Check reports exactly {string}")]
    public void ThenCatalogShapeCheckReports(string problem)
    {
        var problems = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", this.captureAction!, this.capture!);
        problems.Should().BeAssignableTo<IEnumerable<string>>().Which.Should().Equal(problem);
    }

    [Then("the embedded catalog copy is byte-identical to {string}")]
    public void ThenTheEmbeddedCatalogIsByteIdentical(string relativePath)
    {
        var onDisk = File.ReadAllBytes(Path.Combine([AcceptanceBinding.RepoRoot, .. relativePath.Split('/')]));
        EmbeddedCatalog.Bytes().Should().Equal(onDisk, "CatalogShape checks against the catalog the suites declare");
    }

    [Then("CaptureBuilder.For {string} with every key but {string} set fails Build with {string}")]
    public void ThenCaptureBuilderForFailsBuild(string action, string missing, string message)
    {
        var builder = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.CaptureBuilder", "For", action)!;
        AcceptanceBinding.Get(builder, "Keys").Should().BeAssignableTo<IEnumerable<string>>().Which.Should().Contain(missing);
        foreach (var key in this.keysWithoutMissing)
        {
            AcceptanceBinding.Call(builder, "Set", key, this.sampleValues[key]);
        }

        var act = () => AcceptanceBinding.Call(builder, "Build");

        var thrown = act.Should().Throw<Exception>().Which;
        AcceptanceBinding.IsActionException(thrown).Should().BeTrue("Build throws an ActionException, got {0}", thrown.GetType().FullName);
        AcceptanceBinding.Get(thrown, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        thrown.Message.Should().Be(message);
    }

    [Then("the same capture with {string} set passes CatalogShape.AssertMatches")]
    public void ThenTheCompleteCapturePasses(string missing)
    {
        var builder = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.CaptureBuilder", "For", this.captureAction!)!;
        foreach (var key in this.keysWithoutMissing.Append(missing))
        {
            AcceptanceBinding.Call(builder, "Set", key, this.sampleValues[key]);
        }

        var complete = AcceptanceBinding.Call(builder, "Build")!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", this.captureAction!, complete);
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", this.captureAction!, complete)
            .Should().BeAssignableTo<IEnumerable<string>>().Which.Should().BeEmpty();
    }

    // ---------------- Workspace root honours OPANET_E2E_FS_ROOT ----------------

    [Given("{string} set to a fresh directory {string} under a TempDirFixture")]
    public void GivenTheFsRootIsSet(string variable, string name)
    {
        variable.Should().Be(AcceptanceBinding.FsRootVariable);
        var temp = new TempDirFixture();
        this.disposables.Add(temp);
        this.fsRoot = temp.Combine(name);
        Directory.Exists(this.fsRoot).Should().BeFalse("the root is fresh");
    }

    [Given("an AcceptanceRun started from that environment")]
    public void GivenAnAcceptanceRunStarted()
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [AcceptanceBinding.FsRootVariable] = this.fsRoot,
        };
        this.run = AcceptanceBinding.StartRun(name => environment.GetValueOrDefault(name));
    }

    [When("case {string} begins through {string} and the run creates a workspace holding {string}")]
    public void WhenTheCaseBeginsAndCreatesAWorkspace(string caseName, string action, string file)
    {
        this.workspacePath = this.BeginAndCreateWorkspace(this.run!, caseName, action, file);
    }

    [Then("AcceptanceRun.FsRoot is that directory")]
    public void ThenFsRootIsThatDirectory()
    {
        AcceptanceBinding.Get(this.run!, "FsRoot").Should().Be(Path.GetFullPath(this.fsRoot!));
    }

    [Then("the workspace path is under that root and holds {string}")]
    public void ThenTheWorkspaceIsUnderTheRoot(string file)
    {
        this.workspacePath.Should().StartWith(Path.GetFullPath(this.fsRoot!) + Path.DirectorySeparatorChar);
        Directory.Exists(this.workspacePath).Should().BeTrue();
        File.Exists(Path.Combine([this.workspacePath!, .. file.Split('/')])).Should().BeTrue();
    }

    [When("{string} runs for case {string}")]
    public void WhenTheActionRunsForCase(string action, string caseName)
    {
        this.endCapture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run, caseName));
    }

    [Then("the {string} capture is disposed {int} with leaks {string}")]
    public void ThenTheCaptureIsDisposed(string action, int disposed, string leaks)
    {
        this.endCapture.Should().NotBeNull("{0} returned its capture", action);
        AssertDisposal(this.endCapture!, disposed, leaks);
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0);
    }

    [Then("the workspace directory no longer exists")]
    public void ThenTheWorkspaceIsGone()
    {
        Directory.Exists(this.workspacePath).Should().BeFalse("case.end disposed the workspace");
    }

    [Then("the OPANET_E2E_FS_ROOT directory still exists and is empty")]
    public void ThenTheRootStillExists()
    {
        Directory.Exists(this.fsRoot).Should().BeTrue("the root belongs to whoever set OPANET_E2E_FS_ROOT");
        Directory.EnumerateFileSystemEntries(this.fsRoot!).Should().BeEmpty();
    }

    [Then("with {string} unset a second run's workspace is under the OS temp directory's {string} and is deleted when its case ends")]
    public void ThenWithoutTheRootTheWorkspaceIsUnderTemp(string variable, string rootName)
    {
        variable.Should().Be(AcceptanceBinding.FsRootVariable);
        var unset = AcceptanceBinding.StartRun(_ => null);
        AcceptanceBinding.Get(unset, "FsRoot").Should().BeNull();

        var path = this.BeginAndCreateWorkspace(unset, "unrooted", "case.begin", "policy/b.rego");
        path.Should().StartWith(Path.Combine(Path.GetTempPath(), rootName) + Path.DirectorySeparatorChar);
        path.Should().NotStartWith(Path.GetFullPath(this.fsRoot!));

        var ended = AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, unset, "unrooted"))!;
        AssertDisposal(ended, 1, "[]");
        Directory.Exists(path).Should().BeFalse();
    }

    // ---------------- Harness closure loads and excludes the product ----------------

    [Given("the built {string} output loaded in its own AssemblyLoadContext")]
    public void GivenTheUnitTestOutputIsLoaded(string hostName)
    {
        hostName.Should().Be(AcceptanceBinding.HostAssemblyName);
        var host = AcceptanceBinding.Host;
        AssemblyLoadContext.GetLoadContext(host).Should().BeSameAs(AcceptanceBinding.Context).And.NotBeSameAs(AssemblyLoadContext.Default);
        Path.GetDirectoryName(host.Location).Should().Be(AcceptanceBinding.OutputDirectory);
    }

    [When("the references of {string}, {string} and {string} are walked transitively through that output")]
    public void WhenTheClosureIsWalked(string first, string second, string third)
    {
        this.closureRoots = new[] { first, second, third }
            .Select(name => AcceptanceBinding.Context.LoadFromAssemblyName(new AssemblyName(name)))
            .ToList();
        this.closureRoots.Should().AllSatisfy(root => IsFromOutput(root).Should().BeTrue("{0} is built into the {1} output", root.GetName().Name, AcceptanceBinding.HostAssemblyName));

        this.closure = WalkClosure(this.closureRoots).ToList();
        this.closure.Should().NotBeEmpty();
    }

    [Then("every reference resolves at its referenced version or later")]
    public void ThenEveryReferenceResolves()
    {
        var failures = this.closure
            .Where(edge => edge.Loaded is null || (edge.Reference.Version is { } wanted && edge.Loaded.GetName().Version < wanted))
            .Select(edge => edge.Loaded is null
                ? $"{edge.Requester} -> {edge.Reference.FullName}: {edge.Error}"
                : $"{edge.Requester} -> {edge.Reference.FullName}: loaded {edge.Loaded.GetName().Version}")
            .ToList();

        failures.Should().BeEmpty("every assembly the harness references loads from its output at the referenced version or later");
    }

    [Then("every resolved assembly outside the shared framework is loaded in that context from the {string} output")]
    public void ThenNonFrameworkAssembliesComeFromTheOutput(string hostName)
    {
        hostName.Should().Be(AcceptanceBinding.HostAssemblyName);
        var frameworks = SharedFrameworkDirectories();
        frameworks.Should().Contain(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "Microsoft.NETCore.App is always a shared framework of {0}", hostName);
        var stray = this.closure
            .Select(edge => edge.Loaded)
            .OfType<Assembly>()
            .Distinct()
            .Where(assembly => !IsFromOutput(assembly) &&
                !(AssemblyLoadContext.GetLoadContext(assembly) == AssemblyLoadContext.Default &&
                  frameworks.Contains(Path.GetDirectoryName(assembly.Location)!)))
            .Select(assembly => $"{assembly.GetName().Name} from {AssemblyLoadContext.GetLoadContext(assembly)?.Name}: {assembly.Location}")
            .ToList();

        stray.Should().BeEmpty("the closure resolves from {0}'s deps.json, never from this test project's graph", hostName);
    }

    [Then("the only {string} assemblies reached are {string}")]
    public void ThenTheOnlyOpaNetAssembliesAre(string prefix, string expected)
    {
        var reached = this.closureRoots.Select(root => root.GetName().Name!)
            .Concat(this.closure.Select(edge => edge.Reference.Name!))
            .Where(name => name == prefix || name.StartsWith(prefix + ".", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);

        reached.Should().BeEquivalentTo(
            SplitNames(expected),
            "product assemblies need JsonSchema.Net 9 and YamlDotNet 18, which BddSuite's load context cannot hold (Stage 2.3 loads them in their own context)");
    }

    [Then("the walk reaches {string}")]
    public void ThenTheWalkReaches(string names)
    {
        this.closure.Select(edge => edge.Reference.Name!).Should().Contain(SplitNames(names), "the walk follows references beyond the roots");
    }

    [Then("{string} resolves at major version {int} and {string} at major version {int}")]
    public void ThenTheBddSuitePinsResolve(string first, int firstMajor, string second, int secondMajor)
    {
        foreach (var (name, major) in new[] { (first, firstMajor), (second, secondMajor) })
        {
            var versions = this.closure
                .Where(edge => edge.Reference.Name == name && edge.Loaded is not null)
                .Select(edge => edge.Loaded!.GetName().Version!.Major)
                .Distinct()
                .ToList();
            versions.Should().Equal([major], "{0} resolves once, at BddSuite's pinned major version", name);
        }
    }

    [Then("{string} and {string} list {string} in MSBuildWarningsAsErrors")]
    public void ThenTheProjectsTreatTheWarningAsAnError(string firstProject, string secondProject, string code)
    {
        foreach (var project in new[] { firstProject, secondProject })
        {
            var path = Path.Combine(AcceptanceBinding.RepoRoot, "tests", "bdd", "bindings", "dotnet", Path.GetFileNameWithoutExtension(project), project);
            File.Exists(path).Should().BeTrue("{0} exists", path);
            var settings = XDocument.Load(path).Descendants("MSBuildWarningsAsErrors").ToList();
            settings.Should().NotBeEmpty("{0} sets MSBuildWarningsAsErrors", project);
            settings.Last().Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Should().Contain(code, "a version conflict in the harness closure fails the {0} build", project)
                .And.Contain("$(MSBuildWarningsAsErrors)", "{0} adds {1} without dropping the inherited codes", project, code);
        }
    }

    // ---------------- helpers ----------------

    private static DateTimeOffset ParseInstant(string text) =>
        DateTimeOffset.ParseExact(text, "yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    /// <summary>Reads NodaTime's <c>IClock.GetCurrentInstant()</c> once, as a UTC <see cref="DateTimeOffset"/>.</summary>
    private static DateTimeOffset ReadClock(object clock)
    {
        var instant = AcceptanceBinding.Call(clock, "GetCurrentInstant")!;
        return (DateTimeOffset)AcceptanceBinding.Call(instant, "ToDateTimeOffset")!;
    }

    private static object? ServicesOf(object request, out string action)
    {
        var reader = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", request)!;
        action = (string)AcceptanceBinding.Get(reader, "Action")!;
        return AcceptanceBinding.Call(reader, "Map", "services");
    }

    private static object SeamsFrom(object? services, string action)
    {
        var spec = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.ServicesSpec", "Parse", services, $"{action}.services")!;
        return AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.ServiceSeams", "From", spec)!;
    }

    private static void AssertDisposal(object capture, int disposed, string leaks)
    {
        AcceptanceBinding.Call(capture, "Value", "disposed").Should().Be((long)disposed);
        List<string> expected = leaks == "[]" ? [] : leaks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        AcceptanceBinding.Call(capture, "Value", "leaks").Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Should().Equal(expected);
    }

    private static IReadOnlyList<string> SplitNames(string names) =>
        names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// The directories of the shared frameworks the host's <c>runtimeconfig.json</c> declares (Microsoft.NETCore.App and,
    /// for the loopback HTTP fixture, Microsoft.AspNetCore.App), as this process resolved them: the folders under
    /// <c>dotnet/shared/{name}</c> that hold its trusted platform assemblies.
    /// </summary>
    private static HashSet<string> SharedFrameworkDirectories()
    {
        var runtimeConfig = Path.Combine(AcceptanceBinding.OutputDirectory, AcceptanceBinding.HostAssemblyName + ".runtimeconfig.json");
        using var document = JsonDocument.Parse(File.ReadAllText(runtimeConfig));
        var options = document.RootElement.GetProperty("runtimeOptions");
        var declared = (options.TryGetProperty("frameworks", out var many) ? many.EnumerateArray().ToList() : [options.GetProperty("framework")])
            .Select(framework => framework.GetProperty("name").GetString()!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var sharedRoot = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(typeof(object).Assembly.Location)))!;
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(Path.GetDirectoryName)
            .OfType<string>()
            .Where(directory => Path.GetDirectoryName(directory) is { } named &&
                string.Equals(Path.GetDirectoryName(named), sharedRoot, StringComparison.OrdinalIgnoreCase) &&
                declared.Contains(Path.GetFileName(named)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsFromOutput(Assembly assembly) =>
        AssemblyLoadContext.GetLoadContext(assembly) == AcceptanceBinding.Context &&
        !string.IsNullOrEmpty(assembly.Location) &&
        Path.GetFullPath(assembly.Location).StartsWith(AcceptanceBinding.OutputDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every (requester, reference) edge reachable from <paramref name="roots"/>, each resolved through the binding's
    /// load context; recurses only into assemblies of the <c>OpaNet.Acceptance.UnitTest</c> output, not into the shared
    /// framework (the same walk as <c>HarnessDependencyClosureTests</c>).
    /// </summary>
    private static IEnumerable<ClosureEdge> WalkClosure(IEnumerable<Assembly> roots)
    {
        var queue = new Queue<Assembly>(roots);
        var seen = new HashSet<string>(queue.Select(root => root.GetName().Name!), StringComparer.OrdinalIgnoreCase);

        while (queue.TryDequeue(out var assembly))
        {
            var requester = assembly.GetName().Name!;
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                Assembly? loaded = null;
                string? error = null;
                try
                {
                    loaded = AcceptanceBinding.Context.LoadFromAssemblyName(reference);
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    error = $"{e.GetType().Name}: {e.Message}";
                }

                yield return new ClosureEdge(requester, reference, loaded, error);
                if (loaded is not null && seen.Add(reference.Name!) && IsFromOutput(loaded))
                {
                    queue.Enqueue(loaded);
                }
            }
        }
    }

    private void AssertFailed()
    {
        this.failure.Should().NotBeNull("the step fails");
        AcceptanceBinding.IsActionException(this.failure!).Should().BeTrue("the failure is an ActionException, got {0}", this.failure!.GetType().FullName);
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason, "the step threw ActionException.Failed");
    }

    /// <summary>Begins <paramref name="caseName"/> through the real handler and creates its workspace through the run.</summary>
    private string BeginAndCreateWorkspace(object acceptanceRun, string caseName, string action, string file)
    {
        var begun = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, acceptanceRun, caseName))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{caseName}");

        var context = AcceptanceBinding.Call(acceptanceRun, "For", AcceptanceBinding.FakeRequest("fixture.workspace", string.Empty, acceptanceRun, caseName))!;
        var workspace = AcceptanceBinding.Call(acceptanceRun, "CreateWorkspace", context)!;
        AcceptanceBinding.Call(workspace, "WriteFile", file, "package a");
        var path = (string)AcceptanceBinding.Get(workspace, "Path")!;

        // Safety net only: if case.end never runs, the scenario still removes the directory.
        this.disposables.Add(new AcceptanceBinding.DeleteDirectory(path));
        return path;
    }

    /// <summary>One reference edge of the harness closure and what the binding's load context resolved it to.</summary>
    private sealed record ClosureEdge(string Requester, AssemblyName Reference, Assembly? Loaded, string? Error);

    /// <summary>
    /// The <c>actions.catalog.yaml</c> copy <c>OpaNet.Acceptance.UnitTest</c> embeds for <c>CatalogShape</c>, and the
    /// binding's own <c>ActionCatalog</c>, read through <see cref="AcceptanceBinding"/>.
    /// </summary>
    private static class EmbeddedCatalog
    {
        private const string CatalogResource = "schema/actions.catalog.yaml";

        /// <summary>The <c>ActionSpec</c> of <paramref name="action"/> in the binding's embedded catalog.</summary>
        public static object Spec(string action) =>
            AcceptanceBinding.Call(AcceptanceBinding.Type("OpaNet.Acceptance.Support.ActionCatalog").GetProperty("Default")!.GetValue(null)!, "Get", action)!;

        public static IReadOnlyList<string> CaptureKeys(string action) =>
            ((IEnumerable<string>)AcceptanceBinding.Get(Spec(action), "CaptureKeys")!).ToList();

        public static byte[] Bytes()
        {
            using var stream = AcceptanceBinding.Host.GetManifestResourceStream(CatalogResource)
                ?? throw new InvalidOperationException($"{AcceptanceBinding.HostAssemblyName} embeds no {CatalogResource}.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }

        /// <summary>
        /// The declared JSON type of each capture key of <paramref name="action"/>, in order, read from the same embedded
        /// catalog copy <c>CatalogShape</c> checks against.
        /// </summary>
        public static IReadOnlyDictionary<string, string> CaptureTypes(string action)
        {
            using var reader = new StreamReader(new MemoryStream(Bytes()));
            var text = reader.ReadToEnd();
            var root = AcceptanceBinding.Get(AcceptanceBinding.CallStatic("Bdd.Suite.Model.SuiteDocument", "Load", text)!, "Value")!;
            var entry = ((IEnumerable)AcceptanceBinding.Call(root, "List", "actions")!).Cast<object>()
                .Single(a => AcceptanceBinding.TypeName(a) == "Bdd.Suite.Model.OrderedMap" && (string?)AcceptanceBinding.Call(a, "Text", "name") == action);
            var properties = AcceptanceBinding.Call(AcceptanceBinding.Call(entry, "Map", "captures")!, "Map", "properties")!;
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            var ordered = new List<string>();
            foreach (var key in (IEnumerable<string>)AcceptanceBinding.Get(properties, "Keys")!)
            {
                types[key] = (string?)AcceptanceBinding.Call(AcceptanceBinding.Call(properties, "Map", key)!, "Text", "type") ?? "any";
                ordered.Add(key);
            }

            return new OrderedTypes(ordered, types);
        }

        /// <summary>A value of the declared JSON <paramref name="type"/>, in the value types the suite loader produces.</summary>
        public static object? SampleOf(string type) => type switch
        {
            "boolean" => true,
            "integer" => 0L,
            "number" => 0.0,
            "string" => string.Empty,
            "array" => new List<object?>(),
            "object" => AcceptanceBinding.New("Bdd.Suite.Model.OrderedMap"),
            _ => null,
        };

        /// <summary>A read-only map that keeps the catalog's key order.</summary>
        private sealed class OrderedTypes(IReadOnlyList<string> order, IReadOnlyDictionary<string, string> types) : IReadOnlyDictionary<string, string>
        {
            public IEnumerable<string> Keys => order;

            public IEnumerable<string> Values => order.Select(key => types[key]);

            public int Count => order.Count;

            public string this[string key] => types[key];

            public bool ContainsKey(string key) => types.ContainsKey(key);

            public bool TryGetValue(string key, out string value) => types.TryGetValue(key, out value!);

            public IEnumerator<KeyValuePair<string, string>> GetEnumerator() =>
                order.Select(key => new KeyValuePair<string, string>(key, types[key])).GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
        }
    }
}
