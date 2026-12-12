// -----------------------------------------------------------------------
// <copyright file="EvalApiTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Designer;
using OpaNet.Rego.Designer.Eval;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures.Designer;

/// <summary>Stage 7.2 <c>POST /api/v1/eval</c> outcome mapping (tech-spec 7.1).</summary>
[TestClass]
public sealed class EvalApiTests
{
    private const string AuthzPolicy = "package authz\n\nallow if input.user.admin == true\n";

    [TestMethod]
    public async Task Eval_WithFullTrace_ReturnsResultsAndTrace()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = "data.authz.allow",
            modules = new[] { new { path = "authz.rego", text = AuthzPolicy } },
            input = new { user = new { admin = true } },
            trace = "full",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("results")[0].GetBoolean().Should().BeTrue();
        body.RootElement.GetProperty("trace").GetArrayLength().Should().BeGreaterThan(0);
        body.RootElement.GetProperty("metrics").ValueKind.Should().Be(JsonValueKind.Object);
        body.RootElement.TryGetProperty("durationMs", out _).Should().BeTrue();
    }

    [TestMethod]
    public async Task Eval_UsesWorkspaceFilesAndUnsavedOverlay()
    {
        var store = new InMemoryWorkspaceStore();
        await store.WriteAsync("w", "authz.rego", "package authz\n\nallow := false\n", null, CancellationToken.None);
        await store.WriteAsync("w", "data.rego", "package lib\n\nname := \"saved\"\n", null, CancellationToken.None);
        await using var factory = new DesignerHostFactory(configureTestServices: s => s.AddSingleton<IWorkspaceStore>(store));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            workspaceId = "w",
            query = "[data.authz.allow, data.lib.name]",
            modules = new[] { new { path = "authz.rego", text = "package authz\n\nallow := true\n" } },
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("results")[0].GetRawText().Should().Be("[true,\"saved\"]");
    }

    [TestMethod]
    public async Task Eval_UnknownWorkspace_Returns404WorkspaceNotFound()
    {
        var store = new InMemoryWorkspaceStore();
        store.AddWorkspace("w");
        await using var factory = new DesignerHostFactory(configureTestServices: s => s.AddSingleton<IWorkspaceStore>(store));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            workspaceId = "missing",
            query = "data.authz.allow",
            modules = new[] { new { path = "authz.rego", text = AuthzPolicy } },
        });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_workspace_not_found");

        // An existing workspace with no files is not an error.
        using var empty = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            workspaceId = "w",
            query = "data.authz.allow",
            modules = new[] { new { path = "authz.rego", text = AuthzPolicy } },
            input = new { user = new { admin = true } },
        });
        empty.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task FileSystemStore_ReadFilesAsync_ReadsOnlyMatchingFilesAndNullForMissingWorkspace()
    {
        var root = Path.Combine(Path.GetTempPath(), "opanet-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileSystemWorkspaceStore(root);
            await store.WriteAsync("w", "b/p.rego", "package p\n", null, CancellationToken.None);
            await store.WriteAsync("w", "a.REGO", "package a\n", null, CancellationToken.None);
            await store.WriteAsync("w", "data.json", "{}", null, CancellationToken.None);

            var files = await store.ReadFilesAsync("w", ".rego", CancellationToken.None);

            files!.Select(f => (f.Path, f.Content)).Should().Equal(("a.REGO", "package a\n"), ("b/p.rego", "package p\n"));
            (await store.ReadFilesAsync("missing", ".rego", CancellationToken.None)).Should().BeNull();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task Eval_ModuleWithSlot_Returns422UnsafeVar()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = "data.authz.allow",
            modules = new[] { new { path = "authz.rego", text = "package authz\n\nallow if input.user.role == __slot_3__\n" } },
        });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("errors").EnumerateArray()
            .Select(e => e.GetProperty("code").GetString())
            .Should().Contain("rego_unsafe_var_error");
    }

    [TestMethod]
    [DataRow("package p\n\nx := __slot_3__ if { __slot_3__ := 1 }\n", "x")]
    [DataRow("package p\n\nx contains __slot_1__ if { some __slot_1__ in [1, 2] }\n", "x")]
    public async Task Eval_BoundSlot_StillReturns422UnsafeVar(string policy, string rule)
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = $"data.p.{rule}",
            modules = new[] { new { path = "p.rego", text = policy } },
        });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var body = await ReadJsonAsync(response);
        var errors = body.RootElement.GetProperty("errors").EnumerateArray().ToList();
        errors.Should().NotBeEmpty().And.OnlyContain(e => e.GetProperty("code").GetString() == "rego_unsafe_var_error");
        errors[0].GetProperty("location").GetProperty("file").GetString().Should().Be("p.rego");
    }

    [TestMethod]
    public async Task Eval_SlotTextInStringOrComment_IsNotASlot()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = "data.p.x",
            modules = new[] { new { path = "p.rego", text = "package p\n\n# __slot_1__ is reserved\nx := \"__slot_2__\"\n" } },
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("results")[0].GetString().Should().Be("__slot_2__");
    }

    [TestMethod]
    public async Task Eval_DuplicateCanonicalModulePaths_Returns400()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = "data.p.x",
            modules = new[]
            {
                new { path = "p.rego", text = "package p\n\nx := 1\n" },
                new { path = "./p.rego", text = "package p\n\nx := 2\n" },
            },
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_invalid_request");
    }

    [TestMethod]
    public async Task Eval_NonCanonicalModulePath_OverlaysTheSavedFile()
    {
        var store = new InMemoryWorkspaceStore();
        await store.WriteAsync("w", "lib/p.rego", "package p\n\nx := 1\n", null, CancellationToken.None);
        await using var factory = new DesignerHostFactory(configureTestServices: s => s.AddSingleton<IWorkspaceStore>(store));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            workspaceId = "w",
            query = "data.p.x",
            modules = new[] { new { path = "./lib\\p.rego", text = "package p\n\nx := 2\n" } },
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("results")[0].GetInt32().Should().Be(2);
    }

    [TestMethod]
    [DataRow(70, HttpStatusCode.OK)]
    [DataRow(EvalRequest.MaxJsonDepth - 2, HttpStatusCode.OK)]
    [DataRow(EvalRequest.MaxJsonDepth + 10, HttpStatusCode.BadRequest)]
    public async Task Eval_NestedData_IsAcceptedUpToTheDepthLimit(int depth, HttpStatusCode expected)
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();
        var data = string.Concat(Enumerable.Repeat("{\"a\":", depth)) + "1" + new string('}', depth);

        using var response = await client.PostAsync(
            "/api/v1/eval",
            new StringContent($"{{\"query\":\"true\",\"data\":{data}}}", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(expected);
        using var body = await ReadJsonAsync(response);
        if (expected == HttpStatusCode.BadRequest)
        {
            body.RootElement.GetProperty("code").GetString().Should().Be("opanet_invalid_request");
        }
        else
        {
            body.RootElement.GetProperty("results")[0].GetBoolean().Should().BeTrue();
        }
    }

    [TestMethod]
    public async Task Eval_PolicyErrorAtEvalTime_Returns200WithError()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = "data.p.x",
            modules = new[] { new { path = "p.rego", text = "package p\n\nx := input.a\nx := input.b\n" } },
            input = new { a = 1, b = 2 },
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("results").GetArrayLength().Should().Be(0);
        body.RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("eval_conflict_error");
    }

    [TestMethod]
    public async Task Eval_BlockingBuiltin_TimesOutWhenFakeClockAdvances()
    {
        var time = new FakeTimeProvider();
        var entered = new SemaphoreSlim(0);
        var capabilities = WithBuiltin(Capabilities.Opa_1_23_0, BlockingBuiltin.BuiltinName);
        await using var factory = new DesignerHostFactory(configureTestServices: s =>
        {
            s.AddSingleton<TimeProvider>(time);
            s.AddSingleton(new EvalEngineCustomization(b =>
                b.WithCapabilities(capabilities).ConfigureBuiltins(r => r.Add(new BlockingBuiltin(entered)))));
        });
        using var client = factory.CreateClient();

        var pending = client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = "data.t.allow",
            modules = new[] { new { path = "t.rego", text = "package t\n\nallow if test.block()\n" } },
            timeoutMs = 100,
        });
        (await entered.WaitAsync(TimeSpan.FromSeconds(30))).Should().BeTrue("the builtin must be reached before the clock moves");
        time.Advance(TimeSpan.FromMilliseconds(99));
        pending.IsCompleted.Should().BeFalse();
        time.Advance(TimeSpan.FromMilliseconds(1));

        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(30));
        response.StatusCode.Should().Be(HttpStatusCode.RequestTimeout);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("eval_cancel_error");
    }

    [TestMethod]
    public async Task Eval_NetworkBuiltinsAreRemovedByTheDesignerProfile()
    {
        var builder = new OpaNet.Rego.RegoEngineBuilder().ConfigureBuiltins(r => r.Add(new NamedBuiltin("http.send")));
        EvalEndpoints.ApplyDesignerProfile(builder, new DesignerOptions());
        var allowed = new OpaNet.Rego.RegoEngineBuilder().ConfigureBuiltins(r => r.Add(new NamedBuiltin("http.send")));
        EvalEndpoints.ApplyDesignerProfile(allowed, new DesignerOptions { AllowNetworkBuiltins = true });

        var act = () => builder.AddModule("n.rego", "package n\n\nx := http.send({})\n").Build();
        var actAllowed = () => allowed.AddModule("n.rego", "package n\n\nx := http.send({})\n").Build();

        act.Should().Throw<OpaNet.Rego.RegoCompileException>();
        actAllowed.Should().NotThrow();
    }

    [TestMethod]
    [DataRow("{", "opanet_invalid_request")]
    [DataRow("{\"modules\":[]}", "opanet_invalid_request")]
    [DataRow("{\"query\":\"true\",\"trace\":\"loud\"}", "opanet_invalid_request")]
    [DataRow("{\"query\":\"true\",\"regoVersion\":3}", "opanet_invalid_rego_version")]
    [DataRow("{\"query\":\"x := input\",\"input\":\"\\ud800\"}", "opanet_invalid_request")]
    [DataRow("{\"query\":\"x := input\",\"input\":{\"\\udc00\":1}}", "opanet_invalid_request")]
    [DataRow("{\"query\":\"x := \\\"\\ud800\\\"\"}", "opanet_invalid_request")]
    [DataRow("{\"query\":\"true\",\"workspaceId\":\"\\ud800\"}", "opanet_invalid_request")]
    [DataRow("{\"query\":\"true\",\"modules\":[{\"path\":\"p.rego\",\"text\":\"\\ud800\"}]}", "opanet_invalid_request")]
    [DataRow("{\"query\":\"true\",\"data\":{\"a\":\"\\ud800\"}}", "opanet_invalid_request")]
    public async Task Eval_InvalidRequest_Returns400(string json, string code)
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsync("/api/v1/eval", new StringContent(json, Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be(code);
    }

    [TestMethod]
    public async Task Eval_BodyOverLimit_Returns413()
    {
        await using var factory = new DesignerHostFactory(settings: new Dictionary<string, string?> { ["Designer:MaxRequestBodyBytes"] = "64" });
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(
            "/api/v1/eval",
            new StringContent($"{{\"query\":\"true\",\"input\":\"{new string('x', 200)}\"}}", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        using var body = await ReadJsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_body_too_large");
    }

    internal static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static Capabilities WithBuiltin(Capabilities baseline, string name)
    {
        var json = JsonSerializer.Serialize(new
        {
            builtins = new[] { new { name, decl = new { type = "function", args = Array.Empty<object>(), result = new { type = "boolean" } } } },
            features = baseline.Features,
            future_keywords = baseline.FutureKeywords,
        });
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return Capabilities.Load(stream);
    }

    // Test-only builtin that blocks until the evaluation is cancelled.
    private sealed class BlockingBuiltin(SemaphoreSlim entered) : IBuiltinImplementation
    {
        public const string BuiltinName = "test.block";

        public string Name => BuiltinName;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args)
        {
            entered.Release();
            context.CancellationToken.WaitHandle.WaitOne();
            context.CancellationToken.ThrowIfCancellationRequested();
            return RegoBoolean.True;
        }
    }

    private sealed class NamedBuiltin(string name) : IBuiltinImplementation
    {
        public string Name => name;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args) => RegoBoolean.True;
    }
}
