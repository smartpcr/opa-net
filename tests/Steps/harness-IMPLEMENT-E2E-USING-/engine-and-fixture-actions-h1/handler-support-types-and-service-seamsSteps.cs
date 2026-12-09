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
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>handler-support-types-and-service-seams.feature</c> (story harness:IMPLEMENT-E2E-USING-,
/// Phase "Engine and Fixture Actions H1", Stage 2.1 Handler Support Types and Service Seams). The built
/// <c>OpaNet.Acceptance</c> binding, its <c>Smartpcr.BddSuite</c> runtime and the <c>OpaNet.Acceptance.UnitTest</c>
/// helpers (<c>FakeActionRequest</c>, <c>CatalogShape</c> and its embedded catalog copy) are loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder in a separate <see cref="AssemblyLoadContext"/> (this project keeps
/// their YamlDotNet and JsonSchema.Net ranges out of its graph, NU1608) and driven through <see cref="Acceptance"/>: the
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
    private Exception? failure;

    private object? seams;
    private readonly List<DateTimeOffset> clockReads = [];
    private readonly List<DateTimeOffset> timeProviderReads = [];

    private List<string> keysWithoutMissing = [];
    private Dictionary<string, object?> sampleValues = [];
    private object? capture;

    private string? fsRoot;
    private object? run;
    private string? workspacePath;
    private object? endCapture;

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
        this.request = Acceptance.FakeRequest(action, yaml);
        Acceptance.Get(this.request, "Action").Should().Be(action);
    }

    [Given("the embedded catalog declares the parameter {string} for {string}")]
    public void GivenTheCatalogDeclaresTheParameter(string parameter, string action)
    {
        var spec = Acceptance.CatalogSpec(action);
        Acceptance.Call(spec, "Param", parameter).Should().NotBeNull("{0} declares {1}, so only the driver can refuse it", action, parameter);
    }

    [When("StepReader validates the step and the driver marks {string} unsupported until {string}")]
    public void WhenStepReaderValidatesAndMarksUnsupported(string parameter, string owner)
    {
        var reader = Acceptance.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", this.request!)!;
        try
        {
            Acceptance.Call(reader, "Unsupported", parameter, owner);
        }
        catch (Exception exception) when (Acceptance.IsActionException(exception))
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
        var plain = Acceptance.FakeRequest(action, string.Empty);
        var reader = Acceptance.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", plain)!;
        Acceptance.Call(reader, "Unsupported", parameter, "PG-17").Should().BeSameAs(reader, "an absent parameter is not refused");
        Acceptance.Call(reader, "Has", parameter).Should().Be(false);
    }

    [Then("StepReader fails a fake {string} step with {string} naming {string} and {string}")]
    public void ThenStepReaderFailsAnUndeclaredParameter(string action, string yaml, string named, string declares)
    {
        var undeclared = Acceptance.FakeRequest(action, yaml);
        var act = () => Acceptance.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", undeclared);

        var thrown = act.Should().Throw<Exception>().Which;
        Acceptance.IsActionException(thrown).Should().BeTrue("StepReader.For throws an ActionException, got {0}", thrown.GetType().FullName);
        Acceptance.Get(thrown, "Reason").Should().Be(Acceptance.FailedReason);
        thrown.Message.Should().StartWith($"{action}: ").And.Contain($"unknown parameter(s) {named}").And.Contain(declares);
    }

    // ---------------- Clock service never reads the real clock ----------------

    [When("ServiceSeams builds the seams from the step's services")]
    public void WhenServiceSeamsBuildsTheSeams()
    {
        var reader = Acceptance.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", this.request!)!;
        var action = (string)Acceptance.Get(reader, "Action")!;
        var services = Acceptance.Call(reader, "Map", "services");
        services.Should().NotBeNull("the step gives services");
        var spec = Acceptance.CallStatic("OpaNet.Acceptance.Support.ServicesSpec", "Parse", services, $"{action}.services")!;
        this.seams = Acceptance.CallStatic("OpaNet.Acceptance.Support.ServiceSeams", "From", spec)!;
    }

    [When("the seams' IClock is read twice, at least {int} second of wall time apart")]
    public async Task WhenTheClockIsReadTwice(int seconds)
    {
        var clock = Acceptance.Get(this.seams!, "Clock")!;
        var time = (TimeProvider)Acceptance.Get(this.seams!, "TimeProvider")!;

        var started = Stopwatch.GetTimestamp();
        this.clockReads.Add(Acceptance.ReadClock(clock));
        this.timeProviderReads.Add(time.GetUtcNow());
        await Task.Delay(TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(50));
        this.clockReads.Add(Acceptance.ReadClock(clock));
        this.timeProviderReads.Add(time.GetUtcNow());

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
        var clock = Acceptance.Get(this.seams!, "Clock")!;
        Acceptance.TypeName(clock).Should().Be("OpaNet.Acceptance.Support.ScriptedClock", "the seam is the harness's scripted clock, never NodaTime's SystemClock");
        Acceptance.Get(clock, "Reads").Should().Be(reads);
    }

    [Then("the seams' TimeProvider returns exactly {string} on both reads")]
    public void ThenTheTimeProviderReturns(string instant)
    {
        var expected = ParseInstant(instant);
        var time = Acceptance.Get(this.seams!, "TimeProvider")!;
        time.Should().NotBeSameAs(TimeProvider.System);
        this.timeProviderReads.Should().Equal(expected, expected);
    }

    // ---------------- Capture shape is enforced ----------------

    [Given("a CaptureBuilder for {string} declaring every catalog capture key except {string}, each set to a value of its declared type")]
    public void GivenACaptureBuilderMissingAKey(string action, string missing)
    {
        var declared = Acceptance.EmbeddedCaptureTypes(action);
        declared.Keys.Should().Contain(missing, "the embedded catalog declares {0} for {1}", missing, action);
        Acceptance.CatalogKeys(action).Should().Equal(declared.Keys, "ActionCatalog and the UnitTest catalog copy agree on the keys");

        this.sampleValues = declared.ToDictionary(pair => pair.Key, pair => Acceptance.SampleOf(pair.Value), StringComparer.Ordinal);
        this.keysWithoutMissing = declared.Keys.Where(key => key != missing).ToList();

        var builder = Acceptance.New("OpaNet.Acceptance.Support.CaptureBuilder", action, this.keysWithoutMissing, false);
        foreach (var key in this.keysWithoutMissing)
        {
            Acceptance.Call(builder, "Set", key, this.sampleValues[key]);
        }

        this.capture = Acceptance.Call(builder, "Build")!;
        Acceptance.Call(this.capture, "Has", missing).Should().Be(false);
    }

    [When("CatalogShape.AssertMatches checks the built capture against the embedded catalog copy")]
    public void WhenCatalogShapeAssertMatchesChecks()
    {
        try
        {
            Acceptance.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", "engine.eval", this.capture!);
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
        this.failure.Message.Should().Contain("The capture of 'engine.eval' does not match actions.catalog.yaml").And.Contain($"'{key}'");
    }

    [Then("CatalogShape.Check reports exactly {string}")]
    public void ThenCatalogShapeCheckReports(string problem)
    {
        var problems = Acceptance.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", "engine.eval", this.capture!);
        problems.Should().BeAssignableTo<IEnumerable<string>>().Which.Should().Equal(problem);
    }

    [Then("the embedded catalog copy is byte-identical to {string}")]
    public void ThenTheEmbeddedCatalogIsByteIdentical(string relativePath)
    {
        var onDisk = File.ReadAllBytes(Path.Combine([RepoRoot, .. relativePath.Split('/')]));
        Acceptance.EmbeddedCatalogBytes().Should().Equal(onDisk, "CatalogShape checks against the catalog the suites declare");
    }

    [Then("CaptureBuilder.For {string} with every key but {string} set fails Build with {string}")]
    public void ThenCaptureBuilderForFailsBuild(string action, string missing, string message)
    {
        var builder = Acceptance.CallStatic("OpaNet.Acceptance.Support.CaptureBuilder", "For", action)!;
        Acceptance.Get(builder, "Keys").Should().BeAssignableTo<IEnumerable<string>>().Which.Should().Contain(missing);
        foreach (var key in this.keysWithoutMissing)
        {
            Acceptance.Call(builder, "Set", key, this.sampleValues[key]);
        }

        var act = () => Acceptance.Call(builder, "Build");

        var thrown = act.Should().Throw<Exception>().Which;
        Acceptance.IsActionException(thrown).Should().BeTrue("Build throws an ActionException, got {0}", thrown.GetType().FullName);
        Acceptance.Get(thrown, "Reason").Should().Be(Acceptance.FailedReason);
        thrown.Message.Should().Be(message);
    }

    [Then("the same capture with {string} set passes CatalogShape.AssertMatches")]
    public void ThenTheCompleteCapturePasses(string missing)
    {
        var builder = Acceptance.CallStatic("OpaNet.Acceptance.Support.CaptureBuilder", "For", "engine.eval")!;
        foreach (var key in this.keysWithoutMissing.Append(missing))
        {
            Acceptance.Call(builder, "Set", key, this.sampleValues[key]);
        }

        var complete = Acceptance.Call(builder, "Build")!;
        Acceptance.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", "engine.eval", complete);
        Acceptance.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", "engine.eval", complete)
            .Should().BeAssignableTo<IEnumerable<string>>().Which.Should().BeEmpty();
    }

    // ---------------- Workspace root honours OPANET_E2E_FS_ROOT ----------------

    [Given("{string} set to a fresh directory {string} under a TempDirFixture")]
    public void GivenTheFsRootIsSet(string variable, string name)
    {
        variable.Should().Be((string)Acceptance.Constant("OpaNet.Acceptance.Hosting.AcceptanceRun", "FsRootVariable")!);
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
            [(string)Acceptance.Constant("OpaNet.Acceptance.Hosting.AcceptanceRun", "FsRootVariable")!] = this.fsRoot,
        };
        this.run = Acceptance.StartRun(name => environment.GetValueOrDefault(name));
    }

    [When("case {string} begins through {string} and the run creates a workspace holding {string}")]
    public void WhenTheCaseBeginsAndCreatesAWorkspace(string caseName, string action, string file)
    {
        this.workspacePath = this.BeginAndCreateWorkspace(this.run!, caseName, action, file);
    }

    [Then("AcceptanceRun.FsRoot is that directory")]
    public void ThenFsRootIsThatDirectory()
    {
        Acceptance.Get(this.run!, "FsRoot").Should().Be(Path.GetFullPath(this.fsRoot!));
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
        this.endCapture = Acceptance.Handler(action, Acceptance.FakeRequest(action, string.Empty, this.run, caseName));
    }

    [Then("the {string} capture is disposed {int} with leaks {string}")]
    public void ThenTheCaptureIsDisposed(string action, int disposed, string leaks)
    {
        this.endCapture.Should().NotBeNull("{0} returned its capture", action);
        AssertDisposal(this.endCapture!, disposed, leaks);
        ((IDictionary)Acceptance.Get(this.run!, "Cases")!).Count.Should().Be(0);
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
        variable.Should().Be((string)Acceptance.Constant("OpaNet.Acceptance.Hosting.AcceptanceRun", "FsRootVariable")!);
        var unset = Acceptance.StartRun(_ => null);
        Acceptance.Get(unset, "FsRoot").Should().BeNull();

        var path = this.BeginAndCreateWorkspace(unset, "unrooted", "case.begin", "policy/b.rego");
        path.Should().StartWith(Path.Combine(Path.GetTempPath(), rootName) + Path.DirectorySeparatorChar);
        path.Should().NotStartWith(Path.GetFullPath(this.fsRoot!));

        var ended = Acceptance.Handler("case.end", Acceptance.FakeRequest("case.end", string.Empty, unset, "unrooted"))!;
        AssertDisposal(ended, 1, "[]");
        Directory.Exists(path).Should().BeFalse();
    }

    // ---------------- helpers ----------------

    private static string RepoRoot { get; } = FindRepoRoot();

    private static DateTimeOffset ParseInstant(string text) =>
        DateTimeOffset.ParseExact(text, "yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static void AssertDisposal(object capture, int disposed, string leaks)
    {
        Acceptance.Call(capture, "Value", "disposed").Should().Be((long)disposed);
        List<string> expected = leaks == "[]" ? [] : leaks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        Acceptance.Call(capture, "Value", "leaks").Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Should().Equal(expected);
    }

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

    private void AssertFailed()
    {
        this.failure.Should().NotBeNull("the step fails");
        Acceptance.IsActionException(this.failure!).Should().BeTrue("the failure is an ActionException, got {0}", this.failure!.GetType().FullName);
        Acceptance.Get(this.failure!, "Reason").Should().Be(Acceptance.FailedReason, "the step threw ActionException.Failed");
    }

    /// <summary>Begins <paramref name="caseName"/> through the real handler and creates its workspace through the run.</summary>
    private string BeginAndCreateWorkspace(object acceptanceRun, string caseName, string action, string file)
    {
        var begun = Acceptance.Handler(action, Acceptance.FakeRequest(action, string.Empty, acceptanceRun, caseName))!;
        Acceptance.Call(begun, "Value", "case").Should().Be($"fake/{caseName}");

        var context = Acceptance.Call(acceptanceRun, "For", Acceptance.FakeRequest("fixture.workspace", string.Empty, acceptanceRun, caseName))!;
        var workspace = Acceptance.Call(acceptanceRun, "CreateWorkspace", context)!;
        Acceptance.Call(workspace, "WriteFile", file, "package a");
        var path = (string)Acceptance.Get(workspace, "Path")!;

        // Safety net only: if case.end never runs, the scenario still removes the directory.
        this.disposables.Add(new DeleteDirectory(path));
        return path;
    }

    /// <summary>Deletes a directory on dispose when it still exists.</summary>
    private sealed class DeleteDirectory(string path) : IDisposable
    {
        public void Dispose()
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>
    /// Late-bound access to the acceptance binding, the Bdd.Suite runtime and the harness unit-test helpers, loaded once
    /// per test run from <c>OpaNet.Acceptance.UnitTest</c>'s output folder (built by this project's build-order reference
    /// in the same configuration). Reflection exceptions are unwrapped so the binding's own exception surfaces unchanged.
    /// </summary>
    private static class Acceptance
    {
        private const string HostAssemblyName = "OpaNet.Acceptance.UnitTest";
        private const string CatalogResource = "schema/actions.catalog.yaml";
        private static readonly Lazy<IReadOnlyList<Assembly>> Assemblies = new(Load);

        public static string FailedReason { get; } = (string)Get(CallStatic("Bdd.Suite.Actions.ActionException", "Failed", "probe")!, "Reason")!;

        public static Type Type(string fullName) =>
            Assemblies.Value.Select(assembly => assembly.GetType(fullName)).FirstOrDefault(type => type is not null)
            ?? throw new InvalidOperationException($"{fullName} is not in {string.Join(", ", Assemblies.Value.Select(a => a.GetName().Name))}.");

        public static string? TypeName(object value) => value.GetType().FullName;

        public static bool IsActionException(Exception exception) =>
            exception.GetType().FullName == "Bdd.Suite.Actions.ActionException";

        public static object New(string typeName, params object?[] args)
        {
            var type = Type(typeName);
            var constructor = Resolve(type.GetConstructors(), args, typeName);
            return Unwrap(() => constructor.Invoke(Complete(constructor, args)))!;
        }

        public static object? Get(object target, string name) =>
            Property(target.GetType(), name).GetValue(target);

        public static object? Constant(string typeName, string name) =>
            Type(typeName).GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? throw new InvalidOperationException($"{typeName}.{name} is not a public constant.");

        public static object? Call(object target, string name, params object?[] args)
        {
            var method = Resolve(target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name), args, name);
            return Unwrap(() => method.Invoke(target, Complete(method, args)));
        }

        public static object? CallStatic(string typeName, string name, params object?[] args)
        {
            var method = Resolve(Type(typeName).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name), args, $"{typeName}.{name}");
            return Unwrap(() => method.Invoke(null, Complete(method, args)));
        }

        /// <summary>An <c>ActionRequest</c> built by the harness's own <c>FakeActionRequest</c> from a step written as YAML.</summary>
        public static object FakeRequest(string action, string yaml, object? run = null, string caseName = "case") =>
            CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, run, caseName)!;

        /// <summary>Starts an <c>AcceptanceRun</c> the way <c>OpaNetExtension.Start</c> does, with a scenario-owned environment.</summary>
        public static object StartRun(Func<string, string?> environment) =>
            CallStatic("OpaNet.Acceptance.Hosting.AcceptanceRun", "Start", new Dictionary<string, string>(StringComparer.Ordinal), environment, RepoRoot)!;

        /// <summary>Runs the opanet handler registered for <paramref name="action"/> (case.begin -> CaseBegin).</summary>
        public static object? Handler(string action, object request)
        {
            var method = action switch
            {
                "case.begin" => "CaseBegin",
                "case.end" => "CaseEnd",
                _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Only case.begin and case.end are implemented at Stage 2.1."),
            };
            ((IEnumerable<string>)Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
                .Should().Contain(action);
            return CallStatic("OpaNet.Acceptance.OpaNetActions", method, request);
        }

        /// <summary>Reads NodaTime's <c>IClock.GetCurrentInstant()</c> once, as a UTC <see cref="DateTimeOffset"/>.</summary>
        public static DateTimeOffset ReadClock(object clock)
        {
            var instant = Call(clock, "GetCurrentInstant")!;
            return (DateTimeOffset)Call(instant, "ToDateTimeOffset")!;
        }

        /// <summary>The <c>ActionSpec</c> of <paramref name="action"/> in the binding's embedded catalog.</summary>
        public static object CatalogSpec(string action) =>
            Call(Type("OpaNet.Acceptance.Support.ActionCatalog").GetProperty("Default")!.GetValue(null)!, "Get", action)!;

        public static IReadOnlyList<string> CatalogKeys(string action) =>
            ((IEnumerable<string>)Get(CatalogSpec(action), "CaptureKeys")!).ToList();

        public static byte[] EmbeddedCatalogBytes()
        {
            var host = Assemblies.Value.Single(assembly => assembly.GetName().Name == HostAssemblyName);
            using var stream = host.GetManifestResourceStream(CatalogResource)
                ?? throw new InvalidOperationException($"{HostAssemblyName} embeds no {CatalogResource}.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }

        /// <summary>
        /// The declared JSON type of each capture key of <paramref name="action"/>, in order, read from the same embedded
        /// catalog copy <c>CatalogShape</c> checks against.
        /// </summary>
        public static IReadOnlyDictionary<string, string> EmbeddedCaptureTypes(string action)
        {
            using var reader = new StreamReader(new MemoryStream(EmbeddedCatalogBytes()));
            var text = reader.ReadToEnd();
            var root = Get(CallStatic("Bdd.Suite.Model.SuiteDocument", "Load", text)!, "Value")!;
            var entry = ((IEnumerable)Call(root, "List", "actions")!).Cast<object>()
                .Single(a => TypeName(a) == "Bdd.Suite.Model.OrderedMap" && (string?)Call(a, "Text", "name") == action);
            var properties = Call(Call(entry, "Map", "captures")!, "Map", "properties")!;
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            var ordered = new List<string>();
            foreach (var key in (IEnumerable<string>)Get(properties, "Keys")!)
            {
                types[key] = (string?)Call(Call(properties, "Map", key)!, "Text", "type") ?? "any";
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
            "object" => New("Bdd.Suite.Model.OrderedMap"),
            _ => null,
        };

        private static PropertyInfo Property(Type type, string name) =>
            type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{type.FullName} has no public property {name}.");

        private static T Resolve<T>(IEnumerable<T> candidates, object?[] args, string what)
            where T : MethodBase =>
            candidates.FirstOrDefault(candidate =>
            {
                var parameters = candidate.GetParameters();
                return parameters.Length >= args.Length &&
                    parameters.Skip(args.Length).All(p => p.HasDefaultValue) &&
                    parameters.Zip(args).All(pair => pair.Second is null
                        ? !pair.First.ParameterType.IsValueType || Nullable.GetUnderlyingType(pair.First.ParameterType) is not null
                        : pair.First.ParameterType.IsInstanceOfType(pair.Second));
            }) ?? throw new MissingMethodException($"No overload of {what} takes ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}).");

        private static object?[] Complete(MethodBase method, object?[] args) =>
            [.. args, .. method.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)];

        private static object? Unwrap(Func<object?> invoke)
        {
            try
            {
                return invoke();
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        private static IReadOnlyList<Assembly> Load()
        {
            var configuration = typeof(HandlerSupportTypesAndServiceSeamsSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
                ?? throw new InvalidOperationException("The test assembly records no build configuration.");
            var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
            var path = Path.Combine(RepoRoot, "tests", "bdd", "bindings", "dotnet", HostAssemblyName, "bin", configuration, targetFramework, $"{HostAssemblyName}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", HostAssemblyName, configuration);
            var context = new BindingLoadContext(path);
            return
            [
                context.LoadFromAssemblyPath(path),
                context.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance")),
                context.LoadFromAssemblyName(new AssemblyName("Bdd.Suite")),
            ];
        }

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

        /// <summary>Resolves the harness's dependencies (Bdd.Suite, YamlDotNet 16, JsonSchema.Net 7, NodaTime, MSTest) from its deps.json.</summary>
        private sealed class BindingLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.HandlerSupport")
        {
            private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

            protected override Assembly? Load(AssemblyName assemblyName)
            {
                var path = this.resolver.ResolveAssemblyToPath(assemblyName);
                return path is null ? null : this.LoadFromAssemblyPath(path);
            }
        }
    }
}
