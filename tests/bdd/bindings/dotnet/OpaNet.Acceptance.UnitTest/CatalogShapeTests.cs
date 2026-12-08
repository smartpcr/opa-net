// -----------------------------------------------------------------------
// <copyright file="CatalogShapeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Tracing;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// Stage 1.5: the handler shape test (ID-7) against the embedded catalog copy, applied to the captures the real
/// <c>case.begin</c> and <c>case.end</c> handlers return.
/// </summary>
[TestClass]
public sealed class CatalogShapeTests
{
    [TestMethod]
    public void CaseBeginAndCaseEnd_ReturnTheirCatalogShapes()
    {
        var run = new AcceptanceRun(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "packages"));

        var begin = (OrderedMap)OpaNetActions.CaseBegin(Request("case.begin", run))!;
        var end = (OrderedMap)OpaNetActions.CaseEnd(Request("case.end", run))!;

        CatalogShape.AssertMatches("case.begin", begin);
        CatalogShape.AssertMatches("case.end", end);
    }

    [TestMethod]
    public void AMissingKey_AnUndeclaredKey_AndAWrongType_AreNamed()
    {
        var capture = new OrderedMap();
        capture.Set("disposed", "three");
        capture.Set("extra", 1L);

        var act = () => CatalogShape.AssertMatches("case.end", capture);

        act.Should().Throw<AssertFailedException>()
            .WithMessage("*missing key 'leaks'*")
            .WithMessage("*undeclared key 'extra'*")
            .WithMessage("*key 'disposed' is String, not integer*");
    }

    [TestMethod]
    public void AnArrayItemOfTheWrongType_IsNamedWithItsIndex()
    {
        var capture = new OrderedMap();
        capture.Set("disposed", 0L);
        capture.Set("leaks", new List<object?> { "workspace", 7L });

        CatalogShape.Check("case.end", capture).Should().Equal("key 'leaks[1]' is Int64, not string");
    }

    [TestMethod]
    public void AnUnknownAction_IsReported()
    {
        CatalogShape.Check("nosuch.action", new OrderedMap()).Should().Equal("'nosuch.action' is not in the catalog");
    }

    private static ActionRequest Request(string action, AcceptanceRun run) => new()
    {
        Step = new OrderedMap(),
        Action = action,
        Ref = new StepRef { Id = "beforeEach/0", Phase = "before-each", Suite = "shape", Case = "only", ExamplesRow = CaseKey.NoExamplesRow },
        State = run,
    };
}
