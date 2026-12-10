// -----------------------------------------------------------------------
// <copyright file="TestInventoryTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Reflection;
using System.Reflection.Emit;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 3.1: the moved-test inventory rule of architecture 9.5 (in-process). The sample test classes are emitted into
/// in-memory assemblies, so two "versions" of the same class can be described side by side and nothing here is
/// discovered as a real test.
/// </summary>
[TestClass]
public sealed class TestInventoryTests
{
    private static readonly SampleClass Infrastructure = new("HarnessBaselineCapture", Infrastructure: true, Methods: [new("CaptureConformanceBaselines")]);

    [TestMethod]
    public void MarkedClass_IsAbsentFromBothDescriptions_AndARenamedTestIsReportedMissing()
    {
        var before = TestInventory.Describe(Emit(
            new SampleClass("OriginalTests", Methods: [new("Alpha"), new("Beta")]),
            Infrastructure));
        var after = TestInventory.Describe(Emit(
            new SampleClass("OriginalTests", Methods: [new("Alpha"), new("BetaRenamed")]),
            Infrastructure,
            new SampleClass("HarnessBaselineTests", Infrastructure: true, Methods: [new("CompareOutcomes"), new("InventoryContainsBaseline")])));

        before.Should().Be("Samples.OriginalTests.Alpha\nSamples.OriginalTests.Beta\n");
        after.Should().Be("Samples.OriginalTests.Alpha\nSamples.OriginalTests.BetaRenamed\n");
        TestInventory.Missing(before, after).Should().Equal("Samples.OriginalTests.Beta");
        TestInventory.Added(before, after).Should().Equal("Samples.OriginalTests.BetaRenamed");
    }

    [TestMethod]
    public void AddedTest_IsNotMissing_SoContainmentPasses()
    {
        var before = TestInventory.Describe(Emit(new SampleClass("OriginalTests", Methods: [new("Alpha")])));
        var after = TestInventory.Describe(Emit(new SampleClass("OriginalTests", Methods: [new("Alpha"), new("Gamma")]), new SampleClass("NewTests", Methods: [new("Delta")])));

        TestInventory.Missing(before, after).Should().BeEmpty();
        TestInventory.Added(before, after).Should().Equal("Samples.NewTests.Delta", "Samples.OriginalTests.Gamma");
    }

    [TestMethod]
    public void DataRows_AreListedByDisplayName_OrByInvariantArguments()
    {
        var text = TestInventory.Describe(Emit(new SampleClass("RowTests", Methods:
        [
            new("Rows", Rows: [new(["a", 1]), new([null, 2.5]), new(["x"], DisplayName: "custom name"), new(["line\nbreak"])]),
        ])));

        text.Should().Be(
            "Samples.RowTests.Rows\n" +
            "Samples.RowTests.Rows [a,1]\n" +
            "Samples.RowTests.Rows [custom name]\n" +
            "Samples.RowTests.Rows [line\\nbreak]\n" +
            "Samples.RowTests.Rows [null,2.5]\n");
    }

    [TestMethod]
    public void RemovedDataRow_IsReportedMissing()
    {
        var before = TestInventory.Describe(Emit(new SampleClass("RowTests", Methods: [new("Rows", Rows: [new(["a"]), new(["b"])])])));
        var after = TestInventory.Describe(Emit(new SampleClass("RowTests", Methods: [new("Rows", Rows: [new(["a"])])])));

        TestInventory.Missing(before, after).Should().Equal("Samples.RowTests.Rows [b]");
    }

    [TestMethod]
    public void TypesAndMethodsThatAreNotTests_AreLeftOut()
    {
        var text = TestInventory.Describe(Emit(
            new SampleClass("Helper", TestClass: false, Methods: [new("Alpha")]),
            new SampleClass("MixedTests", Methods: [new("Alpha"), new("NotATest", TestMethod: false)])));

        text.Should().Be("Samples.MixedTests.Alpha\n");
    }

    [TestMethod]
    public void InfrastructureTypes_AreExactlyTheMarkedTypes()
    {
        var assembly = Emit(new SampleClass("OriginalTests", Methods: [new("Alpha")]), Infrastructure);

        TestInventory.InfrastructureTypes(assembly).Select(t => t.FullName).Should().Equal("Samples.HarnessBaselineCapture");
    }

    [TestMethod]
    public void RealAssembly_ListsThisTest_AndItsDataRows()
    {
        var text = TestInventory.Describe(typeof(TestInventoryTests).Assembly);

        text.Should().Contain($"{typeof(TestInventoryTests).FullName}.{nameof(this.RealAssembly_ListsThisTest_AndItsDataRows)}\n");
        text.Should().Contain($"{typeof(GoldenComparerTests).FullName}.{nameof(GoldenComparerTests.EachNormalizer_MakesItsDifferenceEqual)} [b\\na\\n,a\\nb\\n,Order]\n");
        text.Split('\n').SkipLast(1).Should().BeInAscendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems();
    }

    private static Assembly Emit(params SampleClass[] classes)
    {
        var name = "Samples" + Guid.NewGuid().ToString("N");
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule(name);
        foreach (var sample in classes)
        {
            var type = module.DefineType("Samples." + sample.Name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            if (sample.TestClass)
            {
                type.SetCustomAttribute(Attribute<TestClassAttribute>());
            }

            if (sample.Infrastructure)
            {
                type.SetCustomAttribute(Attribute<BaselineInfrastructureAttribute>());
            }

            type.DefineDefaultConstructor(MethodAttributes.Public);
            foreach (var sampleMethod in sample.Methods)
            {
                var arity = sampleMethod.Rows?.Max(r => r.Data.Length) ?? 0;
                var method = type.DefineMethod(sampleMethod.Name, MethodAttributes.Public, typeof(void), Enumerable.Repeat(typeof(object), arity).ToArray());
                method.GetILGenerator().Emit(OpCodes.Ret);
                if (sampleMethod.TestMethod)
                {
                    method.SetCustomAttribute(Attribute<TestMethodAttribute>());
                }

                foreach (var row in sampleMethod.Rows ?? [])
                {
                    var constructor = typeof(DataRowAttribute).GetConstructor([typeof(object[])])!;
                    var displayName = typeof(DataRowAttribute).GetProperty(nameof(DataRowAttribute.DisplayName))!;
                    method.SetCustomAttribute(row.DisplayName is null
                        ? new CustomAttributeBuilder(constructor, [row.Data])
                        : new CustomAttributeBuilder(constructor, [row.Data], [displayName], [row.DisplayName]));
                }
            }

            type.CreateType();
        }

        return assembly;
    }

    private static CustomAttributeBuilder Attribute<T>()
        where T : Attribute => new(typeof(T).GetConstructor(Type.EmptyTypes)!, []);

    private sealed record SampleClass(string Name, bool TestClass = true, bool Infrastructure = false, SampleMethod[]? Methods = null)
    {
        public SampleMethod[] Methods { get; } = Methods ?? [];
    }

    private sealed record SampleMethod(string Name, bool TestMethod = true, SampleRow[]? Rows = null);

    private sealed record SampleRow(object?[] Data, string? DisplayName = null);
}
