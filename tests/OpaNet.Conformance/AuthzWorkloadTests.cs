// -----------------------------------------------------------------------
// <copyright file="AuthzWorkloadTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>
/// <see cref="ConformanceCorpus.Load(ConformanceSource)"/> of <see cref="ConformanceSource.Authz"/>: the port of
/// upstream's <c>v1/test/authz/testing.go</c> workload carries its six cases, module, query, inputs and datasets
/// (D-49 (b1)).
/// </summary>
[TestClass]
public sealed class AuthzWorkloadTests
{
    // Upstream's Policy constant at v1.23.0, verbatim (tab-indented rule body).
    private const string UpstreamPolicy =
        "package policy.restauthz\n\n" +
        "import data.restauthz.tokens\n\n" +
        "default allow := false\n\n" +
        "allow if {\n" +
        "\ttoken := tokens[input.token_id]\n" +
        "\tsome authz in token.authz_profiles\n" +
        "\tregex.match(authz.path, input.path)\n" +
        "\tinput.method in authz.methods\n" +
        "}";

    [TestMethod]
    public void Load_Authz_ReturnsUpstreamsSixCasesOnce()
    {
        var cases = ConformanceCorpus.Load(ConformanceSource.Authz);

        cases.Select(c => c.Id).Should().Equal(
            "forbid-identity", "forbid-path", "forbid-method", "allow-10-paths", "allow-100-paths", "allow-1000-paths");
        cases.Select(c => c.Index).Should().Equal(0, 1, 2, 3, 4, 5);
        cases.Should().OnlyContain(c => c.File == "authz/testing.go" && c.Note == c.Id);
        cases.Should().OnlyContain(c => c.Query == "data.policy.restauthz.allow = x");
        cases.Should().OnlyContain(c => c.Modules.Count == 1 && c.Modules[0].ReplaceLineEndings("\n") == UpstreamPolicy);
        cases.Should().OnlyContain(c => c.WantErrorCode == null && c.WantError == null);
        ConformanceCorpus.Load(ConformanceSource.Authz).Should().BeSameAs(cases);
    }

    [TestMethod]
    [DataRow("forbid-identity", 10, false)]
    [DataRow("forbid-path", 10, false)]
    [DataRow("forbid-method", 10, false)]
    [DataRow("allow-10-paths", 10, true)]
    [DataRow("allow-100-paths", 100, true)]
    [DataRow("allow-1000-paths", 1000, true)]
    public void Load_Authz_DatasetHoldsAThousandTokensOfTheModesPaths(string id, int paths, bool allow)
    {
        var @case = ConformanceCorpus.Load(ConformanceSource.Authz).Single(c => c.Id == id);

        var tokens = @case.Data!.Get("restauthz").Should().BeOfType<RegoObject>().Subject
            .Get("tokens").Should().BeOfType<RegoObject>().Subject;
        tokens.Count.Should().Be(1000);
        var last = tokens.Get("token-999").Should().BeOfType<RegoObject>().Subject;
        last.Get("id").Should().Be(new RegoString("token-999"));
        var profiles = last.Get("authz_profiles").Should().BeOfType<RegoArray>().Subject;
        profiles.Count.Should().Be(paths);
        var lastProfile = profiles[paths - 1].Should().BeOfType<RegoObject>().Subject;
        lastProfile.Get("path").Should().Be(new RegoString($"/api/v1/resourcetype-{paths - 1}/*"));
        lastProfile.Get("methods").Should().Be(new RegoArray([new RegoString("POST"), new RegoString("GET")]));
        tokens.Get("token-0").Should().BeOfType<RegoObject>().Which.Get("authz_profiles").Should().Be(profiles);
        RegoValue want = @case.WantResult.Should().ContainSingle().Subject;
        want.Should().Be(RegoObject.FromStringKeys([new("x", RegoBoolean.Of(allow))]));
    }

    [TestMethod]
    [DataRow("forbid-identity", "deadbeef", "/api/v1/resourcetype-9/somefakeresourceid000000111111", "GET")]
    [DataRow("forbid-path", "token-999", "/api/v1/resourcetype-deadbeef/deadbeefresourceid", "GET")]
    [DataRow("forbid-method", "token-999", "/api/v1/resourcetype-9/somefakeresourceid000000111111", "DEADBEEF")]
    [DataRow("allow-10-paths", "token-999", "/api/v1/resourcetype-9/somefakeresourceid000000111111", "GET")]
    [DataRow("allow-100-paths", "token-999", "/api/v1/resourcetype-99/somefakeresourceid000000111111", "GET")]
    [DataRow("allow-1000-paths", "token-999", "/api/v1/resourcetype-999/somefakeresourceid000000111111", "GET")]
    public void Load_Authz_InputIsTheModesRequest(string id, string tokenId, string path, string method)
    {
        var @case = ConformanceCorpus.Load(ConformanceSource.Authz).Single(c => c.Id == id);

        @case.Input.Should().Be(RegoObject.FromStringKeys(
        [
            new("token_id", new RegoString(tokenId)),
            new("path", new RegoString(path)),
            new("method", new RegoString(method)),
        ]));
    }
}
