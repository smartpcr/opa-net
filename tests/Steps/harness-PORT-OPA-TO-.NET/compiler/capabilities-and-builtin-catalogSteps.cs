// -----------------------------------------------------------------------
// <copyright file="capabilities-and-builtin-catalogSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.compiler;

using System.Text.Json;
using FluentAssertions;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Types;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>capabilities-and-builtin-catalog.feature</c> (Stage 3.1). The profile under test is the
/// <c>capabilities.json</c> embedded in OpaNet.Compiler; the oracle is the vendored copy embedded in this assembly.
/// </summary>
[Binding]
public sealed class CapabilitiesAndBuiltinCatalogSteps
{
    private readonly IReqnrollOutputHelper output;

    private Capabilities? pinned;
    private Capabilities? inspected;
    private BuiltinDescriptor? count;
    private List<string> implementedNames = [];
    private Capabilities? supported;
    private List<string> registryNames = [];
    private IReadOnlyList<string> missing = [];

    public CapabilitiesAndBuiltinCatalogSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private Capabilities Pinned => this.pinned ?? throw new InvalidOperationException("No pinned profile was loaded.");

    private Capabilities Inspected => this.inspected ?? throw new InvalidOperationException("The profile was not inspected.");

    private Capabilities Supported => this.supported ?? throw new InvalidOperationException("CreateSupported did not run.");

    private BuiltinDescriptor Count => this.count ?? throw new InvalidOperationException("'count' was not resolved.");

    // ---------------- pinned instance ----------------
    [Given(@"^the pinned capabilities profile Capabilities\.Opa_1_23_0$")]
    public void GivenThePinnedProfile()
    {
        this.pinned = Capabilities.Opa_1_23_0;
    }

    [When(@"^the profile is inspected$")]
    public void WhenTheProfileIsInspected()
    {
        this.inspected = this.Pinned;
        this.output.WriteLine($"opa_1_23_0.builtins={this.inspected.Builtins.Count} features={string.Join(",", this.inspected.Features)}");
    }

    [Then(@"^it has (\d+) builtins$")]
    public void ThenItHasBuiltins(int expected)
    {
        this.Inspected.Builtins.Should().HaveCount(expected);
        this.Inspected.Catalog.Count.Should().Be(expected);
        BuiltinCatalog.Opa_1_23_0.Count.Should().Be(expected);
    }

    [Then(@"^its builtin names equal the names in the vendored OPA 1\.23\.0 capabilities\.json$")]
    public void ThenNamesEqualVendoredFile()
    {
        var bytes = EmbeddedCorpus.ReadBytes(typeof(CapabilitiesAndBuiltinCatalogSteps).Assembly, EmbeddedCorpus.CapabilitiesResource);
        using var document = JsonDocument.Parse(bytes);
        var vendored = document.RootElement.GetProperty("builtins").EnumerateArray()
            .Select(b => b.GetProperty("name").GetString()!)
            .ToList();

        this.Inspected.Builtins.Select(b => b.Name).Should().Equal(vendored);
    }

    [Then(@"^it has exactly these features$")]
    public void ThenItHasExactlyTheseFeatures(DataTable table)
    {
        var expected = table.Rows.Select(r => r["feature"]).ToList();
        this.Inspected.Features.Should().BeEquivalentTo(expected);
        foreach (var feature in expected)
        {
            this.Inspected.HasFeature(feature).Should().BeTrue($"the pinned profile lists '{feature}'");
        }
    }

    [Then(@"^BuiltinCatalog\.Opa_1_23_0 resolves ""([^""]+)"" to exactly one argument$")]
    public void ThenCatalogResolvesToOneArgument(string name)
    {
        BuiltinCatalog.Opa_1_23_0.TryGet(name, out var descriptor).Should().BeTrue($"'{name}' is an OPA 1.23.0 builtin");
        descriptor!.Name.Should().Be(name);
        descriptor.Decl.Args.Should().ContainSingle();
        descriptor.Decl.Variadic.Should().BeNull();
        this.Inspected.Catalog[name].Should().BeSameAs(descriptor);
        this.count = descriptor;
    }

    [Then(@"^that argument accepts any of string, array, set and object$")]
    public void ThenThatArgumentAcceptsCollectionsOrString()
    {
        var any = this.Count.Decl.Args[0].Should().BeOfType<AnyType>().Subject;
        any.Of.Should().HaveCount(4);
        any.Of.Should().ContainSingle(t => t is StringType);
        any.Of.OfType<ArrayType>().Should().ContainSingle().Which.Should().Be(new ArrayType([], AnyType.Instance));
        any.Of.OfType<SetType>().Should().ContainSingle().Which.Should().Be(new SetType(AnyType.Instance));
        any.Of.OfType<ObjectType>().Should().ContainSingle()
            .Which.Should().Be(new ObjectType([], new DynamicProperty(AnyType.Instance, AnyType.Instance)));
    }

    [Then(@"^the result type of ""([^""]+)"" is number$")]
    public void ThenResultIsNumber(string name)
    {
        this.Count.Name.Should().Be(name);
        this.Count.Decl.Result.Should().Be(NumberType.Instance);
    }

    [Then(@"^the catalog does not resolve ""([^""]+)"" or ""([^""]+)""$")]
    public void ThenCatalogDoesNotResolve(string first, string second)
    {
        foreach (var name in new[] { first, second })
        {
            BuiltinCatalog.Opa_1_23_0.Contains(name).Should().BeFalse($"lookup of '{name}' is exact and case-sensitive");
            FluentActions.Invoking(() => BuiltinCatalog.Opa_1_23_0[name]).Should().Throw<KeyNotFoundException>();
        }
    }

    // ---------------- supported profile ----------------
    [Given(@"^the implemented builtin names$")]
    public void GivenTheImplementedNames(DataTable table)
    {
        this.implementedNames = table.Rows.Select(r => r["name"]).ToList();
    }

    [When(@"^CreateSupported runs$")]
    public void WhenCreateSupportedRuns()
    {
        this.supported = Capabilities.CreateSupported(this.implementedNames);
        this.output.WriteLine($"supported.builtins={string.Join(",", this.supported.Builtins.Select(b => b.Name))}");
    }

    [Then(@"^the supported profile contains exactly these builtins$")]
    public void ThenSupportedContainsExactly(DataTable table)
    {
        var expected = table.Rows.Select(r => r["name"]).ToList();
        this.Supported.Builtins.Select(b => b.Name).Should().Equal(expected);
        this.Supported.Catalog.Count.Should().Be(expected.Count);
        foreach (var name in expected)
        {
            this.Supported.ContainsBuiltin(name).Should().BeTrue();
        }
    }

    [Then(@"^the supported profile has all five OPA 1\.23\.0 features$")]
    public void ThenSupportedHasAllFiveFeatures()
    {
        this.Supported.Features.Should().HaveCount(5);
        this.Supported.Features.Should().BeEquivalentTo(Capabilities.Opa_1_23_0.Features);
        this.Supported.Features.Should().BeEquivalentTo(CapabilityFeatures.All);
    }

    [Then(@"^the supported builtin ""([^""]+)"" is the same descriptor as in the pinned catalog$")]
    public void ThenSupportedDescriptorIsPinned(string name)
    {
        this.Supported.Catalog[name].Should().BeSameAs(BuiltinCatalog.Opa_1_23_0[name]);
    }

    [Then(@"^the supported catalog does not resolve ""([^""]+)""$")]
    public void ThenSupportedDoesNotResolve(string name)
    {
        this.Supported.ContainsBuiltin(name).Should().BeFalse();
        this.Supported.Catalog.TryGet(name, out _).Should().BeFalse();
    }

    // ---------------- missing builtins ----------------
    [Given(@"^the registry builtin names$")]
    public void GivenTheRegistryNames(DataTable table)
    {
        this.registryNames = table.Rows.Select(r => r["name"]).ToList();
    }

    [When(@"^FindMissingBuiltins runs$")]
    public void WhenFindMissingBuiltinsRuns()
    {
        this.missing = this.Pinned.FindMissingBuiltins(this.registryNames);
        this.output.WriteLine($"missing.count={this.missing.Count}");
    }

    [Then(@"^it returns (\d+) names$")]
    public void ThenItReturnsNames(int expected)
    {
        this.missing.Should().HaveCount(expected);
    }

    [Then(@"^the names are sorted ordinally without duplicates$")]
    public void ThenNamesSorted()
    {
        this.missing.Should().BeInAscendingOrder(StringComparer.Ordinal);
        this.missing.Should().OnlyHaveUniqueItems();
    }

    [Then(@"^the names include ""([^""]+)""$")]
    public void ThenNamesInclude(string name)
    {
        this.missing.Should().Contain(name);
    }

    [Then(@"^the names exclude ""([^""]+)""$")]
    public void ThenNamesExclude(string name)
    {
        this.missing.Should().NotContain(name);
    }

    [Then(@"^the names equal every pinned builtin name except ""([^""]+)""$")]
    public void ThenNamesEqualPinnedExcept(string name)
    {
        var expected = this.Pinned.Builtins.Select(b => b.Name)
            .Where(n => !string.Equals(n, name, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        this.missing.Should().Equal(expected);
    }
}
