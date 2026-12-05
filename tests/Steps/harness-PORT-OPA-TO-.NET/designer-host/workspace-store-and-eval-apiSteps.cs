// -----------------------------------------------------------------------
// <copyright file="workspace-store-and-eval-apiSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.designer_host;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Designer;
using OpaNet.Rego.Designer.Eval;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using Reqnroll;
using DesignerProgram = OpaNet.Rego.Designer.Program;

/// <summary>
/// Step definitions for <c>workspace-store-and-eval-api.feature</c> (Stage 7.2). With <c>OPANET_DESIGNER_HOST_URL</c>
/// unset (the gate) every scenario runs the real host pipeline on an in-process <see cref="WebApplicationFactory{T}"/>
/// (TestServer, no socket); workspaces live in a per-test <see cref="TempDirFixture"/> root (<c>@local-fs</c>) or in the
/// default <see cref="InMemoryWorkspaceStore"/>. When the variable is set, <c>@HostContract</c> scenarios go over real
/// HTTP to that host and each workspace is a fresh directory under <c>OPANET_E2E_FS_ROOT</c> (the host's fixed
/// <c>Workspace:Root</c>, e2e-scenarios.md section 0.1 per-test workspace mapping). The timeout scenario injects a
/// <see cref="FakeTimeProvider"/> and a blocking builtin, so it always runs in-process.
/// </summary>
[Binding]
public sealed class WorkspaceStoreAndEvalApiSteps
{
    /// <summary>The compose path's connection env-var (e2e-scenarios.md section 0.1).</summary>
    public const string HostUrlVariable = "OPANET_DESIGNER_HOST_URL";

    /// <summary>The compose path's shared workspace root as the tests container sees it.</summary>
    public const string FsRootVariable = "OPANET_E2E_FS_ROOT";

    private const string HostContractTag = "HostContract";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ScenarioContext scenario;
    private readonly IReqnrollOutputHelper output;
    private readonly Dictionary<string, string> etags = new(StringComparer.Ordinal);
    private readonly List<HttpResponseMessage> responses = [];
    private readonly string suffix = Guid.NewGuid().ToString("N");

    private EvalHostFactory? factory;
    private HttpClient? http;
    private bool remote;
    private TempDirFixture? fsRoot;
    private string? workspaceId;
    private string? diskPath;
    private FakeTimeProvider? time;
    private SemaphoreSlim? entered;
    private Task<HttpResponseMessage>? pending;
    private HttpResponseMessage? last;
    private string? lastBody;

    public WorkspaceStoreAndEvalApiSteps(ScenarioContext scenario, IReqnrollOutputHelper output)
    {
        this.scenario = scenario;
        this.output = output;
    }

    private HttpClient Http => this.http ?? throw new InvalidOperationException("No designer host was started.");

    private string WorkspaceId => this.workspaceId ?? throw new InvalidOperationException("No host workspace was created.");

    private string DiskPath => this.diskPath ?? throw new InvalidOperationException("The host workspace has no directory on disk.");

    private JsonElement Body
    {
        get
        {
            this.lastBody.Should().NotBeNull("a response must have been read");
            return JsonDocument.Parse(this.lastBody!).RootElement.Clone();
        }
    }

    // ---------------- host provisioning ----------------
    [Given(@"^the designer host started by DesignerHostFactory with an in-memory workspace store$")]
    public void GivenHostWithInMemoryStore()
    {
        if (this.TryUseRemoteHost())
        {
            return;
        }

        this.StartFactory(new EvalHostFactory());
        this.factory!.Services.GetRequiredService<IWorkspaceStore>().Should().BeOfType<InMemoryWorkspaceStore>(
            "with Workspace:Root unset the default configuration keeps workspaces in memory");
    }

    [Given(@"^the designer host started by DesignerHostFactory with default configuration$")]
    public void GivenHostWithDefaultConfiguration()
    {
        if (!this.TryUseRemoteHost())
        {
            this.StartFactory(new EvalHostFactory());
        }
    }

    [Given(@"^the designer host started by DesignerHostFactory with Workspace:Root on a TempDirFixture$")]
    public void GivenHostWithFileSystemRoot()
    {
        if (this.TryUseRemoteHost())
        {
            return;
        }

        this.fsRoot = new TempDirFixture();
        this.StartFactory(new EvalHostFactory(settings: new Dictionary<string, string?>
        {
            [FileSystemWorkspaceStore.RootConfigurationKey] = this.fsRoot.Path,
        }));
        var store = this.factory!.Services.GetRequiredService<IWorkspaceStore>();
        store.Should().BeOfType<FileSystemWorkspaceStore>("Workspace:Root selects the file-system store");
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(((FileSystemWorkspaceStore)store).Root))
            .Should().Be(Path.TrimEndingDirectorySeparator(Path.GetFullPath(this.fsRoot.Path)));
    }

    [Given(@"^the designer host started by DesignerHostFactory with a FakeTimeProvider and the test-only blocking builtin ""([^""]+)"" registered via ConfigureTestServices$")]
    public void GivenHostWithFakeClockAndBlockingBuiltin(string builtin)
    {
        builtin.Should().Be(BlockingBuiltin.BuiltinName);
        this.time = new FakeTimeProvider();
        this.entered = new SemaphoreSlim(0);
        var capabilities = WithBuiltin(Capabilities.Opa_1_23_0, BlockingBuiltin.BuiltinName);
        var gate = this.entered;
        var clock = this.time;
        this.StartFactory(new EvalHostFactory(configureTestServices: services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton(new EvalEngineCustomization(b =>
                b.WithCapabilities(capabilities).ConfigureBuiltins(r => r.Add(new BlockingBuiltin(gate)))));
        }));
    }

    // ---------------- workspaces ----------------
    [Given(@"^an empty host workspace on disk$")]
    public async Task GivenEmptyDiskWorkspace()
    {
        await this.CreateWorkspaceAsync();
        Directory.Exists(this.DiskPath).Should().BeTrue();
        Directory.EnumerateFileSystemEntries(this.DiskPath).Should().BeEmpty();
    }

    [Given(@"^a host workspace whose saved ""([^""]+)"" is:$")]
    public async Task GivenSavedWorkspaceFile(string path, string content)
    {
        await this.CreateWorkspaceAsync();
        using var saved = await this.Http.PutAsync(this.FileUrl(path), Text(Normalize(content)));
        saved.StatusCode.Should().Be(HttpStatusCode.Created, "saving {0} into the new workspace: {1}", path, await saved.Content.ReadAsStringAsync());
    }

    // ---------------- eval ----------------
    [When(@"^POST ""([^""]+)"" runs ""([^""]+)"" over that workspace with trace ""([^""]+)"", input (\{.*\}) and the unsaved module ""([^""]+)"":$")]
    public async Task WhenEvalOverWorkspace(string url, string query, string trace, string input, string module, string text)
    {
        var request = new JsonObject
        {
            ["workspaceId"] = this.WorkspaceId,
            ["query"] = query,
            ["modules"] = Modules(module, text),
            ["input"] = JsonNode.Parse(input),
            ["trace"] = trace,
            ["timeoutMs"] = 5000,
        };
        await this.SendAsync(this.Http.PostAsJsonAsync(url.TrimStart('/'), request));
    }

    [When(@"^POST ""([^""]+)"" runs ""([^""]+)"" with the module ""([^""]+)"":$")]
    public async Task WhenEval(string url, string query, string module, string text)
    {
        var request = new JsonObject { ["query"] = query, ["modules"] = Modules(module, text) };
        await this.SendAsync(this.Http.PostAsJsonAsync(url.TrimStart('/'), request));
    }

    [When(@"^POST ""([^""]+)"" runs ""([^""]+)"" with timeoutMs (\d+) and the module ""([^""]+)"":$")]
    public void WhenEvalPending(string url, string query, int timeoutMs, string module, string text)
    {
        var request = new JsonObject { ["query"] = query, ["modules"] = Modules(module, text), ["timeoutMs"] = timeoutMs };
        this.pending = this.Http.PostAsJsonAsync(url.TrimStart('/'), request);
    }

    [When(@"^the blocking builtin has been entered$")]
    public async Task WhenBuiltinEntered()
    {
        var reached = await this.entered!.WaitAsync(Timeout);
        reached.Should().BeTrue("the evaluation must reach test.block() before the fake clock moves");
    }

    [When(@"^the FakeTimeProvider is advanced by (\d+) ms$")]
    public void WhenAdvance(int milliseconds) =>
        (this.time ?? throw new InvalidOperationException("No FakeTimeProvider was registered.")).Advance(TimeSpan.FromMilliseconds(milliseconds));

    [Then(@"^the eval request is still pending$")]
    public async Task ThenStillPending()
    {
        var pendingRequest = this.pending ?? throw new InvalidOperationException("No eval request is in flight.");

        // Give a premature cancellation a real chance to surface before asserting it did not happen.
        var first = await Task.WhenAny(pendingRequest, Task.Delay(TimeSpan.FromMilliseconds(250)));
        first.Should().NotBeSameAs(pendingRequest, "the request must not complete before the full 100 ms timeout elapses on the fake clock");
    }

    [Then(@"^the API response status is (\d+)$")]
    public async Task ThenStatus(int status)
    {
        if (this.last is null && this.pending is not null)
        {
            await this.SendAsync(this.pending.WaitAsync(Timeout));
        }

        var response = this.last ?? throw new InvalidOperationException("No request was sent.");
        ((int)response.StatusCode).Should().Be(status, "body {0}", this.lastBody);
    }

    [Then(@"^results\[0\] is true$")]
    public void ThenFirstResultTrue()
    {
        var results = this.Body.GetProperty("results");
        results.GetArrayLength().Should().BeGreaterThan(0, "body {0}", this.lastBody);
        results[0].ValueKind.Should().Be(JsonValueKind.True, "the unsaved buffer must win over the saved allow := false: {0}", this.lastBody);
    }

    [Then(@"^the trace is non-empty$")]
    public void ThenTraceNonEmpty()
    {
        var trace = this.Body.GetProperty("trace");
        trace.ValueKind.Should().Be(JsonValueKind.Array, "body {0}", this.lastBody);
        trace.GetArrayLength().Should().BeGreaterThan(0, "trace \"full\" must record events");
    }

    [Then(@"^the eval body carries metrics and durationMs$")]
    public void ThenMetricsAndDuration()
    {
        var body = this.Body;
        body.GetProperty("metrics").ValueKind.Should().Be(JsonValueKind.Object, "body {0}", this.lastBody);
        body.TryGetProperty("durationMs", out var duration).Should().BeTrue("body {0}", this.lastBody);
        duration.ValueKind.Should().Be(JsonValueKind.Number);
        duration.GetDouble().Should().BeGreaterThanOrEqualTo(0);
    }

    [Then(@"^every error has code ""([^""]+)"" and the first error is located in ""([^""]+)""$")]
    public void ThenErrors(string code, string file)
    {
        var errors = this.Body.GetProperty("errors").EnumerateArray().ToList();
        errors.Should().NotBeEmpty("body {0}", this.lastBody);
        errors.Should().OnlyContain(e => e.GetProperty("code").GetString() == code, "body {0}", this.lastBody);
        errors[0].GetProperty("location").GetProperty("file").GetString().Should().Be(file);
    }

    [Then(@"^the API body has code ""([^""]+)""$")]
    public void ThenCode(string code) =>
        this.Body.GetProperty("code").GetString().Should().Be(code, "body {0}", this.lastBody);

    // ---------------- workspace files ----------------
    [When(@"^""([^""]+)"" is PUT with the content ""(.*)"" and no If-Match$")]
    public Task WhenPut(string path, string content) => this.PutAsync(path, content, ifMatch: null);

    [When(@"^""([^""]+)"" is PUT with the content ""(.*)"" and If-Match (E\d+)$")]
    public Task WhenPutIfMatch(string path, string content, string etagName) => this.PutAsync(path, content, this.etags[etagName]);

    [Then(@"^that PUT returns (\d+) with etag (E\d+)$")]
    public void ThenPutEtag(int status, string etagName) => this.RecordEtag(status, etagName);

    [Then(@"^that PUT returns (\d+) with etag (E\d+) different from (E\d+)$")]
    public void ThenPutNewEtag(int status, string etagName, string previous)
    {
        this.RecordEtag(status, etagName);
        this.etags[etagName].Should().NotBe(this.etags[previous]);
    }

    [Then(@"^that PUT returns (\d+) with code ""([^""]+)""$")]
    public async Task ThenPutCode(int status, string code)
    {
        await this.ThenStatus(status);
        this.ThenCode(code);
    }

    [Then(@"^""([^""]+)"" on disk holds ""(.*)""$")]
    public void ThenOnDisk(string path, string content) =>
        File.ReadAllText(Path.Combine(this.DiskPath, path)).Should().Be(Unescape(content));

    [Then(@"^the workspace file list is exactly ""([^""]+)"" with etag (E\d+)$")]
    public async Task ThenFileList(string path, string etagName)
    {
        using var response = await this.Http.GetAsync(this.FilesUrl());
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, "body {0}", text);
        var files = JsonDocument.Parse(text).RootElement.EnumerateArray()
            .Select(f => (f.GetProperty("path").GetString(), f.GetProperty("etag").GetString()))
            .ToList();
        files.Should().Equal([(path, this.etags[etagName])], "file list {0}", text);
    }

    [Then(@"^after the host workspace is disposed its directory no longer exists$")]
    public void ThenDisposedWorkspaceGone()
    {
        var directory = this.DiskPath;
        this.DisposeWorkspace();
        Directory.Exists(directory).Should().BeFalse();
    }

    [When(@"^""([^""]+)"" is PUT raw into the workspace$")]
    public Task WhenPutRaw(string rawPath)
    {
        // The raw path keeps its percent-encoding (for example ..%2F), so routing sees one segment.
        var url = $"api/v1/workspaces/{this.WorkspaceId}/files/{rawPath.Replace("{g}", this.suffix, StringComparison.Ordinal)}";
        return this.SendAsync(this.Http.PutAsync(url, Text("package escape\n")));
    }

    [Then(@"^""([^""]+)"" does not exist next to or above the workspace directory$")]
    public void ThenEscapeTargetMissing(string template)
    {
        var name = template.Replace("{g}", this.suffix, StringComparison.Ordinal);
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(this.DiskPath))!;
        File.Exists(Path.Combine(parent, name)).Should().BeFalse("the escape target <parent of DiskPath>/{0} must not be created", name);
        var grandParent = Path.GetDirectoryName(parent);
        if (grandParent is not null)
        {
            File.Exists(Path.Combine(grandParent, name)).Should().BeFalse("nothing may be written above the workspace root");
        }

        if (this.fsRoot is not null)
        {
            Directory.EnumerateFiles(this.fsRoot.Path, name, SearchOption.AllDirectories).Should().BeEmpty();
        }
    }

    [Then(@"^the workspace directory is still empty$")]
    public void ThenWorkspaceEmpty() =>
        Directory.EnumerateFileSystemEntries(this.DiskPath).Should().BeEmpty();

    // ---------------- teardown ----------------
    [AfterScenario]
    public async Task TearDownAsync()
    {
        if (this.pending is not null)
        {
            // Release a still-blocked builtin before the host shuts down.
            this.time?.Advance(TimeSpan.FromMinutes(1));
            try
            {
                (await this.pending.WaitAsync(Timeout)).Dispose();
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
            {
                this.output.WriteLine($"Pending eval request ended with {ex.GetType().Name} during teardown.");
            }
        }

        foreach (var response in this.responses)
        {
            response.Dispose();
        }

        this.http?.Dispose();
        if (this.factory is not null)
        {
            await this.factory.DisposeAsync();
        }

        this.DisposeWorkspace();
        this.fsRoot?.Dispose();
        this.entered?.Dispose();
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";

    private static string Unescape(string text) => text.Replace("\\n", "\n", StringComparison.Ordinal);

    private static StringContent Text(string content) => new(content, Encoding.UTF8, "text/plain");

    private static JsonArray Modules(string path, string text) =>
        [new JsonObject { ["path"] = path, ["text"] = Normalize(text) }];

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

    private bool TryUseRemoteHost()
    {
        var url = Environment.GetEnvironmentVariable(HostUrlVariable);
        if (string.IsNullOrWhiteSpace(url) || !this.scenario.ScenarioInfo.CombinedTags.Contains(HostContractTag))
        {
            return false;
        }

        this.remote = true;
        this.http = new HttpClient { BaseAddress = new Uri(url.TrimEnd('/') + "/"), Timeout = Timeout };
        this.output.WriteLine($"Host contract against {HostUrlVariable}={this.http.BaseAddress}");
        return true;
    }

    private void StartFactory(EvalHostFactory host)
    {
        this.factory = host;
        this.http = host.CreateClient();
    }

    private async Task CreateWorkspaceAsync()
    {
        if (this.remote)
        {
            // Compose: a fresh directory under the host's fixed Workspace:Root, shared through the workspaces volume.
            var root = Environment.GetEnvironmentVariable(FsRootVariable);
            if (string.IsNullOrWhiteSpace(root))
            {
                throw new InvalidOperationException($"{FsRootVariable} must be set when {HostUrlVariable} is set (e2e-scenarios.md section 0.1).");
            }

            this.workspaceId = Guid.NewGuid().ToString("N");
            this.diskPath = Directory.CreateDirectory(Path.Combine(root, this.workspaceId)).FullName;
            Path.GetDirectoryName(this.diskPath).Should().Be(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));

            // Pre-check (fails, never skips): the host sees this exact, empty directory.
            using var listed = await this.Http.GetAsync(this.FilesUrl());
            var text = await listed.Content.ReadAsStringAsync();
            listed.StatusCode.Should().Be(HttpStatusCode.OK, "the host must see {0}: {1}", this.diskPath, text);
            JsonDocument.Parse(text).RootElement.GetArrayLength().Should().Be(0);
            return;
        }

        this.workspaceId = "ws-" + Guid.NewGuid().ToString("N");
        if (this.fsRoot is not null)
        {
            this.diskPath = Directory.CreateDirectory(Path.Combine(this.fsRoot.Path, this.workspaceId)).FullName;
        }
    }

    private void DisposeWorkspace()
    {
        if (this.fsRoot is not null)
        {
            this.fsRoot.Dispose();
        }
        else if (this.remote && this.diskPath is not null && Directory.Exists(this.diskPath))
        {
            Directory.Delete(this.diskPath, recursive: true);
        }
    }

    private string FilesUrl() => $"api/v1/workspaces/{this.WorkspaceId}/files";

    private string FileUrl(string path) => $"{this.FilesUrl()}/{path}";

    private async Task PutAsync(string path, string content, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, this.FileUrl(path)) { Content = Text(Unescape(content)) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        await this.SendAsync(this.Http.SendAsync(request));
    }

    private void RecordEtag(int status, string etagName)
    {
        var response = this.last ?? throw new InvalidOperationException("No PUT was sent.");
        ((int)response.StatusCode).Should().Be(status, "body {0}", this.lastBody);
        var etag = response.Headers.ETag?.Tag;
        etag.Should().NotBeNullOrEmpty("a successful write carries a strong ETag");
        this.Body.GetProperty("etag").GetString().Should().Be(etag, "the body etag matches the ETag header");
        this.etags[etagName] = etag!;
    }

    private async Task SendAsync(Task<HttpResponseMessage> request)
    {
        this.last = await request;
        this.responses.Add(this.last);
        this.lastBody = await this.last.Content.ReadAsStringAsync();
    }

    /// <summary>
    /// The real designer host pipeline on <see cref="TestServer"/> (in-memory transport, no socket) with in-memory
    /// configuration overrides and <c>ConfigureTestServices</c> injections (<c>service:designer-host</c>).
    /// </summary>
    private sealed class EvalHostFactory : WebApplicationFactory<DesignerProgram>
    {
        private readonly Action<IServiceCollection>? configureTestServices;
        private readonly IReadOnlyDictionary<string, string?>? settings;

        public EvalHostFactory(Action<IServiceCollection>? configureTestServices = null, IReadOnlyDictionary<string, string?>? settings = null)
        {
            this.configureTestServices = configureTestServices;
            this.settings = settings;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            if (this.settings is not null)
            {
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(this.settings));
            }

            if (this.configureTestServices is not null)
            {
                builder.ConfigureTestServices(this.configureTestServices);
            }
        }
    }

    /// <summary>Test-only builtin <c>test.block()</c> that blocks until the evaluation is cancelled.</summary>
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
}
