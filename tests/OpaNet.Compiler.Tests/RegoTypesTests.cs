// -----------------------------------------------------------------------
// <copyright file="RegoTypesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Compiler.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;

/// <summary>
/// Stage 3.3: the <c>v1/types</c> operations. Expected values are what upstream's <c>types</c> package returns
/// (rendered with <c>types.Sprint</c>) at v1.23.0.
/// </summary>
[TestClass]
public sealed class RegoTypesTests
{
    private static readonly ObjectType User = RegoTypes.NewObject(
        [new StaticProperty("name", RegoTypes.S), new StaticProperty("age", RegoTypes.N)],
        null);

    [TestMethod]
    public void Or_BuildsSortedUnion_AndKeepsSupersets()
    {
        RegoTypes.Or(RegoTypes.S, RegoTypes.N)!.ToString().Should().Be("any<number, string>");
        RegoTypes.Or(RegoTypes.Or(RegoTypes.S, RegoTypes.N), RegoTypes.S)!.ToString().Should().Be("any<number, string>");
        RegoTypes.Or(RegoTypes.A, RegoTypes.S).Should().BeSameAs(RegoTypes.A);
        RegoTypes.Or(null, RegoTypes.B).Should().Be(RegoTypes.B);
        RegoTypes.Or(new FunctionType([RegoTypes.S], RegoTypes.N), RegoTypes.S).Should().BeNull();
    }

    [TestMethod]
    public void Or_OfFunctions_UnionsArgumentsAndResults()
    {
        var f = RegoTypes.Or(new FunctionType([RegoTypes.S], RegoTypes.N), new FunctionType([RegoTypes.B], RegoTypes.N));

        f!.ToString().Should().Be("(any<boolean, string>) => number");
        RegoTypes.Or(new FunctionType([RegoTypes.S], RegoTypes.N), new FunctionType([], RegoTypes.N)).Should().BeNull();
    }

    [TestMethod]
    public void Select_FollowsStaticDynamicAndUnionMembers()
    {
        RegoTypes.Select(User, new StringValue("name")).Should().Be(RegoTypes.S);
        RegoTypes.Select(User, new StringValue("missing")).Should().BeNull();

        var open = RegoTypes.NewObject(null, new DynamicProperty(RegoTypes.S, RegoTypes.N));
        RegoTypes.Select(open, new StringValue("x")).Should().Be(RegoTypes.N);
        RegoTypes.Select(open, new NumberValue("1")).Should().BeNull();

        var tuple = new ArrayType([RegoTypes.S], RegoTypes.N);
        RegoTypes.Select(tuple, new NumberValue("0")).Should().Be(RegoTypes.S);
        RegoTypes.Select(tuple, new NumberValue("5")).Should().Be(RegoTypes.N);
        RegoTypes.Select(new ArrayType([RegoTypes.S], null), new NumberValue("1")).Should().BeNull();

        RegoTypes.Select(RegoTypes.A, new StringValue("x")).Should().Be(RegoTypes.A);
        RegoTypes.Select(RegoTypes.NewAny(User, RegoTypes.S), new StringValue("age")).Should().Be(RegoTypes.N);
    }

    [TestMethod]
    public void KeysAndValues_FollowUpstream()
    {
        RegoTypes.Keys(User).Should().Be(RegoTypes.S);
        RegoTypes.Values(User)!.ToString().Should().Be("any<number, string>");
        RegoTypes.Keys(new ArrayType([], RegoTypes.S)).Should().Be(RegoTypes.N);
        RegoTypes.Values(new SetType(RegoTypes.B)).Should().Be(RegoTypes.B);
        RegoTypes.Keys(RegoTypes.S).Should().BeNull();
        RegoTypes.Values(RegoTypes.A).Should().Be(RegoTypes.A);
    }

    [TestMethod]
    public void Nil_DetectsUnknownMembers()
    {
        RegoTypes.Nil(null).Should().BeTrue();
        RegoTypes.Nil(new ArrayType([RegoTypes.S, null], null)).Should().BeTrue();
        RegoTypes.Nil(new SetType(null)).Should().BeTrue();
        RegoTypes.Nil(User).Should().BeFalse();
        new ArrayType([null], null).ToString().Should().Be("array<???>");
    }

    [TestMethod]
    public void Compare_OrdersByKindThenStructure()
    {
        var sorted = new List<RegoType> { RegoTypes.A, User, RegoTypes.S, RegoTypes.Nl, new SetType(RegoTypes.N), RegoTypes.B };
        sorted.Sort(RegoTypes.Compare);

        sorted.Select(t => t.ToString()).Should().Equal(
            "null", "boolean", "string", "object<age: number, name: string>", "set[number]", "any");
        RegoTypes.Contains(RegoTypes.NewAny(RegoTypes.S, RegoTypes.N), RegoTypes.N).Should().BeTrue();
        RegoTypes.Contains(RegoTypes.NewAny(RegoTypes.S, RegoTypes.N), RegoTypes.B).Should().BeFalse();
    }

    [TestMethod]
    public void TypeOf_TypesConstants()
    {
        var value = new ObjectValue([new ObjectItem(new Term(new StringValue("a")), new Term(new ArrayValue([new Term(new NumberValue("1"))])))]);

        RegoTypes.TypeOf(value)!.ToString().Should().Be("object<a: array<number>>");
    }

    [TestMethod]
    public void TypeOf_KeepsNonStringConstantKeys()
    {
        static ObjectItem Item(AstValue key, AstValue value) => new(new Term(key), new Term(value));
        var value = new ObjectValue([Item(new NumberValue("1"), new StringValue("a")), Item(new NumberValue("2"), new NumberValue("3"))]);

        var tpe = RegoTypes.TypeOf(value)!;

        tpe.ToString().Should().Be("object<1: string, 2: number>");
        RegoTypes.Select(tpe, new NumberValue("1")).Should().Be(RegoTypes.S);
        RegoTypes.Select(tpe, new NumberValue("2")).Should().Be(RegoTypes.N);
        RegoTypes.Select(tpe, new NumberValue("3")).Should().BeNull();
        RegoTypes.Select(tpe, new StringValue("1")).Should().BeNull();
        RegoTypes.Keys(tpe).Should().Be(RegoTypes.N);
    }

    [TestMethod]
    public void SetOfUnknownElement_RendersAsSet()
    {
        new SetType(null).ToString().Should().Be("set");
        new SetType(RegoTypes.S).ToString().Should().Be("set[string]");
    }

    [TestMethod]
    public void EquivalentNumericKeys_HashEqually()
    {
        var one = RegoTypes.NewObject([new StaticProperty(new NumberValue("1"), RegoTypes.S)], null);
        var oneDotZero = RegoTypes.NewObject([new StaticProperty(new NumberValue("1.0"), RegoTypes.S)], null);

        one.Should().Be(oneDotZero);
        new HashSet<RegoType> { one, oneDotZero }.Should().ContainSingle();
    }

    [TestMethod]
    [DataRow(80, "", false)]
    [DataRow(79, "\U0001F600", false)] // 80 code points, 81 UTF-16 units
    [DataRow(79, "e\u0301", true)] // 81 code points, 80 text elements
    public void TypeErrorWidth_CountsCodePoints(int prefix, string suffix, bool tooWide) =>
        TypeChecker.TooWideForTypeErr(new string('a', prefix) + suffix).Should().Be(tooWide);

    [TestMethod]
    [DataRow("\U0001F600", false)] // object<KEY: string> is 32 code points, 33 UTF-16 units
    [DataRow("e\u0301", true)] // 33 code points, 32 text elements
    public void ElidedTypeWidth_CountsCodePoints(string suffix, bool elided)
    {
        var tpe = RegoTypes.NewObject([new StaticProperty(new string('a', 15) + suffix, RegoTypes.S)], null);

        (TypeChecker.ElideType(tpe) != tpe.ToString()).Should().Be(elided);
    }
}
