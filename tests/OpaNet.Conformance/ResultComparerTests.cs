// -----------------------------------------------------------------------
// <copyright file="ResultComparerTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>Result comparison honours the YAML flags (E2E-P1-10).</summary>
[TestClass]
public sealed class ResultComparerTests
{
    private const string UnsafeVarMessage = "1 error occurred: a.rego:3: rego_unsafe_var_error: var x is unsafe";

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(false, false)]
    public void WantResult_RowOrder_MattersOnlyWithoutSortBindings(bool sortBindings, bool expectedPass)
    {
        var testCase = Case() with { WantResult = [Row("x", "1"), Row("x", "2")], SortBindings = sortBindings };

        var result = ResultComparer.Compare(testCase, Rows(("x", "2"), ("x", "1")));

        result.Passed.Should().Be(expectedPass);
    }

    [TestMethod]
    public void WantResult_SortBindings_SortsArrayValuedBindings()
    {
        var testCase = Case() with { WantResult = [Row("x", "[1, 2, 3]")], SortBindings = true };

        ResultComparer.Compare(testCase, Rows(("x", "[3, 1, 2]"))).Passed.Should().BeTrue();
        ResultComparer.Compare(testCase with { SortBindings = false }, Rows(("x", "[3, 1, 2]"))).Passed.Should().BeFalse();
    }

    [TestMethod]
    public void WantResult_UsesOpaValueEquality()
    {
        var testCase = Case() with { WantResult = [Row("x", """{"a": 1.0, "b": [true]}""")] };

        ResultComparer.Compare(testCase, Rows(("x", """{"b": [true], "a": 1}"""))).Passed.Should().BeTrue();
        ResultComparer.Compare(testCase, Rows(("x", """{"b": [true], "a": "1"}"""))).Failure.Should().Contain("exp:").And.Contain("got:");
    }

    [TestMethod]
    public void WantResult_IgnoreGeneratedVars_DropsLocalqBindings()
    {
        var testCase = Case() with { WantResult = [Row("x", "1")] };
        var actual = ConformanceActual.Result([new Dictionary<string, RegoValue> { ["x"] = RegoJson.Parse("1"), ["__localq0__"] = RegoJson.Parse("2") }]);

        ResultComparer.Compare(testCase, actual).Passed.Should().BeFalse();
        ResultComparer.Compare(testCase with { IgnoreGeneratedVars = true }, actual).Passed.Should().BeTrue();
    }

    [TestMethod]
    public void WantResult_ComparesANonStringObjectKeyAsItsJsonText()
    {
        // Upstream ast.JSON json.Marshal-s a non-string key: 1 -> "1", {"3": 4} -> "{\"3\":4}", ["a", 0] -> "[\"a\",0]".
        var testCase = Case() with { WantResult = [Row("x", """{"1": 2, "{\"3\":4}": 5, "[\"a\",0]": 6}""")] };
        var actual = RegoObject.Empty
            .SetItem(RegoJson.Parse("1"), RegoJson.Parse("2"))
            .SetItem(RegoJson.Parse("""{"3": 4}"""), RegoJson.Parse("5"))
            .SetItem(RegoJson.Parse("""["a", 0]"""), RegoJson.Parse("6"));

        var result = ResultComparer.Compare(testCase, ConformanceActual.Result([new Dictionary<string, RegoValue> { ["x"] = actual }]));

        result.Passed.Should().BeTrue(result.Failure);
    }

    [TestMethod]
    public void WantResult_ComparesASetBindingAsItsSortedArray()
    {
        // Upstream compares ast.JSON(value): a set becomes the array of its sorted elements, also inside containers.
        var testCase = Case() with { WantResult = [Row("x", """["a", "b"]"""), Row("y", """{"k": ["c"]}""")] };
        var actual = ConformanceActual.Result(
        [
            new Dictionary<string, RegoValue> { ["x"] = new RegoSet([new RegoString("b"), new RegoString("a")]) },
            new Dictionary<string, RegoValue> { ["y"] = RegoObject.FromStringKeys([KeyValuePair.Create<string, RegoValue>("k", new RegoSet([new RegoString("c")]))]) },
        ]);

        ResultComparer.Compare(testCase, actual).Passed.Should().BeTrue();
        ResultComparer.Compare(Case() with { WantResult = [Row("x", """["b", "a"]""")] }, ConformanceActual.Result(
            [new Dictionary<string, RegoValue> { ["x"] = new RegoSet([new RegoString("b"), new RegoString("a")]) }])).Passed.Should().BeFalse();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WantError_IsSubstring_WhetherOrNotStrictError(bool strictError)
    {
        var testCase = Case() with { WantError = "var x is unsafe", StrictError = strictError };

        var result = ResultComparer.Compare(testCase, ConformanceActual.Error("rego_unsafe_var_error", UnsafeVarMessage));
        var mismatch = ResultComparer.Compare(testCase with { WantError = "var y is unsafe" }, ConformanceActual.Error("rego_unsafe_var_error", UnsafeVarMessage));

        result.Passed.Should().BeTrue();
        result.ErrorTextMatched.Should().BeTrue();
        mismatch.Passed.Should().BeFalse();
        mismatch.ErrorTextMatched.Should().BeFalse();
    }

    [TestMethod]
    public void WantErrorCode_Mismatch_Fails()
    {
        var testCase = Case() with { WantErrorCode = "rego_type_error" };

        var result = ResultComparer.Compare(testCase, ConformanceActual.Error("rego_compile_error", "boom"));

        result.Passed.Should().BeFalse();
        result.Failure.Should().Contain("rego_type_error").And.Contain("rego_compile_error");
        result.ErrorTextMatched.Should().BeNull();
        ResultComparer.Compare(testCase, ConformanceActual.Error("rego_type_error", "boom")).Passed.Should().BeTrue();
    }

    [TestMethod]
    public void ExpectedError_ButSuccess_Fails_AndUnexpectedError_Fails()
    {
        var wantsError = Case() with { WantErrorCode = "eval_type_error", WantError = "boom" };
        var wantsResult = Case() with { WantResult = [] };

        ResultComparer.Compare(wantsError, Rows()).Passed.Should().BeFalse();
        ResultComparer.Compare(wantsError, Rows()).ErrorTextMatched.Should().BeFalse();
        ResultComparer.Compare(wantsResult, ConformanceActual.Error("eval_type_error", "boom")).Failure.Should().StartWith("unexpected error");
        ResultComparer.Compare(Case(), Rows()).Failure.Should().StartWith("expected one of");
    }

    private static ConformanceCase Case() => new() { File = "f.yaml", Index = 0, Id = "f.yaml#n", Note = "n", Query = "q" };

    private static RegoObject Row(string name, string json) =>
        RegoObject.FromStringKeys([KeyValuePair.Create(name, RegoJson.Parse(json))]);

    private static ConformanceActual Rows(params (string Name, string Json)[] rows) =>
        ConformanceActual.Result(rows.Select(r => (IReadOnlyDictionary<string, RegoValue>)new Dictionary<string, RegoValue> { [r.Name] = RegoJson.Parse(r.Json) }));
}
