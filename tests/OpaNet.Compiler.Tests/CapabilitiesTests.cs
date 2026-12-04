// -----------------------------------------------------------------------
// <copyright file="CapabilitiesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Compiler.Tests;

using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Types;

/// <summary>Stage 3.1: <see cref="Capabilities"/> loading, the supported profile (D12, C-12) and missing-builtin query.</summary>
[TestClass]
public sealed class CapabilitiesTests
{
    private static readonly string[] FiveFeatures =
        ["keywords_in_refs", "rego_v1", "rego_v2", "rego_v2_import", "template_strings"];

    [TestMethod]
    public void Opa_1_23_0_Has207Builtins_TheFiveFeatures_AndUnrestrictedNetwork()
    {
        var capabilities = Capabilities.Opa_1_23_0;

        capabilities.Builtins.Should().HaveCount(207);
        capabilities.Builtins.Select(b => b.Name).Should().BeInAscendingOrder(StringComparer.Ordinal);
        capabilities.Features.Should().BeEquivalentTo(FiveFeatures);
        capabilities.Features.Should().BeEquivalentTo(CapabilityFeatures.All);
        capabilities.FutureKeywords.Should().Equal("and", "not", "or");
        capabilities.AllowNet.Should().BeNull();
        Capabilities.Opa_1_23_0.Should().BeSameAs(capabilities);
    }

    [TestMethod]
    public void Opa_1_23_0_CatalogResolvesCount_ToOneCollectionOrStringArgument_AndANumberResult()
    {
        var count = BuiltinCatalog.Opa_1_23_0["count"];

        count.Decl.Args.Should().ContainSingle()
            .Which.Should().Be(new AnyType(
            [
                StringType.Instance,
                new ArrayType([], AnyType.Instance),
                new ObjectType([], new DynamicProperty(AnyType.Instance, AnyType.Instance)),
                new SetType(AnyType.Instance),
            ]));
        count.Decl.Result.Should().Be(NumberType.Instance);
        count.Decl.Variadic.Should().BeNull();
        count.Decl.ToString().Should().Be("(any<string, array[any], object[any: any], set[any]>) => number");
        count.Nondeterministic.Should().BeFalse();
        count.Infix.Should().BeNull();
        count.Categories.Should().Equal("aggregates");
        count.Description.Should().StartWith("Count takes a collection or string");
        count.Parameters.Should().Equal(new BuiltinParameter("collection", "the set/array/object/string to be counted"));
        count.ResultParameter!.Name.Should().Be("n");
    }

    [TestMethod]
    public void Opa_1_23_0_CarriesInfixNondeterministicDeprecatedRelationAndVariadicFlags()
    {
        var catalog = BuiltinCatalog.Opa_1_23_0;

        catalog["plus"].Infix.Should().Be("+");
        catalog["internal.member_2"].Infix.Should().Be("in");
        catalog.Descriptors.Count(d => d.Infix is not null).Should().Be(17);
        catalog["http.send"].Nondeterministic.Should().BeTrue();
        catalog.Descriptors.Count(d => d.Nondeterministic).Should().Be(11);
        catalog["all"].Deprecated.Should().BeTrue();
        catalog["walk"].Relation.Should().BeTrue();
        catalog["print"].Decl.Should().Be(new FunctionType([], null, AnyType.Instance));
        catalog["internal.print"].Decl.Result.Should().BeNull();
        catalog["internal.print"].ResultParameter.Should().BeNull();
        catalog["minus"].Categories.Should().Equal("numbers", "sets");
        catalog["assign"].Categories.Should().BeEmpty();
    }

    [TestMethod]
    public void CreateSupported_IsTheIntersectionWithOpa_1_23_0_PlusAllFiveFeatures()
    {
        var supported = Capabilities.CreateSupported(["count", "plus", "not_a_builtin"]);

        supported.Builtins.Select(b => b.Name).Should().Equal("count", "plus");
        supported.Features.Should().BeEquivalentTo(FiveFeatures);
        supported.Catalog.Contains("not_a_builtin").Should().BeFalse();
        supported.Builtins[0].Should().BeSameAs(BuiltinCatalog.Opa_1_23_0["count"]);
    }

    [TestMethod]
    public void CreateSupported_IgnoresOrderAndDuplicates_AndAllNamesYieldTheFullProfile()
    {
        Capabilities.CreateSupported(["plus", "count", "plus"])
            .Should().Be(Capabilities.CreateSupported(["count", "plus"]));
        Capabilities.CreateSupported(Capabilities.Opa_1_23_0.Builtins.Select(b => b.Name))
            .Should().Be(Capabilities.Opa_1_23_0);
        Capabilities.CreateSupported([]).Builtins.Should().BeEmpty();
        Capabilities.CreateSupported([]).Should().NotBe(Capabilities.CreateSupported(["count"]));
    }

    [TestMethod]
    public void FindMissingBuiltins_ReturnsTheSortedCapabilityNamesAbsentFromTheRegistry()
    {
        var missing = Capabilities.Opa_1_23_0.FindMissingBuiltins(["count"]);

        missing.Should().HaveCount(206);
        missing.Should().BeInAscendingOrder(StringComparer.Ordinal);
        missing.Should().Contain("crypto.sha256").And.NotContain("count");
    }

    [TestMethod]
    public void FindMissingBuiltins_IsEmptyForTheSupportedProfileOfTheSameRegistry()
    {
        string[] registry = ["plus", "count", "not_a_builtin"];

        Capabilities.CreateSupported(registry).FindMissingBuiltins(registry).Should().BeEmpty();
    }

    [TestMethod]
    public void Load_ReadsOpaFormat_DistinguishingAbsentFromEmptyAllowNet()
    {
        const string Json = """
            {
              "builtins": [
                { "name": "count", "decl": { "type": "function", "args": [ { "type": "any" } ], "result": { "type": "number" } } },
                { "name": "custom.f", "decl": { "type": "function", "result": { "type": "string" } }, "nondeterministic": true }
              ],
              "features": [ "rego_v2" ],
              "future_keywords": [ "in" ],
              "allow_net": [],
              "wasm_abi_versions": [ { "version": 1, "minor_version": 2 } ]
            }
            """;

        var capabilities = Load(Json);

        capabilities.Builtins.Select(b => b.Name).Should().Equal("count", "custom.f");
        capabilities.Features.Should().Equal("rego_v2");
        capabilities.HasFeature(CapabilityFeatures.RegoV2).Should().BeTrue();
        capabilities.HasFeature(CapabilityFeatures.RegoV1).Should().BeFalse();
        capabilities.FutureKeywords.Should().Equal("in");
        capabilities.AllowNet.Should().NotBeNull().And.BeEmpty();
        capabilities.Catalog["count"].Categories.Should().Equal("aggregates");
        capabilities.Catalog["custom.f"].Nondeterministic.Should().BeTrue();
        capabilities.Catalog["custom.f"].Categories.Should().BeEmpty();
        capabilities.Catalog["custom.f"].Description.Should().BeNull();

        Load("""{ "builtins": [] }""").AllowNet.Should().BeNull();
        Load("""{ "builtins": [], "allow_net": ["example.com"] }""").AllowNet.Should().Equal("example.com");
    }

    [TestMethod]
    [DataRow("""[1]""", "*root must be a JSON object*")]
    [DataRow("""{ "features": [] }""", "*'builtins'*")]
    [DataRow("""{ "builtins": [ { "decl": { "type": "function" } } ] }""", "*builtins[0]*'name'*")]
    [DataRow("""{ "builtins": [ { "name": "f" } ] }""", "*'f'*'decl'*")]
    [DataRow("""{ "builtins": [ { "name": "f", "decl": { "type": "number" } } ] }""", "*'f'*'function'*")]
    [DataRow("""{ "builtins": [ { "name": "f", "decl": { "type": "function", "args": [ { "type": "tuple" } ] } } ] }""", "*'f'*unknown type 'tuple'*")]
    [DataRow("""{ "builtins": [ { "name": "f", "decl": { "type": "function" } }, { "name": "f", "decl": { "type": "function" } } ] }""", "*builtins[1]*duplicate builtin 'f'*")]
    [DataRow("""{ "builtins": [], "features": [ 1 ] }""", "*features*")]
    [DataRow("""{ "builtins": [ """, "capabilities.json:*")]
    [DataRow("""{ "builtins": [ { "name": "f", "decl": { "type": "function" }, "nondeterministic": "true" } ] }""", "*builtins[0] ('f'): 'nondeterministic' must be a boolean, found String*")]
    [DataRow("""{ "builtins": [ { "name": "f", "decl": { "type": "function" }, "deprecated": 1 } ] }""", "*('f'): 'deprecated' must be a boolean, found Number*")]
    [DataRow("""{ "builtins": [ { "name": "f", "decl": { "type": "function" }, "relation": {} } ] }""", "*('f'): 'relation' must be a boolean, found Object*")]
    [DataRow("""{ "builtins": [ { "name": "f", "decl": { "type": "function" }, "infix": 5 } ] }""", "*('f'): 'infix' must be a string, found Number*")]
    public void Load_RejectsMalformedDocuments(string json, string message)
    {
        FluentActions.Invoking(() => Load(json))
            .Should().Throw<InvalidDataException>().WithMessage(message);
    }

    [TestMethod]
    public void Load_ReadsNullFlagsAsFalse()
    {
        var f = Load("""{ "builtins": [ { "name": "f", "decl": { "type": "function" }, "nondeterministic": null, "relation": false, "infix": null } ] }""")
            .Catalog["f"];

        f.Nondeterministic.Should().BeFalse();
        f.Relation.Should().BeFalse();
        f.Infix.Should().BeNull();
    }

    [TestMethod]
    [DataRow("\"nondeterministic\": true")]
    [DataRow("\"deprecated\": true")]
    [DataRow("\"relation\": true")]
    [DataRow("\"infix\": \"+\"")]
    public void Equals_DistinguishesProfilesThatDifferOnlyInABuiltinFlag(string flag)
    {
        const string Template = """{ "builtins": [ { "name": "f", "decl": { "type": "function" }FLAG } ] }""";
        var plain = Load(Template.Replace("FLAG", string.Empty, StringComparison.Ordinal));
        var flagged = Load(Template.Replace("FLAG", ", " + flag, StringComparison.Ordinal));

        flagged.Should().NotBe(plain);
        flagged.Equals(plain).Should().BeFalse();
        Load(Template.Replace("FLAG", ", " + flag, StringComparison.Ordinal)).Should().Be(flagged);
    }

    [TestMethod]
    public void ExposedCollections_RejectMutation_SoEnumerationLookupAndMissingNamesStayConsistent()
    {
        var supported = Capabilities.CreateSupported(["count", "plus"]);
        var loaded = Load("""{ "builtins": [], "future_keywords": [ "in" ], "allow_net": [ "example.com" ] }""");
        var count = supported.Catalog["count"];

        FluentActions.Invoking(() => ((IList<BuiltinDescriptor>)supported.Builtins).Clear()).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => ((IList<BuiltinDescriptor>)supported.Catalog.Descriptors).RemoveAt(0)).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => ((IList<string>)loaded.AllowNet!).Add("evil.example")).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => ((IList<string>)loaded.FutureKeywords).Clear()).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => ((IList<string>)count.Categories).Clear()).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => ((IList<BuiltinParameter>)count.Parameters).Clear()).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => ((IList<RegoType>)count.Decl.Args).Clear()).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => ((IList<RegoType>)((AnyType)count.Decl.Args[0]).Of).Clear()).Should().Throw<NotSupportedException>();

        supported.Builtins.Select(b => b.Name).Should().Equal("count", "plus");
        supported.Catalog.Count.Should().Be(2);
        supported.ContainsBuiltin("count").Should().BeTrue();
        supported.FindMissingBuiltins([]).Should().Equal("count", "plus");
        loaded.AllowNet.Should().Equal("example.com");
        count.Decl.Args.Should().ContainSingle();
    }

    [TestMethod]
    public void Constructors_SnapshotTheCallersLists()
    {
        var args = new List<RegoType> { NumberType.Instance };
        var categories = new List<string> { "numbers" };
        var function = new FunctionType(args, NumberType.Instance);
        var withArgs = function with { Args = args };
        var descriptor = new BuiltinDescriptor("f", function, false, categories, null, null);
        var descriptors = new List<BuiltinDescriptor> { descriptor };
        var catalog = BuiltinCatalog.Create(descriptors);

        args.Clear();
        categories.Clear();
        descriptors.Clear();

        function.Args.Should().Equal(NumberType.Instance);
        withArgs.Args.Should().Equal(NumberType.Instance);
        descriptor.Categories.Should().Equal("numbers");
        catalog.Descriptors.Should().ContainSingle();
        catalog.Contains("f").Should().BeTrue();
    }

    private static Capabilities Load(string json) => Capabilities.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));
}
