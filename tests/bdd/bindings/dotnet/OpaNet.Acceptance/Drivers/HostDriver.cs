// -----------------------------------------------------------------------
// <copyright file="HostDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// The driver behind <c>host.start</c>, <c>host.request</c>, <c>host.lsp</c> and <c>host.stop</c> (Stage 5.4,
/// <c>service:designer-host</c>). <c>mode: testServer</c> starts the designer host in memory through
/// <see cref="IProductHost.StartDesignerHost"/> (no socket); <c>mode: process</c> runs the published
/// <c>OpaNet.Designer.Host.dll</c> from <see cref="AcceptanceRun.DesignerHostDir"/> on <c>127.0.0.1:0</c> and reads its
/// address from the <c>Now listening on:</c> line, failing before any process starts when the host is not published.
/// A case runs one host, kept in <see cref="AcceptanceCase.Items"/> under <see cref="ItemKey"/> and registered on the
/// case's <see cref="ResourceStack"/>, so <c>case.end</c> closes its LSP sessions and stops it.
/// </summary>
public sealed class HostDriver : AcceptanceDriver
{
    /// <summary>The <see cref="AcceptanceCase.Items"/> key of the case's designer host.</summary>
    public const string ItemKey = "host:designer";

    /// <summary>
    /// The <see cref="AcceptanceCase.Items"/> key of the last stopped host's exit code (a <see cref="long"/>); a
    /// <c>host.start</c> that captured <c>started: false</c> sets it too (the exited process's code, or 0 in memory).
    /// </summary>
    public const string LastExitCodeKey = "host:designer:lastExitCode";

    /// <summary>The published host's entry assembly.</summary>
    public const string HostAssembly = "OpaNet.Designer.Host.dll";

    private const string CustomBuiltinsKey = "customBuiltins";
    private const string AutoAdvanceKey = "autoAdvanceMs";

    // The host writes its responses with a default Utf8JsonWriter, which nests up to 1000 levels (EvalEndpoints writes
    // result values by hand, so a 256-level input comes back as deep as it went in); a JsonDocument's default is 64.
    private const int ResponseMaxDepth = 1000;

    private static readonly TimeSpan GracefulStopBudget = TimeSpan.FromSeconds(30);

    // How often host.request advances an auto-advancing host's fake clock while a request is in flight (D-46 (b)).
    private static readonly TimeSpan AdvanceInterval = TimeSpan.FromMilliseconds(10);

    private readonly IProductHost product;
    private readonly string designerHostDir;

    /// <summary>Initializes a new instance of the <see cref="HostDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services; <c>host.start</c> builds its own from <c>services</c>.</param>
    /// <param name="designerHostDir">The folder holding the published <see cref="HostAssembly"/>.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public HostDriver(AcceptanceCase context, ServiceSeams seams, string designerHostDir, IProductHost? product = null)
        : base(context, seams)
    {
        ArgumentException.ThrowIfNullOrEmpty(designerHostDir);
        this.designerHostDir = designerHostDir;
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Returns the driver for the case <paramref name="request"/>'s step belongs to.</summary>
    /// <exception cref="ActionException">The case has not begun.</exception>
    public static HostDriver For(ActionRequest request)
    {
        var run = AcceptanceRun.Of(request);
        return new HostDriver(run.For(request), ServiceSeams.Default(), run.DesignerHostDir);
    }

    /// <summary>
    /// <c>host.start</c>: starts the host and captures <c>{ started, baseUrl, workspaceRoot?, pid? }</c>, or
    /// <c>{ started: false, error }</c> when the product reports that the host did not start.
    /// </summary>
    public OrderedMap Start(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var mode = step.Text("mode")!;
        var settings = ReadOptions(step);
        var environment = CliDriver.ReadEnvironment(step);
        var workspaceRoot = step.Text("workspaceRoot") is { } root ? this.ResolvePath(step, "workspaceRoot", root) : this.Case.Workspace;
        if (workspaceRoot is not null)
        {
            settings["Workspace:Root"] = workspaceRoot;
        }

        if (this.Case.Items.ContainsKey(ItemKey))
        {
            throw step.Fail("a designer host is already running in this case; host.stop it first");
        }

        var entry = mode == "process"
            ? this.StartProcess(step, settings, environment, workspaceRoot, out var failure, out var failedExitCode)
            : this.StartTestServer(step, settings, environment, workspaceRoot, out failure, out failedExitCode);
        if (entry is null)
        {
            // A captured start failure is an expected outcome, not a step failure: record the attempt so a cleanup
            // host.stop is the documented no-op rather than "no designer host was started".
            this.Case.Items[LastExitCodeKey] = failedExitCode;
            return Capture(step, ("started", false), ("error", failure));
        }

        var added = false;
        try
        {
            if (!this.Case.Items.TryAdd(ItemKey, entry))
            {
                throw step.Fail("a designer host is already running in this case; host.stop it first");
            }

            added = true;
            this.Case.Resources.Push("designer host", entry, () => entry.StillRunning);
        }
        catch
        {
            if (added)
            {
                this.Case.Items.TryRemove(new KeyValuePair<string, object>(ItemKey, entry));
            }

            entry.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }

        return Capture(
            step,
            ("started", true),
            ("baseUrl", entry.BaseAddress.GetLeftPart(UriPartial.Authority)),
            ("workspaceRoot", workspaceRoot),
            ("pid", entry.Process is { } process ? (long)process.Pid : null));
    }

    /// <summary>
    /// <c>host.request</c>: sends one request and captures <c>{ status, headers, body, json, durationMs }</c>;
    /// <c>json</c> is the parsed body when it is JSON and <see langword="null"/> otherwise. A request
    /// <c>cancelAfterMs</c> aborted captures <c>{ cancelled: true, durationMs }</c>; any other cancellation is not
    /// captured and fails the step (<see cref="HandlerErrors.Run"/>).
    /// </summary>
    public OrderedMap Request(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var entry = this.Running(step);
        var path = step.RequiredText("path");
        if (!path.StartsWith('/'))
        {
            throw step.Fail($"parameter 'path' is '{path}'; it must start with '/'");
        }

        if (step.Has("body") && step.Has("json"))
        {
            throw step.Fail("give 'body' or 'json', not both");
        }

        using var message = new HttpRequestMessage(new HttpMethod(step.Text("method")!.ToUpperInvariant()), path.TrimStart('/'));
        if (step.Text("body") is { } body)
        {
            message.Content = new StringContent(body, Encoding.UTF8);
        }
        else if (step.Has("json"))
        {
            // Written straight from the step value: a JsonDocument round trip would cap the body at 64 levels, below
            // the designer host's own nesting limit (SEC-024 posts 256 and 257 levels).
            var json = JsonText.Write(step.Request.Step!.Value("json"), $"{step.Action}.json");
            message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        var requestHeaders = ReadHeaders(step);
        foreach (var (name, value) in requestHeaders)
        {
            if (!message.Headers.TryAddWithoutValidation(name, value))
            {
                message.Content ??= new ByteArrayContent([]);
                message.Content.Headers.Remove(name);
                message.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        // Only the cancelAfterMs timer is an intended abort; any other cancellation (HttpClient.Timeout, a handler) is not
        // and escapes to HandlerErrors.Run as a failed step.
        using var deadline = new CancellationTokenSource();
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(step.Request.Cancellation, deadline.Token);
        if (step.Integer("cancelAfterMs") is { } cancelAfter)
        {
            deadline.CancelAfter(TimeSpan.FromMilliseconds(cancelAfter >= 0 ? cancelAfter : throw step.Fail("parameter 'cancelAfterMs' must not be negative")));
        }

        using var client = entry.CreateClient();
        var traceparent = requestHeaders.Where(h => string.Equals(h.Name, "traceparent", StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).FirstOrDefault();
        using var trace = this.Case.TraceRequest(step.Action, traceparent);
        var clock = Stopwatch.StartNew();
        try
        {
            var (sent, text) = SendAdvancingAsync(entry, client, message, abort.Token).GetAwaiter().GetResult();
            using var response = sent;
            // Names keep the casing HttpClient reports (canonical for known headers: Content-Type, ETag), which is what
            // suites look up (`get.headers.ETag`); OrderedMap keys are case-sensitive.
            var headers = new OrderedMap();
            foreach (var (name, values) in response.Headers.Concat(response.Content.Headers))
            {
                headers.Set(name, string.Join(", ", values));
            }

            return Capture(
                step,
                ("status", (long)(int)response.StatusCode),
                ("headers", headers),
                ("body", text),
                ("json", ParseJson(response.Content.Headers.ContentType, text)),
                ("durationMs", clock.Elapsed.TotalMilliseconds));
        }
        catch (OperationCanceledException) when (step.Request.Cancellation.IsCancellationRequested)
        {
            throw HandlerErrors.TimedOut(step.Request, $"host.request {message.Method} {path}");
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return Capture(step, ("cancelled", true), ("durationMs", clock.Elapsed.TotalMilliseconds));
        }
        catch (HttpRequestException e)
        {
            throw step.Fail($"{message.Method} {path} did not reach the designer host: {e.Message}");
        }
    }

    /// <summary>
    /// <c>host.lsp</c>: sends a JSON-RPC request (or a notification) on the session, opening it on first use, and
    /// captures <c>{ result, error?, notifications, waited?, closeCode? }</c>, where <c>waited</c> holds, with
    /// <c>waitForNotification</c>, only the notifications of that method read after the send, so a case can index into it
    /// whatever else the server sends. After <c>shutdown</c> it sends <c>exit</c>; after
    /// <c>exit</c> it waits for the host to close the socket and captures its close code.
    /// </summary>
    public OrderedMap Lsp(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var entry = this.Running(step);
        var name = step.Text("session")!;
        var method = step.RequiredText("method");
        var cancellation = step.Request.Cancellation;
        try
        {
            if (!entry.Sessions.TryGetValue(name, out var session))
            {
                session = new LspSession(name, entry.ConnectLspAsync(cancellation).GetAwaiter().GetResult());
                if (!entry.Sessions.TryAdd(name, session))
                {
                    session.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    throw step.Fail($"LSP session '{name}' was opened by another step at the same time");
                }
            }

            var notification = step.Bool("notification") ?? false;
            var waitFor = step.Text("waitForNotification");
            var waitForCount = step.Integer("waitForNotificationCount") ?? 1;
            if (step.Has("waitForNotificationCount") && waitFor is null)
            {
                throw step.Fail("'waitForNotificationCount' needs 'waitForNotification'");
            }

            if (waitForCount is < 1 or > int.MaxValue)
            {
                throw step.Fail($"'waitForNotificationCount' must be at least 1, got {waitForCount}");
            }

            if (waitFor is not null && !session.Initialized && method != "initialize")
            {
                // The server drops every message before initialize, so the wait could only end at the step timeout.
                throw step.Fail($"LSP session '{name}' is not initialized, so '{waitFor}' would never arrive; send 'initialize' on it first");
            }

            object? parameters;
            using (var json = step.Json("params"))
            {
                parameters = json is null ? null : JsonText.Read(json.RootElement.GetRawText());
            }

            var (response, notifications, waited) = session.SendAsync(method, parameters, notification, waitFor, cancellation, (int)waitForCount)
                .GetAwaiter().GetResult();
            if (!notification && response is null && !session.Ended)
            {
                throw step.Fail($"LSP session '{name}' ended without a response to '{method}'");
            }

            if (method == "shutdown" && response is not null && !response.Has("error"))
            {
                // The host closes the socket on 'exit', after a 'shutdown' (LanguageServer lifecycle).
                session.SendAsync("exit", null, notification: true, null, cancellation).GetAwaiter().GetResult();
                session.WaitClosedAsync(cancellation).GetAwaiter().GetResult();
            }
            else if (method == "exit")
            {
                session.WaitClosedAsync(cancellation).GetAwaiter().GetResult();
            }

            if (session.Ended && entry.Sessions.TryRemove(new KeyValuePair<string, LspSession>(name, session)))
            {
                session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }

            return Capture(
                step,
                ("result", response?.Value("result")),
                ("error", response?.Value("error")),
                ("notifications", notifications),
                ("waited", waitFor is null ? null : waited),
                ("closeCode", session.CloseCode is { } code ? (long)code : null));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw HandlerErrors.TimedOut(step.Request, $"host.lsp {name} {method}");
        }
        catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or HttpRequestException or InvalidOperationException)
        {
            throw step.Fail($"LSP session '{name}' failed on '{method}': {e.Message}");
        }
    }

    /// <summary>
    /// <c>host.stop</c>: stops the host (<c>mode: graceful</c> or <c>kill</c>) and captures <c>{ exitCode, durationMs }</c>,
    /// then removes it from the case so a later <c>host.start</c> starts a new one (D-44 (d)). With no host running in a
    /// case that started one, or whose <c>host.start</c> captured <c>started: false</c>, it is a cleanup no-op capturing
    /// the last host's <c>exitCode</c> and <c>durationMs: 0</c>; in a case that never started a host it fails the step.
    /// </summary>
    public OrderedMap Stop(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var mode = step.Text("mode")!;
        if (!this.Case.Items.TryGetValue(ItemKey, out var item) || item is not HostEntry entry)
        {
            return this.Case.Items.TryGetValue(LastExitCodeKey, out var last) && last is long lastExitCode
                ? CaptureBuilder.For(step.Spec).Set("exitCode", lastExitCode).Set("durationMs", 0L).Build()
                : throw step.Fail("no designer host was started in this case; host.start it first");
        }

        var clock = Stopwatch.StartNew();
        var exitCode = entry.StopAsync(mode == "kill", GracefulStopBudget).GetAwaiter().GetResult();
        this.Case.Resources.Remove(entry);
        this.Case.Items.TryRemove(new KeyValuePair<string, object>(ItemKey, entry));
        this.Case.Items[LastExitCodeKey] = (long)exitCode;
        return CaptureBuilder.For(step.Spec)
            .Set("exitCode", (long)exitCode)
            .Set("durationMs", clock.Elapsed.TotalMilliseconds)
            .Build();
    }

    // The catalog's open shapes: a key that does not apply (pid on TestServer, error on success) is left out, so a step
    // guarded by 'ifCapture' skips, rather than set to null.
    // D-46 (b): a FakeTimeProvider fires a timer only when its time moves, and AutoAdvanceAmount moves it only on a read,
    // which a CPU-bound evaluation never makes. So on an auto-advancing host the driver moves the clock by one step about
    // every AdvanceInterval of wall time until the response (status and body) arrives; any other host advances nothing.
    private static async Task<(HttpResponseMessage Response, string Text)> SendAdvancingAsync(
        HostEntry entry, HttpClient client, HttpRequestMessage message, CancellationToken cancellation)
    {
        var send = SendAsync(client, message, cancellation);
        if (entry.AdvancingClock is { } clock)
        {
            while (await Task.WhenAny(send, Task.Delay(AdvanceInterval, CancellationToken.None)).ConfigureAwait(false) != send)
            {
                clock.Advance(entry.AdvanceStep);
            }
        }

        return await send.ConfigureAwait(false);

        static async Task<(HttpResponseMessage, string)> SendAsync(HttpClient client, HttpRequestMessage message, CancellationToken cancellation)
        {
            var response = await client.SendAsync(message, cancellation).ConfigureAwait(false);
            try
            {
                return (response, await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false));
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }

    private static OrderedMap Capture(StepReader step, params (string Key, object? Value)[] values)
    {
        var present = values.Where(v => v.Value is not null || v.Key is "result" or "json").ToArray();
        var capture = new CaptureBuilder(step.Spec.Name, present.Select(v => v.Key).Where(step.Spec.CaptureKeys.Contains), step.Spec.CapturesClosed);
        foreach (var (key, value) in present)
        {
            capture.Set(key, value);
        }

        return capture.Build();
    }

    // Designer:* and Workspace:* settings, as configuration text (true -> "true").
    private static Dictionary<string, string?> ReadOptions(StepReader step)
    {
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (step.Map("options") is { } options)
        {
            foreach (var key in options.Keys)
            {
                settings[key] = options.Value(key) switch
                {
                    string text => text,
                    bool flag => flag ? "true" : "false",
                    long or int or double or decimal => Convert.ToString(options.Value(key), CultureInfo.InvariantCulture),
                    var other => throw step.Fail($"parameter 'options.{key}' is {other?.GetType().Name ?? "null"}; expected a string, number or boolean"),
                };
            }
        }

        return settings;
    }

    private static List<(string Name, string Value)> ReadHeaders(StepReader step)
    {
        var headers = new List<(string, string)>();
        if (step.Map("headers") is { } map)
        {
            foreach (var name in map.Keys)
            {
                headers.Add((name, map.Value(name) as string ?? throw step.Fail($"parameter 'headers.{name}' must be a string")));
            }
        }

        return headers;
    }

    private static object? ParseJson(MediaTypeHeaderValue? contentType, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || contentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true)
        {
            return null;
        }

        try
        {
            return JsonText.ReadDeep(text, ResponseMaxDepth);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private HostEntry? StartTestServer(
        StepReader step,
        Dictionary<string, string?> settings,
        Dictionary<string, string> environment,
        string? workspaceRoot,
        out string? failure,
        out long failedExitCode)
    {
        // An in-memory host has no process, so a failed start has no exit code of its own.
        failedExitCode = 0;

        // TestServer runs in this process, so 'env' is configuration: ASPNETCORE_X__Y and X__Y become X:Y.
        foreach (var (name, value) in environment)
        {
            var key = name.StartsWith("ASPNETCORE_", StringComparison.OrdinalIgnoreCase) ? name["ASPNETCORE_".Length..] : name;
            settings.TryAdd(key.Replace("__", ":", StringComparison.Ordinal), value);
        }

        var seams = ServiceSeams.From(
            ReadHostServices(step, out var testBuiltins, out var autoAdvanceMs),
            stub => HttpStubDriver.ClientHandler(this.Case, stub));
        if (autoAdvanceMs is { } advance)
        {
            seams.TimeProvider.AutoAdvanceAmount = TimeSpan.FromMilliseconds(advance);
        }

        var probe = testBuiltins.Count > 0
            ? new TestBuiltinProbe(testBuiltins.Select(b => b.Name), testBuiltins.Where(b => b.Behavior == TestBuiltinSpec.Block).Select(b => b.Name))
            : null;
        try
        {
            failure = null;
            var server = this.product.StartDesignerHost(new DesignerHostSpec(settings, seams, TestBuiltins: testBuiltins, Probe: probe));
            return autoAdvanceMs is > 0
                ? new HostEntry(server, workspaceRoot, probe, seams.TimeProvider, TimeSpan.FromMilliseconds(autoAdvanceMs.Value))
                : new HostEntry(server, workspaceRoot, probe);
        }
        catch (InvalidOperationException e)
        {
            probe?.Dispose();
            failure = e.Message;
            return null;
        }
        catch
        {
            probe?.Dispose();
            throw;
        }
    }

    // services: the ServicesSpec keys, plus the two testServer-only keys read here first (D-44 (c)): customBuiltins
    // (the engine.build vocabulary, D-17 (b)) and autoAdvanceMs (the fake TimeProvider's AutoAdvanceAmount).
    private static ServicesSpec ReadHostServices(StepReader step, out IReadOnlyList<TestBuiltinSpec> testBuiltins, out long? autoAdvanceMs)
    {
        var raw = step.Map("services");
        testBuiltins = [];
        autoAdvanceMs = null;
        if (raw is null || !(raw.Has(CustomBuiltinsKey) || raw.Has(AutoAdvanceKey)))
        {
            return ServicesSpec.Parse(raw, $"{step.Action}.services");
        }

        var rest = new OrderedMap();
        foreach (var key in raw.Keys.Where(k => k is not (CustomBuiltinsKey or AutoAdvanceKey)))
        {
            rest.Set(key, raw.Value(key));
        }

        testBuiltins = TestBuiltinSpec.Read(step, $"services.{CustomBuiltinsKey}", raw.Value(CustomBuiltinsKey) switch
        {
            null => null,
            IList list => list.Cast<object?>().ToArray(),
            var other => throw step.Fail($"parameter 'services.{CustomBuiltinsKey}' is {other.GetType().Name}; expected a list of test builtins"),
        });
        autoAdvanceMs = raw.Value(AutoAdvanceKey) switch
        {
            null => null,
            long ms and >= 0 => ms,
            var other => throw step.Fail($"parameter 'services.{AutoAdvanceKey}' is '{other}'; expected a non-negative integer"),
        };
        if (autoAdvanceMs is not null && rest.Value("timeProvider") as string != "fake")
        {
            throw step.Fail($"parameter 'services.{AutoAdvanceKey}' advances the fake TimeProvider and needs 'services.timeProvider: fake'");
        }

        return ServicesSpec.Parse(rest, $"{step.Action}.services");
    }

    private HostEntry? StartProcess(
        StepReader step,
        Dictionary<string, string?> settings,
        Dictionary<string, string> environment,
        string? workspaceRoot,
        out string? failure,
        out long failedExitCode)
    {
        failedExitCode = 0;
        if (step.Has("services"))
        {
            throw step.Fail("parameter 'services' is for mode: testServer only; a host process uses its real clock and network");
        }

        var hostDll = Path.Combine(this.designerHostDir, HostAssembly);
        if (!File.Exists(hostDll))
        {
            throw step.Fail(
                $"host.start mode: process needs the published designer host, and '{hostDll}' does not exist; run " +
                "'dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host' " +
                $"or set {AcceptanceRun.DesignerHostDirVariable} to the publish folder");
        }

        var args = settings.Select(s => $"--{s.Key}={s.Value}");
        var process = DesignerHostProcess.Start(hostDll, args, environment);
        try
        {
            var address = process.Listening.WaitAsync(step.Request.Cancellation).GetAwaiter().GetResult();
            failure = null;
            return new HostEntry(process, address, workspaceRoot);
        }
        catch (InvalidOperationException e)
        {
            failedExitCode = process.StopAsync(kill: true, TimeSpan.Zero).GetAwaiter().GetResult();
            failure = $"{e.Message}: {process.Output.Trim()}";
            return null;
        }
        catch (OperationCanceledException)
        {
            var output = process.Output.Trim();
            process.StopAsync(kill: true, TimeSpan.Zero).GetAwaiter().GetResult();
            throw HandlerErrors.TimedOut(step.Request, $"the designer host did not print 'Now listening on:'; output: {output}");
        }
    }

    private HostEntry Running(StepReader step) =>
        this.Case.Items.TryGetValue(ItemKey, out var item) && item is HostEntry entry
            ? entry
            : throw step.Fail("no designer host is running in this case; host.start it first");
}
