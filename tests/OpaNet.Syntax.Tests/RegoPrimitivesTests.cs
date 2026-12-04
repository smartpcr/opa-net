// -----------------------------------------------------------------------
// <copyright file="RegoPrimitivesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;

[TestClass]
public sealed class RegoPrimitivesTests
{
    [TestMethod]
    public void RegoVersion_HasV1AndV2Only()
    {
        Enum.GetValues<RegoVersion>().Select(v => (int)v).Should().Equal(1, 2);
    }

    [TestMethod]
    public void Diagnostic_ToString_MatchesOpaErrorFormat()
    {
        var withFile = Diagnostic.Error(DiagnosticCodes.ParseError, "unexpected eof token", new Location("p.rego", 3, 5, 20, "x"));
        var noFile = Diagnostic.Error(DiagnosticCodes.TypeError, "bad", new Location(string.Empty, 2, 7, 9, "y"));

        withFile.ToString().Should().Be("p.rego:3: rego_parse_error: unexpected eof token");
        noFile.ToString().Should().Be("2:7: rego_type_error: bad");
        withFile.Severity.Should().Be(DiagnosticSeverity.Error);
    }

    [TestMethod]
    public void RegoCompileException_CarriesErrorsAndFirstCode()
    {
        var errors = new[]
        {
            Diagnostic.Error(DiagnosticCodes.UnsafeVarError, "var x is unsafe", null),
            Diagnostic.Error(DiagnosticCodes.CompileError, "other", null),
        };

        var ex = new RegoCompileException(errors);

        ex.Should().BeAssignableTo<RegoException>();
        ex.Code.Should().Be("rego_unsafe_var_error");
        ex.Errors.Should().Equal(errors);
        ex.Message.Should().StartWith("2 errors occurred:");
        FluentActions.Invoking(() => new RegoCompileException([])).Should().Throw<ArgumentException>();
    }
}
