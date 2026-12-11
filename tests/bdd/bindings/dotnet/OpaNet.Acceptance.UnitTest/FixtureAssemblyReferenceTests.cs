// -----------------------------------------------------------------------
// <copyright file="FixtureAssemblyReferenceTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// The harness loads <c>OpaNet.TestFixtures</c> into BddSuite's load context, so the designer factory and its
/// product-side closure live in <c>OpaNet.TestFixtures.Designer</c> instead (Stage 5.3, D-33 (a)). This pins the
/// fixture assembly's own metadata against a reference to the designer host, the designer fixtures, MVC testing or the
/// product's JsonSchema.Net.
/// </summary>
[TestClass]
public sealed class FixtureAssemblyReferenceTests
{
    [TestMethod]
    public void TheLoadedFixtureAssembly_ReferencesNoDesignerAssembly()
    {
        var fixtures = typeof(TempDirFixture).Assembly;
        fixtures.GetName().Name.Should().Be("OpaNet.TestFixtures");

        fixtures.GetReferencedAssemblies().Select(a => a.Name).Should().NotContain(
            ["OpaNet.Designer.Host", "OpaNet.TestFixtures.Designer", "Microsoft.AspNetCore.Mvc.Testing", "JsonSchema.Net"]);
    }
}
