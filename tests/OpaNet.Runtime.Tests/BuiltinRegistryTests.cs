// -----------------------------------------------------------------------
// <copyright file="BuiltinRegistryTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;

/// <summary>Stage 4.1 builtin registry, context and evaluation contract.</summary>
[TestClass]
public sealed class BuiltinRegistryTests
{
    [TestMethod]
    public void ValidateAgainst_Opa1230_WithOnlyCount_ThrowsMissingBuiltins()
    {
        var registry = BuiltinRegistry.Create([new StubBuiltin("count")]);

        var act = () => registry.ValidateAgainst(Capabilities.Opa_1_23_0);

        var error = act.Should().Throw<RegoConfigurationException>().Which;
        error.Code.Should().Be("opanet_missing_builtins");
        error.MissingBuiltins.Should().HaveCount(206).And.Contain("crypto.sha256").And.NotContain("count");
        error.MissingBuiltins.Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [TestMethod]
    public void ValidateAgainst_ProfileCoveredByRegistry_DoesNotThrow()
    {
        var registry = BuiltinRegistry.Create([new StubBuiltin("count"), new StubBuiltin("not.in.opa")]);

        var act = () => registry.ValidateAgainst(Capabilities.CreateSupported(["count"]));

        act.Should().NotThrow();
    }

    [TestMethod]
    public void Builder_DuplicateName_Throws_AndRemove_DropsImplementation()
    {
        var builder = BuiltinRegistry.CreateBuilder();
        builder.Add(new StubBuiltin("count"));

        builder.Invoking(b => b.Add(new StubBuiltin("count"))).Should().Throw<ArgumentException>();

        builder.Remove("count").Remove("absent");
        builder.Build().Contains("count").Should().BeFalse();
    }

    [TestMethod]
    public void Names_IsImmutableSnapshot_CannotBeMutatedThroughCast()
    {
        var registry = BuiltinRegistry.Create([new StubBuiltin("count"), new StubBuiltin("abs")]);
        IReadOnlyList<string> names = registry.Names;

        (names is string[]).Should().BeFalse();
        (names is IList<string> list && !list.IsReadOnly).Should().BeFalse();
        registry.ToBuilder().Build().Names.Should().Equal("abs", "count");
    }

    [TestMethod]
    public void BuiltinContext_DefaultsNowToOneClockRead_AndExposesServices()
    {
        var instant = Instant.FromUtc(2026, 1, 2, 3, 4, 5);
        var clock = new FakeClock(instant);
        var services = new BuiltinServices(clock, new SeededRandom(7));

        var context = new BuiltinContext(services);
        clock.AdvanceSeconds(10);

        context.Now.Should().Be(instant);
        context.Clock.Should().BeSameAs(clock);
        context.Random.Should().BeSameAs(services.Random);
        context.HttpHandler.Should().BeNull();
        context.DnsResolver.Should().BeNull();
        context.QueryCache.Should().BeEmpty();
    }

    [TestMethod]
    public void SeededRandom_SameSeed_SameSequence()
    {
        var a = new SeededRandom(42);
        var b = new SeededRandom(42);

        Enumerable.Range(0, 8).Select(_ => a.NextInt32(1000))
            .Should().Equal(Enumerable.Range(0, 8).Select(_ => b.NextInt32(1000)));
    }

    [TestMethod]
    public void RegoEvalException_FormatsAsTopdownError()
    {
        var error = new RegoEvalException(
            "eval_conflict_error", "complete rules must not produce multiple outputs", new Location("x.rego", 3, 1, 20, "p"));

        error.Message.Should().Be("complete rules must not produce multiple outputs");
        error.ToString().Should().Be("x.rego:3: eval_conflict_error: complete rules must not produce multiple outputs");
        error.ToDiagnostic().Code.Should().Be("eval_conflict_error");
    }

    [TestMethod]
    public void ResultSet_Allowed_OnlyForSingleTrueExpression()
    {
        var location = new Location(string.Empty, 1, 1, 0, "x");
        Result Single(RegoValue value) =>
            new([new ExprValue(value, "x", location)], new Dictionary<string, RegoValue>());

        new ResultSet([Single(RegoBoolean.True)]).Allowed.Should().BeTrue();
        new ResultSet([Single(RegoBoolean.False)]).Allowed.Should().BeFalse();
        new ResultSet([Single(RegoBoolean.True), Single(RegoBoolean.True)]).Allowed.Should().BeFalse();
        ResultSet.Undefined.IsUndefined.Should().BeTrue();
        ResultSet.Undefined.Trace.Should().BeNull();
    }

    private sealed class StubBuiltin(string name) : IBuiltinImplementation
    {
        public string Name { get; } = name;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args) => null;
    }
}
