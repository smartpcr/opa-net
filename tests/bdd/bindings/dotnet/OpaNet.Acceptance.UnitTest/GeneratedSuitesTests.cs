// -----------------------------------------------------------------------
// <copyright file="GeneratedSuitesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Reflection;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Suites;

/// <summary>
/// Reflects over the suites Smartpcr.BddSuite.Testing generated into <c>OpaNet.Acceptance.MsTest</c> (Stage 1.1): one
/// <c>Suite_&lt;id&gt;</c> class per YAML suite, compiled against the repository's MSTest 3.6.4 through the project's
/// BddSuiteMsTest3Compatibility rewrite, with every effective tag as a <c>[TestCategory]</c>.
/// </summary>
[TestClass]
public sealed class GeneratedSuitesTests
{
    private const string SuitesNamespace = "OpaNet.Acceptance.Suites";
    private const int SuiteCount = 30;

    private static readonly Assembly Generated = typeof(Suite_RegoLanguage).Assembly;

    [TestMethod]
    public void TheGeneratedAssembly_HasOneTestClassPerSuite()
    {
        var suites = SuiteClasses();

        suites.Should().HaveCount(SuiteCount, "tests/bdd/suites holds {0} suites, one generated class each", SuiteCount);
        suites.Should().OnlyContain(type => type.GetCustomAttribute<TestClassAttribute>() != null);
    }

    [TestMethod]
    public void TheGeneratedAssembly_IsBuiltAgainstMsTest364()
    {
        var framework = typeof(TestMethodAttribute).Assembly;
        var informational = framework.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        informational.Should().StartWith("3.6.4", "MSTest stays at 3.6.4 (AD-2, HC-3)");
        Generated.GetReferencedAssemblies()
            .Should().Contain(reference => reference.Name == framework.GetName().Name && reference.Version == framework.GetName().Version);
    }

    [TestMethod]
    public void EveryGeneratedTestMethod_KeepsItsCaseNameAsDisplayName()
    {
        var methods = SuiteClasses()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Select(method => (method, attribute: method.GetCustomAttribute<TestMethodAttribute>()))
            .Where(pair => pair.attribute is not null)
            .ToList();

        methods.Should().NotBeEmpty();
        methods.Should().OnlyContain(pair => !string.IsNullOrWhiteSpace(pair.attribute!.DisplayName));
        methods.Should().OnlyContain(pair => pair.method.GetCustomAttributes<TestCategoryAttribute>().Any());
    }

    [TestMethod]
    public void Rego001_CarriesItsEffectiveTagsAsCategories()
    {
        var method = typeof(Suite_RegoLanguage).GetMethod(nameof(Suite_RegoLanguage.Rego001BooleanValuesAndExpressions))!;

        method.GetCustomAttribute<TestMethodAttribute>()!.DisplayName.Should().Be("rego-001-boolean-values-and-expressions");
        method.GetCustomAttributes<TestCategoryAttribute>()
            .SelectMany(attribute => attribute.TestCategories)
            .Should().Contain(["opanet", "ts_01", "rego", "language", "REGO-001", "in-process", "gate", "cover"]);
    }

    private static List<Type> SuiteClasses() =>
        Generated.GetTypes()
            .Where(type => type.Namespace == SuitesNamespace && type.Name.StartsWith("Suite_", StringComparison.Ordinal))
            .ToList();
}
