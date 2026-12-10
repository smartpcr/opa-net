// -----------------------------------------------------------------------
// <copyright file="ApiSurfaceTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 3.1: <see cref="ApiSurface.Describe"/> over in-memory sample types (in-process). The text the conformance-api
/// preservation baseline is made of (architecture 9.5): visible signatures only, ordinal-sorted, <c>\n</c>-terminated.
/// </summary>
[TestClass]
public sealed class ApiSurfaceTests
{
    private const string Owner = "OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Sample";

    [TestMethod]
    public void Describe_ListsEveryVisibleSignature_Sorted_AndNothingElse()
    {
        var text = ApiSurface.Describe([typeof(Sample)]);

        text.Should().Be(string.Concat(new[]
        {
            $"{Owner}+Inner: constructor public Inner()",
            $"{Owner}+Inner: type public sealed class",
            $"{Owner}: constructor protected Sample(System.Int32 seed)",
            $"{Owner}: constructor public Sample()",
            $"{Owner}: event public System.EventHandler Changed",
            $"{Owner}: field public const System.String Name = \"sample\"",
            $"{Owner}: field public static readonly System.Int32[] Seeds",
            $"{Owner}: method protected virtual System.Void OnChanged()",
            $"{Owner}: method public System.Boolean TryGet(System.String key, out System.Int32 value, System.Int32 fallback = 7)",
            $"{Owner}: method public T First<T>(params T[] items)",
            $"{Owner}: method public override System.String ToString()",
            $"{Owner}: property public System.Collections.Generic.IReadOnlyList<System.String> Tags {{ get; init; }}",
            $"{Owner}: property public System.Int32? Count {{ get; protected set; }}",
            $"{Owner}: type public class : System.IDisposable",
            $"{Owner}: method public System.Void Dispose()",
        }.Order(StringComparer.Ordinal).Select(l => l + "\n")));
    }

    [TestMethod]
    public void Describe_IsIndependentOfInputOrder_AndOfDuplicates()
    {
        var once = ApiSurface.Describe([typeof(Sample), typeof(Kind)]);

        ApiSurface.Describe([typeof(Kind), typeof(Sample), typeof(Kind)]).Should().Be(once);
    }

    [TestMethod]
    public void Describe_Enum_ListsItsValues_WithoutRuntimeInterfaces()
    {
        ApiSurface.Describe([typeof(Kind)]).Should().Be(
            "OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Kind: field public const OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Kind A = 0\n" +
            "OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Kind: field public const OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Kind B = 2\n" +
            "OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Kind: type public enum System.Int32\n");
    }

    [TestMethod]
    public void Describe_Record_IsLabelledARecord()
    {
        ApiSurface.Describe([typeof(Point)]).Should().Contain(
            "OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Point: type public sealed record class : System.IEquatable<OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Point>\n");
    }

    [TestMethod]
    public void Describe_RenamedParameter_ChangesOnlyThatSignatureLine()
    {
        var before = ApiSurface.Describe([typeof(BeforeRename)]).Split('\n');
        var after = ApiSurface.Describe([typeof(AfterRename)]).Replace(nameof(AfterRename), nameof(BeforeRename), StringComparison.Ordinal).Split('\n');

        before.Except(after).Should().ContainSingle().Which.Should().EndWith("TryGet(System.String key)");
        after.Except(before).Should().ContainSingle().Which.Should().EndWith("TryGet(System.String name)");
    }

    [TestMethod]
    public void Describe_AddedMethodConstraint_ChangesThatSignatureLine()
    {
        var before = ApiSurface.Describe([typeof(Unconstrained)]).Split('\n');
        var after = ApiSurface.Describe([typeof(Constrained)]).Replace(nameof(Constrained), nameof(Unconstrained), StringComparison.Ordinal).Split('\n');

        before.Except(after).Should().ContainSingle().Which.Should().EndWith("method public T Invoke<T>()");
        after.Except(before).Should().ContainSingle().Which.Should().EndWith("method public T Invoke<T>() where T : class");
    }

    [TestMethod]
    public void Describe_GenericTypesAndMethods_CarryVarianceAndEveryConstraintKind()
    {
        const string Ns = "OpaNet.Acceptance.UnitTest.ApiSurfaceTests";

        var text = ApiSurface.Describe([typeof(IVariant<,>), typeof(Bounded<>)]);

        text.Should().Contain($"{Ns}+IVariant<TIn, TOut>: type public interface<in TIn, out TOut> where TOut : class\n");
        text.Should().Contain($"{Ns}+Bounded<T>: type public sealed class<T> where T : struct, System.IComparable<T>\n");
        text.Should().Contain(
            $"{Ns}+Bounded<T>: method public static System.Void Make<TU, TD, TR>() where TU : unmanaged where TD : System.IDisposable, new() where TR : allows ref struct\n");
    }

    [TestMethod]
    public void Describe_ControlCharactersInLiterals_AreEscaped_SoEachMemberStaysOnOneLine()
    {
        const string Ns = "OpaNet.Acceptance.UnitTest.ApiSurfaceTests+Literals";

        ApiSurface.Describe([typeof(Literals)]).Should().Be(string.Concat(new[]
        {
            $"{Ns}: field public const System.Char Tab = '\\t'",
            $"{Ns}: field public const System.Char Quote = '\\''",
            $"{Ns}: field public const System.String Multi = \"a\\nb\\r\\u0001\\\"\\\\\"",
            $"{Ns}: method public static System.Void Take(System.String text = \"x\\ry\")",
            $"{Ns}: type public static class",
        }.Order(StringComparer.Ordinal).Select(l => l + "\n")));
    }

    public static class Literals
    {
        public const string Multi = "a\nb\r\u0001\"\\";

        public const char Tab = '\t';

        public const char Quote = '\'';

        public static void Take(string text = "x\ry") => _ = text;
    }

    public interface IVariant<in TIn, out TOut>
        where TOut : class
    {
        TOut Map(TIn value);
    }

    public enum Kind
    {
        A = 0,
        B = 2,
    }

    public sealed record Point(int X, int Y);

    public class Sample : IDisposable
    {
        public const string Name = "sample";

        public static readonly int[] Seeds = [1, 2];

        internal int internalField;

        private int privateField;

        public Sample()
        {
        }

        protected Sample(int seed) => this.privateField = seed;

        internal Sample(string unused) => this.internalField = unused.Length;

        public event EventHandler? Changed;

        public IReadOnlyList<string> Tags { get; init; } = [];

        public int? Count { get; protected set; }

        internal int Hidden { get; set; }

        public bool TryGet(string key, out int value, int fallback = 7)
        {
            value = fallback + key.Length + this.internalField;
            return true;
        }

        public T First<T>(params T[] items) => items[0];

        public void Dispose() => this.Changed?.Invoke(this, EventArgs.Empty);

        public override string ToString() => Name;

        protected virtual void OnChanged()
        {
        }

        private void Private()
        {
        }

        public sealed class Inner
        {
        }

        private sealed class Hidden2
        {
        }
    }

    public class BeforeRename
    {
        public bool TryGet(string key) => key.Length > 0;
    }

    public class AfterRename
    {
        public bool TryGet(string name) => name.Length > 0;
    }

    public class Unconstrained
    {
        public T Invoke<T>() => default!;
    }

    public class Constrained
    {
        public T Invoke<T>()
            where T : class => default!;
    }

    public sealed class Bounded<T>
        where T : struct, IComparable<T>
    {
        public static void Make<TU, TD, TR>()
            where TU : unmanaged
            where TD : IDisposable, new()
            where TR : allows ref struct
        {
        }
    }
}
