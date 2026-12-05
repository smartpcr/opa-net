// -----------------------------------------------------------------------
// <copyright file="LanguageServerSession.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Threading.Channels;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Features;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;
using StreamJsonRpc;
using StreamJsonRpc.Protocol;

/// <summary>
/// One LSP session over any JSON-RPC transport (architecture.md 2.7, 4.4): the host supplies the message handler
/// (a WebSocket in the designer, an in-memory pipe in tests). Notifications are handled one at a time in arrival
/// order; syntax diagnostics are published right after each reparse and compile diagnostics after the debounce.
/// Between a reparse and the next compile, the last compile diagnostics whose ranges lie wholly in unchanged text are
/// republished alongside the syntax diagnostics (shifted to their new position), so type errors do not flicker away
/// while the user types; diagnostics that touch an edit are dropped until the compile reports them again.
/// </summary>
public sealed class LanguageServerSession : IAsyncDisposable
{
    private readonly JsonRpc rpc;
    private readonly IWorkspaceLoader loader;
    private readonly LanguageServerOptions options;
    private readonly IDebounceScheduler scheduler;
    private readonly Meter? ownedMeter;
    private readonly LanguageServerMetrics metrics;
    private readonly Channel<(string Method, object Argument)> outbound =
        Channel.CreateUnbounded<(string, object)>(new UnboundedChannelOptions { SingleReader = true });

    private readonly object gate = new();
    private readonly Dictionary<string, PublishedCompile> publishedCompile = new(StringComparer.Ordinal);
    private readonly Task sendLoop;
    private readonly TaskCompletionSource faultSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The span current when the session started (the host's WebSocket upgrade request). Every lsp.request span names it
    // as parent explicitly, so the trace does not depend on which execution context StreamJsonRpc dispatches on.
    private readonly ActivityContext traceParent = Activity.Current?.Context ?? default;
    private Task? completion;
    private WorkspaceAnalyzer? analyzer;
    private DocumentStore? documents;
    private IDisposable? pendingCompile;
    private long generation;
    private DateTimeOffset? firstPendingChange;
    private string? lastChangedUri;
    private bool initializeStarted;
    private bool shutdownRequested;

    private LanguageServerSession(IJsonRpcMessageHandler transport, IWorkspaceLoader loader, LanguageServerOptions options)
    {
        this.loader = loader;
        this.options = options;
        this.scheduler = options.Scheduler ?? new TimeProviderDebounceScheduler();
        if (options.Meter is null)
        {
            this.ownedMeter = new Meter(LanguageServerMetrics.MeterName);
        }

        this.metrics = new LanguageServerMetrics(options.Meter ?? this.ownedMeter!);
        this.rpc = new SessionRpc(transport, this) { SynchronizationContext = new SerialSynchronizationContext() };
        this.rpc.AddLocalRpcTarget(new Target(this), new JsonRpcTargetOptions { AllowNonPublicInvocation = true });
        foreach (var target in options.AdditionalTargets ?? [])
        {
            this.rpc.AddLocalRpcTarget(target);
        }

        this.sendLoop = Task.Run(this.SendLoopAsync);
    }

    /// <summary>
    /// Gets a task that completes when the connection closes, or faults when the transport fails or the session is
    /// faulted (<see cref="Fault"/>; architecture.md 1.1.1, session fault).
    /// </summary>
    public Task Completion => this.completion ?? this.rpc.Completion;

    /// <summary>Gets the analyzer, once <c>initialize</c> has loaded the workspace.</summary>
    internal WorkspaceAnalyzer? Analyzer => this.analyzer;

    /// <summary>Gets the open documents, once initialized.</summary>
    internal DocumentStore? Documents => this.documents;

    /// <summary>
    /// Creates the message formatter the transport must use: System.Text.Json with LSP naming (camelCase, nulls
    /// omitted).
    /// </summary>
    /// <returns>A new formatter.</returns>
    public static SystemTextJsonFormatter CreateMessageFormatter() => new() { JsonSerializerOptions = LspJson.Create(writeIndented: false) };

    /// <summary>Starts a session on <paramref name="transport"/> and begins listening.</summary>
    /// <param name="transport">The message handler; use <see cref="CreateMessageFormatter"/> for its formatter.</param>
    /// <param name="loader">Resolves the workspace named in <c>initialize</c>.</param>
    /// <param name="options">Host settings, including the required supported capabilities profile.</param>
    /// <returns>The listening session.</returns>
    public static LanguageServerSession Start(IJsonRpcMessageHandler transport, IWorkspaceLoader loader, LanguageServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Capabilities, nameof(options));
        var session = new LanguageServerSession(transport, loader, options);
        session.rpc.StartListening();
        session.completion = session.ObserveCompletionAsync();
        return session;
    }

    /// <summary>
    /// Ends this session with a session fault (architecture.md 1.1.1): <see cref="Completion"/> faults with
    /// <paramref name="reason"/> so the host disposes the session and closes its transport. Use it when the session's
    /// own state, such as a <c>DocumentState</c>, can no longer be trusted. A handler, including a host extension
    /// target, can instead throw <see cref="SessionFaultException"/>, which fails that request and faults the session.
    /// Only the first fault is kept.
    /// </summary>
    /// <param name="reason">Why the session cannot continue.</param>
    public void Fault(Exception reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        this.faultSignal.TrySetException(reason);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        lock (this.gate)
        {
            this.pendingCompile?.Dispose();
            this.pendingCompile = null;
            this.generation++;
        }

        this.outbound.Writer.TryComplete();
        this.rpc.Dispose();
        try
        {
            await this.sendLoop.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ConnectionLostException or ObjectDisposedException or OperationCanceledException)
        {
        }

        this.ownedMeter?.Dispose();
    }

    private ServerCapabilities Capabilities() => new(
        new TextDocumentSyncOptions(OpenClose: true, Change: 2, new SaveOptions(IncludeText: true)),
        new CompletionOptions([".", "\"", " "]),
        HoverProvider: true,
        new SignatureHelpOptions(["(", ","]),
        DocumentFormattingProvider: true,
        DocumentRangeFormattingProvider: true,
        DocumentSymbolProvider: true,
        new ExperimentalCapabilities(this.options.CanvasEnabled));

    private async Task<InitializeResult> InitializeAsync(InitializeParams? request, CancellationToken cancellationToken)
    {
        var initOptions = request?.InitializationOptions;
        var version = initOptions?.DefaultRegoVersion switch
        {
            null or 2 => RegoVersion.V2,
            1 => RegoVersion.V1,
            var other => throw new LocalRpcException($"defaultRegoVersion {other} is not supported; use 1 or 2.")
            {
                ErrorCode = LspErrorCodes.InvalidParams,
            },
        };

        // LSP allows one initialize per connection and no requests after shutdown; a second initialize would replace
        // the analyzer and drop every open document and its saved baseline. The flag is claimed before the workspace
        // load awaits so a concurrent second initialize is rejected too.
        lock (this.gate)
        {
            if (this.shutdownRequested)
            {
                throw InvalidRequest("The server is shutting down.");
            }

            if (this.initializeStarted)
            {
                throw InvalidRequest("The server is already initialized.");
            }

            this.initializeStarted = true;
        }

        WorkspaceAnalyzer analyzer;
        try
        {
            var content = await this.loader.LoadAsync(initOptions?.WorkspaceId, cancellationToken).ConfigureAwait(true);
            var workspace = new Workspace(initOptions?.WorkspaceId, content, this.options.Capabilities, version);
            analyzer = new WorkspaceAnalyzer(workspace);
        }
        catch
        {
            // Nothing was installed, so the client may retry initialize.
            lock (this.gate)
            {
                this.initializeStarted = false;
            }

            throw;
        }

        lock (this.gate)
        {
            if (this.shutdownRequested)
            {
                throw InvalidRequest("The server is shutting down.");
            }

            this.analyzer = analyzer;
            this.documents = new DocumentStore(analyzer.ParserOptions);
        }

        var serverVersion = typeof(LanguageServerSession).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return new InitializeResult(this.Capabilities(), new ServerInfo("opanet", serverVersion));
    }

    private void OnDocumentChanged(DocumentState state)
    {
        lock (this.gate)
        {
            // Schedule before publishing so a client that reacts to the publish already sees the pending compile.
            this.lastChangedUri = state.Uri;
            this.ScheduleCompileLocked();
            IReadOnlyList<Diagnostic> carried = [];
            if (this.publishedCompile.TryGetValue(state.Uri, out var last))
            {
                carried = CarryOver(last.Diagnostics, last.Text, state.SourceText);
            }

            this.publishedCompile[state.Uri] = new PublishedCompile(state.SourceText, carried);
            this.Publish(state.Uri, state.Version, [.. state.SyntaxDiagnostics, .. carried], state.SourceText);
        }
    }

    private void OnDocumentClosed(string uri)
    {
        lock (this.gate)
        {
            this.publishedCompile.Remove(uri);
            this.ScheduleCompileLocked();
            this.Enqueue("textDocument/publishDiagnostics", new PublishDiagnosticsParams(uri, null, []));
        }
    }

    /// <summary>
    /// Handles a notification that could not be applied: the server's text has diverged from the editor's, so later
    /// incremental edits would land on the wrong buffer. Tells the client and drops the document (clearing its
    /// diagnostics) so the editor's next <c>didOpen</c> resynchronizes it.
    /// </summary>
    private void OnDocumentDesynchronized(string method, string uri, int? version, Exception error)
    {
        var at = version is { } v ? $" version {v}" : string.Empty;
        lock (this.gate)
        {
            this.Enqueue(
                "window/logMessage",
                new LogMessageParams(1, $"opanet: {method} for '{uri}'{at} failed: {error.Message} The document was dropped; reopen it to resynchronize."));
            if (this.documents?.Close(uri) == true)
            {
                this.OnDocumentClosed(uri);
            }
        }
    }

    // Callers hold the gate.
    private void ScheduleCompileLocked()
    {
        this.pendingCompile?.Dispose();
        this.firstPendingChange ??= this.scheduler.UtcNow;
        var scheduled = ++this.generation;
        this.pendingCompile = this.scheduler.Schedule(this.options.CompileDebounce, () => this.RunCompile(scheduled));
    }

    private void RunCompile(long scheduled)
    {
        WorkspaceAnalyzer analyzer;
        DocumentStore store;
        IReadOnlyList<DocumentState> snapshot;
        string? fallback;
        lock (this.gate)
        {
            if (scheduled != this.generation || this.analyzer is null || this.documents is null)
            {
                return;
            }

            (analyzer, store, snapshot, fallback) = (this.analyzer, this.documents, this.documents.Snapshot(), this.lastChangedUri);
        }

        IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> results;
        try
        {
            // The analyzer is not thread-safe; compiles are serialized by the single pending timer and this lock.
            lock (analyzer)
            {
                results = analyzer.Analyze(snapshot, fallback);
            }
        }
        catch (Exception ex)
        {
            lock (this.gate)
            {
                // Close the failed window so the next compile's lag starts from the next edit; a newer edit already
                // owns the pending timer and lag start, so leave them alone.
                if (scheduled == this.generation)
                {
                    this.firstPendingChange = null;
                    this.pendingCompile = null;
                }
            }

            this.Enqueue("window/logMessage", new LogMessageParams(1, $"opanet: compile failed: {ex.Message}"));
            return;
        }

        lock (this.gate)
        {
            // A newer edit rescheduled the compile; its run publishes instead.
            if (scheduled != this.generation)
            {
                return;
            }

            foreach (var document in snapshot)
            {
                if (store.SetCompileDiagnostics(document.Uri, document.Version, results[document.Uri]) is { } updated)
                {
                                    this.publishedCompile[updated.Uri] = new PublishedCompile(updated.SourceText, updated.CompileDiagnostics);
                    this.Publish(updated.Uri, updated.Version, [.. updated.SyntaxDiagnostics, .. updated.CompileDiagnostics], updated.SourceText);
                }
            }

            if (this.firstPendingChange is { } first)
            {
                this.metrics.RecordDiagnosticsLag(this.scheduler.UtcNow - first);
                this.firstPendingChange = null;
            }

            this.pendingCompile = null;
        }
    }

    /// <summary>
    /// Maps compile diagnostics reported on <paramref name="before"/> onto <paramref name="after"/>. The edit is the
    /// region between the longest common prefix and suffix of the two texts; a diagnostic is kept unchanged when it
    /// ends before that region, shifted when it starts after it, and dropped when it touches it (it may be stale) or
    /// cannot be located. Identical texts (a save that changed nothing) keep every diagnostic.
    /// </summary>
    internal static IReadOnlyList<Diagnostic> CarryOver(IReadOnlyList<Diagnostic> diagnostics, SourceText before, SourceText after)
    {
        var old = before.Text;
        var now = after.Text;
        if (diagnostics.Count == 0 || string.Equals(old, now, StringComparison.Ordinal))
        {
            return diagnostics;
        }

        var shortest = Math.Min(old.Length, now.Length);
        var prefix = 0;
        while (prefix < shortest && old[prefix] == now[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < shortest - prefix && old[old.Length - 1 - suffix] == now[now.Length - 1 - suffix])
        {
            suffix++;
        }

        var editEnd = old.Length - suffix;
        var delta = now.Length - old.Length;
        var kept = new List<Diagnostic>();
        foreach (var diagnostic in diagnostics)
        {
            if (SpanIn(diagnostic, before) is not { } span)
            {
                continue;
            }

            if (span.End < prefix)
            {
                kept.Add(diagnostic with { Span = span });
            }
            else if (span.Start > editEnd)
            {
                var shifted = new TextSpan(span.Start + delta, span.Length);
                var location = diagnostic.Location is { } original
                    ? after.GetLocation(shifted) with { File = original.File, Text = original.Text }
                    : null;
                kept.Add(diagnostic with { Span = shifted, Location = location });
            }
        }

        return kept;
    }

    // Mirrors DiagnosticMapper: the UTF-16 span when it fits the text, else the OPA location.
    private static TextSpan? SpanIn(Diagnostic diagnostic, SourceText text)
    {
        if (diagnostic.Span is { } span && span.Start >= 0 && span.End <= text.Length)
        {
            return span;
        }

        if (diagnostic.Location is { Row: >= 1, Col: >= 1 } location && location.Row <= text.LineCount)
        {
            var start = text.GetOffset(location);
            return TextSpan.FromBounds(start, Math.Min(text.Length, start + (location.Text?.Length ?? 0)));
        }

        return null;
    }

    private void Publish(string uri, int version, IReadOnlyList<Diagnostic> diagnostics, SourceText text) =>
        this.Enqueue(
            "textDocument/publishDiagnostics",
            new PublishDiagnosticsParams(uri, version, [.. diagnostics.Select(d => DiagnosticMapper.ToLsp(d, text))]));

    private void Enqueue(string method, object argument) => this.outbound.Writer.TryWrite((method, argument));

    private async Task ObserveCompletionAsync()
    {
        var ended = await Task.WhenAny(this.rpc.Completion, this.faultSignal.Task).ConfigureAwait(false);
        await ended.ConfigureAwait(false);
    }

    private async Task SendLoopAsync()
    {
        await foreach (var (method, argument) in this.outbound.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await this.rpc.NotifyWithParameterObjectAsync(method, argument).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ConnectionLostException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private T Measure<T>(string method, Func<T> handler)
    {
        var started = Stopwatch.GetTimestamp();
        var failed = true;
        try
        {
            var result = handler();
            failed = false;
            return result;
        }
        finally
        {
            this.metrics.RecordRequest(method, Stopwatch.GetElapsedTime(started), failed);
        }
    }

    private void Measure(string method, Action handler) => this.Measure<object?>(method, () =>
    {
        handler();
        return null;
    });

    private static LocalRpcException InvalidRequest(string message) =>
        new(message) { ErrorCode = (int)JsonRpcErrorCode.InvalidRequest };

    private DocumentStore RequireDocuments() =>
        this.documents ?? throw new LocalRpcException("The server is not initialized.") { ErrorCode = LspErrorCodes.ServerNotInitialized };

    // Feature requests read the current state of an open document; requests after shutdown are invalid (LSP 3.17).
    private (DocumentState Document, WorkspaceAnalyzer Analyzer) RequireDocument(string uri)
    {
        if (this.shutdownRequested)
        {
            throw InvalidRequest("The server is shutting down.");
        }

        if (!this.RequireDocuments().TryGet(uri, out var document))
        {
            throw new LocalRpcException($"Document '{uri}' is not open.") { ErrorCode = LspErrorCodes.InvalidParams };
        }

        return (document, this.analyzer!);
    }

    // rego/schemaTree names the workspace rather than a document; only the initialized workspace is known.
    private WorkspaceAnalyzer RequireWorkspace(string? workspaceId)
    {
        if (this.shutdownRequested)
        {
            throw InvalidRequest("The server is shutting down.");
        }

        this.RequireDocuments();
        if (!string.Equals(workspaceId, this.analyzer!.Workspace.WorkspaceId, StringComparison.Ordinal))
        {
            throw new LocalRpcException($"Workspace '{workspaceId}' is not open.") { ErrorCode = LspErrorCodes.InvalidParams };
        }

        return this.analyzer;
    }

    // rego/blockModel: projects the server's current version and keeps its ids for the next projection (3.6.2).
    private ModuleModel ProjectBlocks(string? uri)
    {
        this.RequireCanvas("rego/blockModel");
        var (document, analyzer) = this.RequireDocument(uri ?? string.Empty);
        var projection = new BlockProjector(analyzer.CurrentTypes(this.RequireDocuments().Snapshot()), analyzer.Workspace.Capabilities.Catalog).Project(document);
        this.RequireDocuments().SetProjection(document, projection);
        return projection.Model;
    }

    // rego/applyBlockEdit: pure; the client applies the returned edits and sends didChange (3.6.3).
    private BlockEditResult PlanBlockEdit(BlockEdit? request)
    {
        this.RequireCanvas("rego/applyBlockEdit");
        if (request is null)
        {
            throw new LocalRpcException("rego/applyBlockEdit needs a BlockEdit.") { ErrorCode = LspErrorCodes.InvalidParams };
        }

        var (document, analyzer) = this.RequireDocument(request.Uri ?? string.Empty);
        var catalog = analyzer.Workspace.Capabilities.Catalog;
        var projector = new BlockProjector(analyzer.CurrentTypes(this.RequireDocuments().Snapshot()), catalog);
        var result = new BlockEditPlanner(projector, catalog).Plan(document, request);
        if (result is RejectedBlockEdit rejected)
        {
            this.metrics.RecordBlockEditRejection(rejected.Code);
        }

        return result;
    }

    // The canvas kill switch also refuses the methods, so a client that ignores experimental.canvasEnabled cannot use them.
    private void RequireCanvas(string method)
    {
        if (!this.options.CanvasEnabled)
        {
            throw new LocalRpcException($"{method} is unavailable: the block canvas is disabled on this server.")
            {
                ErrorCode = LspErrorCodes.RequestFailed,
            };
        }
    }

    /// <summary>
    /// Runs posted work one item at a time in post order on the thread pool, so notifications are handled in the order
    /// the transport delivered them.
    /// </summary>
    internal sealed class SerialSynchronizationContext : SynchronizationContext
    {
        private readonly object queueGate = new();
        private readonly Queue<(SendOrPostCallback Callback, object? State)> queue = new();
        private bool running;

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (this.queueGate)
            {
                this.queue.Enqueue((d, state));
                if (this.running)
                {
                    return;
                }

                this.running = true;
            }

            ThreadPool.UnsafeQueueUserWorkItem(_ => this.Drain(), null);
        }

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public override SynchronizationContext CreateCopy() => this;

        private void Drain()
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (true)
                {
                    (SendOrPostCallback Callback, object? State) item;
                    lock (this.queueGate)
                    {
                        if (!this.queue.TryDequeue(out item))
                        {
                            this.running = false;
                            return;
                        }
                    }

                    try
                    {
                        item.Callback(item.State);
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceError("opanet language server: unhandled exception in handler: {0}", ex);
                    }
                }
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }
    }

    /// <summary>
    /// Sees every exception a local method throws, including host extension targets; a
    /// <see cref="SessionFaultException"/> faults the session. The request still gets its JSON-RPC error.
    /// Host extension requests are timed here, since they do not go through <see cref="Measure{T}"/>.
    /// </summary>
    private sealed class SessionRpc(IJsonRpcMessageHandler transport, LanguageServerSession session) : JsonRpc(transport)
    {
        protected override async ValueTask<JsonRpcMessage> DispatchRequestAsync(
            JsonRpcRequest request, TargetMethod targetMethod, CancellationToken cancellationToken)
        {
            if (request.IsNotification)
            {
                return await base.DispatchRequestAsync(request, targetMethod, cancellationToken).ConfigureAwait(false);
            }

            using var activity = LanguageServerMetrics.Source.StartActivity(
                LanguageServerMetrics.RequestActivityName, ActivityKind.Server, session.traceParent);
            activity?.SetTag("rpc.method", request.Method);
            var failed = true;
            try
            {
                var response = await this.DispatchMeasuredAsync(request, targetMethod, cancellationToken).ConfigureAwait(false);
                failed = response is JsonRpcError;
                return response;
            }
            finally
            {
                activity?.SetTag("outcome", failed ? LanguageServerMetrics.OutcomeError : LanguageServerMetrics.OutcomeOk);
                if (failed)
                {
                    activity?.SetStatus(ActivityStatusCode.Error);
                }
            }
        }

        private async ValueTask<JsonRpcMessage> DispatchMeasuredAsync(
            JsonRpcRequest request, TargetMethod targetMethod, CancellationToken cancellationToken)
        {
            if (targetMethod.TargetObjectType == typeof(Target))
            {
                return await base.DispatchRequestAsync(request, targetMethod, cancellationToken).ConfigureAwait(false);
            }

            var started = Stopwatch.GetTimestamp();
            var failed = true;
            try
            {
                var response = await base.DispatchRequestAsync(request, targetMethod, cancellationToken).ConfigureAwait(false);
                failed = response is JsonRpcError;
                return response;
            }
            finally
            {
                session.metrics.RecordRequest(request.Method ?? string.Empty, Stopwatch.GetElapsedTime(started), failed);
            }
        }

        protected override bool IsFatalException(Exception ex)
        {
            for (var current = ex; current is not null; current = current.InnerException)
            {
                if (current is SessionFaultException fault)
                {
                    session.Fault(fault);
                    break;
                }
            }

            return false;
        }
    }

    /// <summary>The compile diagnostics last published for a document and the text they are positioned against.</summary>
    private sealed record PublishedCompile(SourceText Text, IReadOnlyList<Diagnostic> Diagnostics);

    /// <summary>The JSON-RPC methods; each delegates to the session.</summary>
    private sealed class Target(LanguageServerSession session)
    {
        [JsonRpcMethod("initialize", UseSingleObjectParameterDeserialization = true)]
        public async Task<InitializeResult> InitializeAsync(InitializeParams? request, CancellationToken cancellationToken)
        {
            var started = Stopwatch.GetTimestamp();
            var failed = true;
            try
            {
                var result = await session.InitializeAsync(request, cancellationToken).ConfigureAwait(true);
                failed = false;
                return result;
            }
            finally
            {
                session.metrics.RecordRequest("initialize", Stopwatch.GetElapsedTime(started), failed);
            }
        }

        [JsonRpcMethod("initialized", UseSingleObjectParameterDeserialization = true)]
        public void Initialized(object? request)
        {
        }

        [JsonRpcMethod("shutdown")]
        public object? Shutdown() => session.Measure<object?>("shutdown", () =>
        {
            lock (session.gate)
            {
                if (session.shutdownRequested)
                {
                    throw InvalidRequest("The server is already shutting down.");
                }

                if (session.documents is null)
                {
                    throw new LocalRpcException("The server is not initialized.") { ErrorCode = LspErrorCodes.ServerNotInitialized };
                }

                session.shutdownRequested = true;
                session.pendingCompile?.Dispose();
                session.pendingCompile = null;
                session.generation++;
            }

            return null;
        });

        [JsonRpcMethod("exit")]
        public void Exit() => _ = Task.Run(async () => await session.DisposeAsync().ConfigureAwait(false));

        [JsonRpcMethod("textDocument/didOpen", UseSingleObjectParameterDeserialization = true)]
        public void DidOpen(DidOpenTextDocumentParams request) => session.Measure("textDocument/didOpen", () =>
        {
            if (!session.shutdownRequested)
            {
                session.OnDocumentChanged(session.RequireDocuments().Open(request.TextDocument));
            }
        });

        [JsonRpcMethod("textDocument/didChange", UseSingleObjectParameterDeserialization = true)]
        public void DidChange(DidChangeTextDocumentParams request) => session.Measure("textDocument/didChange", () =>
        {
            if (session.shutdownRequested)
            {
                return;
            }

            DocumentState changed;
            try
            {
                changed = session.RequireDocuments().Change(request.TextDocument, request.ContentChanges);
            }
            catch (Exception ex) when (IsDesync(ex))
            {
                session.OnDocumentDesynchronized("textDocument/didChange", request.TextDocument.Uri, request.TextDocument.Version, ex);
                return;
            }

            session.OnDocumentChanged(changed);
        });

        [JsonRpcMethod("textDocument/didSave", UseSingleObjectParameterDeserialization = true)]
        public void DidSave(DidSaveTextDocumentParams request) => session.Measure("textDocument/didSave", () =>
        {
            if (session.shutdownRequested)
            {
                return;
            }

            DocumentState saved;
            try
            {
                saved = session.RequireDocuments().Save(request.TextDocument.Uri, request.Text);
            }
            catch (Exception ex) when (IsDesync(ex))
            {
                session.OnDocumentDesynchronized("textDocument/didSave", request.TextDocument.Uri, null, ex);
                return;
            }

            session.analyzer?.Save(saved);
            session.OnDocumentChanged(saved);
        });

        [JsonRpcMethod("textDocument/didClose", UseSingleObjectParameterDeserialization = true)]
        public void DidClose(DidCloseTextDocumentParams request) => session.Measure("textDocument/didClose", () =>
        {
            if (!session.shutdownRequested && session.RequireDocuments().Close(request.TextDocument.Uri))
            {
                session.OnDocumentClosed(request.TextDocument.Uri);
            }
        });

        [JsonRpcMethod("rego/blockModel", UseSingleObjectParameterDeserialization = true)]
        public ModuleModel BlockModel(BlockModelParams? request) =>
            session.Measure("rego/blockModel", () => session.ProjectBlocks(request?.TextDocument?.Uri));

        [JsonRpcMethod("rego/applyBlockEdit", UseSingleObjectParameterDeserialization = true)]
        public BlockEditResult ApplyBlockEdit(BlockEdit? request) =>
            session.Measure("rego/applyBlockEdit", () => session.PlanBlockEdit(request));

        // An unknown URI or an edit that does not fit the server's text means the server's copy no longer matches the
        // editor's.
        private static bool IsDesync(Exception ex) => ex is KeyNotFoundException or ArgumentException;

        [JsonRpcMethod("textDocument/completion", UseSingleObjectParameterDeserialization = true)]
        public CompletionList Completion(TextDocumentPositionParams request) => session.Measure("textDocument/completion", () =>
        {
            var (document, analyzer) = session.RequireDocument(request.TextDocument.Uri);
            var offset = LspText.ToOffset(document.SourceText, request.Position);
            return CompletionProvider.Complete(document, offset, analyzer.Workspace, analyzer.CurrentModules(session.RequireDocuments().Snapshot()));
        });

        [JsonRpcMethod("textDocument/formatting", UseSingleObjectParameterDeserialization = true)]
        public IReadOnlyList<TextEdit> Formatting(DocumentFormattingParams request) => session.Measure("textDocument/formatting", () =>
            FormattingProvider.Format(session.RequireDocument(request.TextDocument.Uri).Document.SyntaxTree));

        [JsonRpcMethod("textDocument/rangeFormatting", UseSingleObjectParameterDeserialization = true)]
        public IReadOnlyList<TextEdit> RangeFormatting(DocumentRangeFormattingParams request) => session.Measure("textDocument/rangeFormatting", () =>
            FormattingProvider.FormatRange(session.RequireDocument(request.TextDocument.Uri).Document.SyntaxTree, request.Range));

        [JsonRpcMethod("textDocument/documentSymbol", UseSingleObjectParameterDeserialization = true)]
        public IReadOnlyList<DocumentSymbol> DocumentSymbol(DocumentSymbolParams request) => session.Measure("textDocument/documentSymbol", () =>
            DocumentSymbolProvider.Symbols(session.RequireDocument(request.TextDocument.Uri).Document.SyntaxTree));

        [JsonRpcMethod("textDocument/hover", UseSingleObjectParameterDeserialization = true)]
        public Hover? Hover(TextDocumentPositionParams request) => session.Measure("textDocument/hover", () =>
        {
            var (document, analyzer) = session.RequireDocument(request.TextDocument.Uri);
            var offset = LspText.ToOffset(document.SourceText, request.Position);
            var open = session.RequireDocuments().Snapshot();
            return HoverProvider.Hover(document, offset, analyzer.Workspace, analyzer.CurrentModules(open), analyzer.CurrentTypes(open));
        });

        [JsonRpcMethod("textDocument/signatureHelp", UseSingleObjectParameterDeserialization = true)]
        public SignatureHelp? SignatureHelp(TextDocumentPositionParams request) => session.Measure("textDocument/signatureHelp", () =>
        {
            var (document, analyzer) = session.RequireDocument(request.TextDocument.Uri);
            var offset = LspText.ToOffset(document.SourceText, request.Position);
            var open = session.RequireDocuments().Snapshot();
            return SignatureHelpProvider.Help(document, offset, analyzer.Workspace, analyzer.CurrentModules(open), analyzer.CurrentTypes(open));
        });

        [JsonRpcMethod("rego/schemaTree", UseSingleObjectParameterDeserialization = true)]
        public IReadOnlyList<SchemaTreeNode> SchemaTree(SchemaTreeParams request) => session.Measure("rego/schemaTree", () =>
        {
            var analyzer = session.RequireWorkspace(request.WorkspaceId);
            var open = session.RequireDocuments().Snapshot();
            return SchemaTreeProvider.Tree(analyzer.Workspace, analyzer.CurrentModules(open), analyzer.CurrentTypes(open));
        });
    }
}
