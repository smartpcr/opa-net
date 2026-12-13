// -----------------------------------------------------------------------
// <copyright file="AuthzWorkload.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/test/authz/testing.go at v1.23.0 (commit 7c0ba9d).
// Copyright 2019 The OPA Authors. All rights reserved. Licensed under the Apache License, Version 2.0
// (testdata/opa-1.23.0/LICENSE; attribution in testdata/opa-1.23.0/NOTICE).

namespace OpaNet.Conformance;

using OpaNet.Rego.Runtime;

/// <summary>
/// The <c>authz</c> source of <see cref="ConformanceCorpus.Load(ConformanceSource)"/>: upstream's token-based REST
/// authorization workload (<c>v1/test/authz/testing.go</c>, PAR-ENG-05), whose generator is Go code rather than
/// testdata, ported to six <see cref="ConformanceCase"/>s. Each runs upstream's <c>policy.restauthz</c> module with
/// the query <c>data.policy.restauthz.allow = x</c> against a dataset of <see cref="NumTokens"/> tokens
/// (<c>GenerateDataset</c>) and one <c>GenerateInput</c> mode's input, and wants <c>x</c> to be the mode's verdict.
/// </summary>
internal static class AuthzWorkload
{
    /// <summary>The corpus-style file the cases belong to; its directory, <c>authz</c>, is their category.</summary>
    internal const string File = "authz/testing.go";

    /// <summary>The number of tokens of every dataset (<c>DataSetProfile.NumTokens</c>).</summary>
    internal const int NumTokens = 1000;

    /// <summary>Upstream's <c>Policy</c> constant, verbatim.</summary>
    internal const string Policy = """
        package policy.restauthz

        import data.restauthz.tokens

        default allow := false

        allow if {
        	token := tokens[input.token_id]
        	some authz in token.authz_profiles
        	regex.match(authz.path, input.path)
        	input.method in authz.methods
        }
        """;

    /// <summary>Upstream's <c>AllowQuery</c>, bound to <c>x</c> so the case wants one row.</summary>
    internal const string Query = "data.policy.restauthz.allow = x";

    private static readonly RegoArray Methods = new([new RegoString("POST"), new RegoString("GET")]);

    // One dataset per path count, shared by the cases that use it and built on first use.
    private static readonly Lazy<RegoObject> Paths10 = new(() => GenerateDataset(10));

    private static readonly Lazy<RegoObject> Paths100 = new(() => GenerateDataset(100));

    private static readonly Lazy<RegoObject> Paths1000 = new(() => GenerateDataset(1000));

    /// <summary>Upstream's <c>InputMode</c>.</summary>
    internal enum InputMode
    {
        /// <summary>An unknown token: forbidden.</summary>
        ForbidIdentity,

        /// <summary>A path no profile matches: forbidden.</summary>
        ForbidPath,

        /// <summary>A method no profile allows: forbidden.</summary>
        ForbidMethod,

        /// <summary>The last token, its last path and <c>GET</c>: allowed.</summary>
        Allow,
    }

    /// <summary>Builds the six cases; <see cref="ConformanceCorpus"/> calls this once per process.</summary>
    /// <returns><c>forbid-identity</c>, <c>forbid-path</c>, <c>forbid-method</c>, <c>allow-10-paths</c>,
    /// <c>allow-100-paths</c> and <c>allow-1000-paths</c>, in that order.</returns>
    internal static IReadOnlyList<ConformanceCase> LoadCases() =>
    [
        Case(0, "forbid-identity", InputMode.ForbidIdentity, 10, Paths10.Value),
        Case(1, "forbid-path", InputMode.ForbidPath, 10, Paths10.Value),
        Case(2, "forbid-method", InputMode.ForbidMethod, 10, Paths10.Value),
        Case(3, "allow-10-paths", InputMode.Allow, 10, Paths10.Value),
        Case(4, "allow-100-paths", InputMode.Allow, 100, Paths100.Value),
        Case(5, "allow-1000-paths", InputMode.Allow, 1000, Paths1000.Value),
    ];

    /// <summary>Upstream's <c>GenerateInput</c>: the input document of <paramref name="mode"/> and whether it is allowed.</summary>
    /// <param name="numPaths">The dataset's <c>NumPaths</c>.</param>
    /// <param name="mode">The input mode.</param>
    /// <returns>The input and the verdict upstream expects.</returns>
    internal static (RegoObject Input, bool Allow) GenerateInput(int numPaths, InputMode mode) => mode switch
    {
        InputMode.ForbidIdentity => (Input("deadbeef", RequestPath(numPaths - 1), "GET"), false),
        InputMode.ForbidPath => (Input(TokenId(NumTokens - 1), "/api/v1/resourcetype-deadbeef/deadbeefresourceid", "GET"), false),
        InputMode.ForbidMethod => (Input(TokenId(NumTokens - 1), RequestPath(numPaths - 1), "DEADBEEF"), false),
        _ => (Input(TokenId(NumTokens - 1), RequestPath(numPaths - 1), "GET"), true),
    };

    /// <summary>
    /// Upstream's <c>GenerateDataset</c>: <c>{"restauthz": {"tokens": {"token-&lt;i&gt;": {"id", "authz_profiles"}}}}</c>,
    /// where every token holds one profile per path <c>/api/v1/resourcetype-&lt;j&gt;/*</c> with methods <c>POST</c> and
    /// <c>GET</c>. Every token's profile list is equal, so the immutable list is built once and shared.
    /// </summary>
    /// <param name="numPaths">The <c>NumPaths</c> of the profile.</param>
    /// <returns>The data document.</returns>
    internal static RegoObject GenerateDataset(int numPaths)
    {
        var profiles = new RegoArray(Enumerable.Range(0, numPaths).Select(j => (RegoValue)RegoObject.FromStringKeys(
        [
            new("path", new RegoString($"/api/v1/resourcetype-{j}/*")),
            new("methods", Methods),
        ])));
        var tokens = RegoObject.FromStringKeys(Enumerable.Range(0, NumTokens).Select(i => new KeyValuePair<string, RegoValue>(
            TokenId(i),
            RegoObject.FromStringKeys([new("id", new RegoString(TokenId(i))), new("authz_profiles", profiles)]))));
        return RegoObject.FromStringKeys([new("restauthz", RegoObject.FromStringKeys([new("tokens", tokens)]))]);
    }

    private static ConformanceCase Case(int index, string id, InputMode mode, int numPaths, RegoObject data)
    {
        var (input, allow) = GenerateInput(numPaths, mode);
        return new ConformanceCase
        {
            File = File,
            Index = index,
            Id = id,
            Note = id,
            Query = Query,
            Modules = [Policy],
            Data = data,
            Input = input,
            WantResult = [RegoObject.FromStringKeys([new("x", RegoBoolean.Of(allow))])],
        };
    }

    private static RegoObject Input(string tokenId, string path, string method) => RegoObject.FromStringKeys(
    [
        new("token_id", new RegoString(tokenId)),
        new("path", new RegoString(path)),
        new("method", new RegoString(method)),
    ]);

    private static string TokenId(int suffix) => $"token-{suffix}";

    private static string RequestPath(int i) => $"/api/v1/resourcetype-{i}/somefakeresourceid000000111111";
}
