// The one JSON-RPC connection to the host's `/lsp` endpoint, shared by Monaco (through a `ClientChannel`) and the
// canvas (through `sendRequest`) -- architecture.md 2.10. The connection owns the LSP handshake so it can repeat it
// after a session fault: the host closes a faulted session with 1011 and the designer reconnects and replays
// `didOpen` from the Monaco models (architecture.md 1.1.1).

import {
  type Disposable,
  ErrorCodes,
  isNotification,
  isRequest,
  isResponse,
  type Message,
  type NotificationMessage,
  type RequestId,
  type RequestMessage,
  type ResponseError,
  type ResponseMessage,
  RpcError,
} from './jsonrpc';

/** The subset of the browser `WebSocket` the connection uses; tests substitute a mock. */
export interface SocketLike {
  readonly readyState: number;
  onopen: ((event: Event) => void) | null;
  onclose: ((event: CloseEvent) => void) | null;
  onmessage: ((event: MessageEvent) => void) | null;
  onerror: ((event: Event) => void) | null;
  send(data: string): void;
  close(code?: number, reason?: string): void;
}

export type SocketFactory = (url: string) => SocketLike;

/** A document the client has open; replayed as `textDocument/didOpen` after a reconnect. */
export interface OpenDocument {
  uri: string;
  languageId: string;
  version: number;
  text: string;
}

export type ConnectionState = 'idle' | 'connecting' | 'initializing' | 'ready' | 'reconnecting' | 'closed';

export interface LspConnectionOptions {
  /** `ws://<host>/lsp`; see `lspUrl`. */
  url: string;
  /** The `initialize` params, built by the editor adapter (it owns `initializationOptions`). */
  initializeParams: () => object;
  /** The documents to replay after a reconnect, read from the Monaco models at reconnect time. */
  documents: () => readonly OpenDocument[];
  socketFactory?: SocketFactory;
  /** Close codes that trigger a reconnect: 1011 (session fault) and 1006 (abnormal close, e.g. host restart). */
  reconnectCodes?: readonly number[];
  reconnectDelayMs?: (attempt: number) => number;
  /**
   * Reconnect attempts before giving up; unlimited by default. The host is a local single-user tool, so a restart or a
   * `dotnet run` rebuild can outlast any fixed budget, and giving up disposes the Monaco channel for good.
   */
  maxReconnectAttempts?: number;
}

/** Raw message pipe for a full LSP client (the Monaco language client) multiplexed onto the shared connection. */
export interface ClientChannel extends Disposable {
  send(message: Message): void;
  onMessage(listener: (message: Message) => void): Disposable;
  onClose(listener: () => void): Disposable;
}

/** Builds `ws(s)://<host>/lsp` for the page's origin. */
export function lspUrl(location: Pick<Location, 'protocol' | 'host'>): string {
  return `${location.protocol === 'https:' ? 'wss:' : 'ws:'}//${location.host}/lsp`;
}

const OPEN = 1;
const NORMAL_CLOSURE = 1000;
const DOCUMENT_SYNC = new Set(['textDocument/didOpen', 'textDocument/didChange', 'textDocument/didClose']);

type Pending =
  | { origin: 'self'; resolve: (value: unknown) => void; reject: (reason: Error) => void }
  | { origin: 'channel'; channel: Channel; id: RequestId };

class Listeners<T> {
  private readonly items = new Set<(value: T) => void>();

  add(listener: (value: T) => void): Disposable {
    this.items.add(listener);
    return { dispose: () => this.items.delete(listener) };
  }

  fire(value: T): void {
    for (const listener of [...this.items]) {
      listener(value);
    }
  }

  clear(): void {
    this.items.clear();
  }
}

class Channel implements ClientChannel {
  readonly messages = new Listeners<Message>();
  readonly closes = new Listeners<void>();
  /** Server-to-client request ids forwarded to this channel and not yet answered. */
  readonly serverRequests = new Set<RequestId>();
  /** In-flight client request ids mapped to the connection ids they were rewritten to on the wire. */
  readonly requests = new Map<RequestId, number>();
  disposed = false;

  constructor(private readonly owner: LspConnection) {}

  send(message: Message): void {
    if (!this.disposed) {
      this.owner.fromChannel(this, message);
    }
  }

  onMessage(listener: (message: Message) => void): Disposable {
    return this.messages.add(listener);
  }

  onClose(listener: () => void): Disposable {
    return this.closes.add(listener);
  }

  deliver(message: Message): void {
    if (!this.disposed) {
      // Delivered asynchronously, as a real transport would, so callers never re-enter the connection.
      queueMicrotask(() => this.messages.fire(message));
    }
  }

  dispose(): void {
    if (!this.disposed) {
      this.disposed = true;
      this.owner.detach(this);
      this.closes.fire();
      this.messages.clear();
      this.closes.clear();
    }
  }
}

export class LspConnection implements Disposable {
  private readonly options: Required<LspConnectionOptions>;
  private socket: SocketLike | undefined;
  private currentState: ConnectionState = 'idle';
  private result: unknown;
  private nextId = 1;
  private readonly pending = new Map<RequestId, Pending>();
  /** Messages queued while the session is not ready; flushed after the handshake. */
  private queue: Message[] = [];
  private readonly channels = new Set<Channel>();
  private readonly notificationHandlers = new Map<string, Listeners<unknown>>();
  private readonly requestHandlers = new Map<string, (params: unknown) => unknown>();
  private readonly stateListeners = new Listeners<ConnectionState>();
  private readonly readyWaiters: Array<{ resolve: (result: unknown) => void; reject: (reason: Error) => void }> = [];
  private everReady = false;
  private attempts = 0;
  private reconnectTimer: ReturnType<typeof setTimeout> | undefined;
  /** The latest document version written to the current socket per URI (`didOpen` / `didChange`). */
  private readonly syncedVersions = new Map<string, number>();
  private readonly syncWaiters = new Set<{ uri: string; version: number; resolve: (synced: boolean) => void }>();

  constructor(options: LspConnectionOptions) {
    this.options = {
      ...options,
      socketFactory: options.socketFactory ?? ((url) => new WebSocket(url)),
      reconnectCodes: options.reconnectCodes ?? [1011, 1006],
      reconnectDelayMs: options.reconnectDelayMs ?? ((attempt) => Math.min(250 * 2 ** (attempt - 1), 5000)),
      maxReconnectAttempts: options.maxReconnectAttempts ?? Number.POSITIVE_INFINITY,
    };
  }

  get state(): ConnectionState {
    return this.currentState;
  }

  /** The server's `InitializeResult` from the latest handshake. */
  get initializeResult(): unknown {
    return this.result;
  }

  /** Opens the socket and performs the handshake; resolves with the server's `InitializeResult`. */
  start(): Promise<unknown> {
    if (this.currentState === 'idle') {
      this.connect('connecting');
    }

    return this.whenReady();
  }

  onStateChange(listener: (state: ConnectionState) => void): Disposable {
    return this.stateListeners.add(listener);
  }

  sendRequest<R>(method: string, params?: unknown): Promise<R> {
    return new Promise<R>((resolve, reject) => {
      if (this.currentState === 'closed') {
        reject(new Error('The LSP connection is closed.'));
        return;
      }

      const id = this.nextId++;
      this.pending.set(id, { origin: 'self', resolve: resolve as (value: unknown) => void, reject });
      this.post({ jsonrpc: '2.0', id, method, params });
    });
  }

  sendNotification(method: string, params?: unknown): void {
    this.post({ jsonrpc: '2.0', method, params });
  }

  onNotification<P>(method: string, handler: (params: P) => void): Disposable {
    let listeners = this.notificationHandlers.get(method);
    if (listeners === undefined) {
      listeners = new Listeners<unknown>();
      this.notificationHandlers.set(method, listeners);
    }

    return listeners.add(handler as (params: unknown) => void);
  }

  /** The latest version of `uri` the server has been sent on the current socket, if any. */
  syncedVersion(uri: string): number | undefined {
    return this.syncedVersions.get(uri);
  }

  /**
   * Flushes document sync for a canvas request (architecture.md 4.4.2 guard step 1): resolves `true` once a
   * `didOpen`/`didChange` carrying `version` (or newer) of `uri` has been written to the socket, so a request sent
   * afterwards is ordered behind it. The Monaco client sends `didChange` asynchronously after the model changes; this
   * waits for it. Resolves `false` after `timeoutMs` or when the connection closes; the server's version check then
   * decides (`-32801`).
   */
  whenDocumentSynced(uri: string, version: number, timeoutMs = 2000): Promise<boolean> {
    const synced = this.syncedVersions.get(uri);
    if (synced !== undefined && synced >= version) {
      return Promise.resolve(true);
    }

    if (this.currentState === 'closed') {
      return Promise.resolve(false);
    }

    return new Promise((resolve) => {
      const waiter = {
        uri,
        version,
        resolve: (value: boolean) => {
          clearTimeout(timer);
          this.syncWaiters.delete(waiter);
          resolve(value);
        },
      };
      const timer = setTimeout(() => waiter.resolve(false), timeoutMs);
      this.syncWaiters.add(waiter);
    });
  }

  /** Handles a server-to-client request that no attached client channel answers. */
  onRequest(method: string, handler: (params: unknown) => unknown): Disposable {
    this.requestHandlers.set(method, handler);
    return { dispose: () => this.requestHandlers.delete(method) };
  }

  /** Attaches a full LSP client (Monaco). Its `initialize` is answered from the connection's own handshake. */
  createChannel(): ClientChannel {
    const channel = new Channel(this);
    this.channels.add(channel);
    return channel;
  }

  dispose(): void {
    if (this.currentState === 'closed') {
      return;
    }

    clearTimeout(this.reconnectTimer);
    this.setState('closed');
    const socket = this.socket;
    this.socket = undefined;
    if (socket !== undefined) {
      this.detachSocket(socket);
      socket.close(NORMAL_CLOSURE, 'disposed');
    }

    this.failPending('The LSP connection was disposed.');
    this.failReadyWaiters(new Error('The LSP connection was disposed.'));
    for (const waiter of [...this.syncWaiters]) {
      waiter.resolve(false);
    }

    for (const channel of [...this.channels]) {
      channel.dispose();
    }
  }

  /** @internal Called by a channel for each message its client sends. */
  fromChannel(channel: Channel, message: Message): void {
    if (isRequest(message)) {
      this.channelRequest(channel, message);
    } else if (isNotification(message)) {
      if (message.method === 'initialized' || message.method === 'exit') {
        return; // The connection owns the session lifetime.
      }

      if (DOCUMENT_SYNC.has(message.method) && this.currentState !== 'ready') {
        return; // Replayed from the Monaco models once the session is back.
      }

      if (message.method === '$/cancelRequest') {
        // The client cancels by its own id; the server only knows the remapped one. Unknown ids (already answered,
        // answered locally, or failed) are dropped so they cannot cancel an unrelated request with the same number.
        const clientId = (message.params as { id?: RequestId } | undefined)?.id;
        const id = clientId === undefined ? undefined : channel.requests.get(clientId);
        if (id !== undefined) {
          this.post({ ...message, params: { ...(message.params as object), id } });
        }

        return;
      }

      this.post(message);
    } else if (isResponse(message) && message.id !== null && channel.serverRequests.delete(message.id)) {
      this.post(message);
    }
  }

  /** @internal */
  detach(channel: Channel): void {
    this.channels.delete(channel);
    channel.requests.clear();
    for (const [id, entry] of this.pending) {
      if (entry.origin === 'channel' && entry.channel === channel) {
        this.pending.delete(id);
      }
    }
  }

  private channelRequest(channel: Channel, message: RequestMessage): void {
    if (message.method === 'initialize') {
      this.whenReady().then(
        (result) => channel.deliver({ jsonrpc: '2.0', id: message.id, result }),
        (error: Error) => channel.deliver(errorResponse(message.id, ErrorCodes.RequestFailed, error.message)),
      );
      return;
    }

    if (message.method === 'shutdown') {
      channel.deliver({ jsonrpc: '2.0', id: message.id, result: null });
      return;
    }

    const id = this.nextId++;
    this.pending.set(id, { origin: 'channel', channel, id: message.id });
    channel.requests.set(message.id, id);
    this.post({ ...message, id });
  }

  private whenReady(): Promise<unknown> {
    if (this.currentState === 'ready') {
      return Promise.resolve(this.result);
    }

    if (this.currentState === 'closed') {
      return Promise.reject(new Error('The LSP connection is closed.'));
    }

    return new Promise((resolve, reject) => this.readyWaiters.push({ resolve, reject }));
  }

  private connect(state: ConnectionState): void {
    this.setState(state);
    const socket = this.options.socketFactory(this.options.url);
    this.socket = socket;
    socket.onopen = () => void this.handshake(socket);
    socket.onmessage = (event) => this.receive(event);
    socket.onclose = (event) => this.closed(socket, event.code);
    socket.onerror = () => {
      // A failed connection is followed by `close` (code 1006), which decides on reconnecting.
    };
    if (socket.readyState === OPEN) {
      void this.handshake(socket);
    }
  }

  private async handshake(socket: SocketLike): Promise<void> {
    if (socket !== this.socket || this.currentState === 'initializing') {
      return;
    }

    this.setState('initializing');
    const id = this.nextId++;
    const initialized = new Promise<unknown>((resolve, reject) =>
      this.pending.set(id, { origin: 'self', resolve, reject }),
    );
    this.write(socket, { jsonrpc: '2.0', id, method: 'initialize', params: this.options.initializeParams() });

    let result: unknown;
    try {
      result = await initialized;
    } catch (error) {
      if (socket === this.socket) {
        this.failReadyWaiters(error instanceof Error ? error : new Error(String(error)));
        this.dispose();
      }

      return;
    }

    if (socket !== this.socket) {
      return;
    }

    this.result = result;
    this.write(socket, { jsonrpc: '2.0', method: 'initialized', params: {} });
    if (this.everReady) {
      for (const document of this.options.documents()) {
        this.write(socket, { jsonrpc: '2.0', method: 'textDocument/didOpen', params: { textDocument: document } });
      }
    }

    this.everReady = true;
    this.attempts = 0;
    this.setState('ready');
    const queued = this.queue;
    this.queue = [];
    for (const message of queued) {
      this.write(socket, message);
    }

    for (const waiter of this.readyWaiters.splice(0)) {
      waiter.resolve(result);
    }
  }

  private receive(event: MessageEvent): void {
    if (typeof event.data !== 'string') {
      return;
    }

    let message: Message;
    try {
      message = JSON.parse(event.data) as Message;
    } catch {
      return;
    }

    if (isResponse(message)) {
      this.response(message);
    } else if (isRequest(message)) {
      this.serverRequest(message);
    } else {
      this.notification(message);
    }
  }

  private response(message: ResponseMessage): void {
    const entry = message.id === null ? undefined : this.pending.get(message.id);
    if (entry === undefined || message.id === null) {
      return;
    }

    this.pending.delete(message.id);
    if (entry.origin === 'channel') {
      entry.channel.requests.delete(entry.id);
      entry.channel.deliver({ ...message, id: entry.id });
    } else if (message.error !== undefined) {
      entry.reject(new RpcError(message.error));
    } else {
      entry.resolve(message.result ?? null);
    }
  }

  private serverRequest(message: RequestMessage): void {
    const channel = [...this.channels][0];
    if (channel !== undefined) {
      channel.serverRequests.add(message.id);
      channel.deliver(message);
      return;
    }

    const handler = this.requestHandlers.get(message.method);
    if (handler === undefined) {
      this.post(errorResponse(message.id, ErrorCodes.MethodNotFound, `Unhandled method ${message.method}`));
      return;
    }

    Promise.resolve()
      .then(() => handler(message.params))
      .then(
        (result) => this.post({ jsonrpc: '2.0', id: message.id, result: result ?? null }),
        (error: unknown) => this.post(errorResponse(message.id, ErrorCodes.RequestFailed, String(error))),
      );
  }

  private notification(message: NotificationMessage): void {
    this.notificationHandlers.get(message.method)?.fire(message.params);
    for (const channel of this.channels) {
      channel.deliver(message);
    }
  }

  private closed(socket: SocketLike, code: number): void {
    if (socket !== this.socket || this.currentState === 'closed') {
      return;
    }

    this.detachSocket(socket);
    this.socket = undefined;
    // The next session starts from the replayed `didOpen`s.
    this.syncedVersions.clear();
    this.failPending(`The LSP connection closed (code ${code}).`);
    for (const channel of this.channels) {
      channel.serverRequests.clear();
    }

    const retry = this.options.reconnectCodes.includes(code) && this.attempts < this.options.maxReconnectAttempts;
    if (!retry) {
      this.failReadyWaiters(new Error(`The LSP connection closed (code ${code}).`));
      this.dispose();
      return;
    }

    this.attempts += 1;
    this.setState('reconnecting');
    this.reconnectTimer = setTimeout(() => {
      if (this.currentState === 'reconnecting') {
        this.connect('reconnecting');
      }
    }, this.options.reconnectDelayMs(this.attempts));
  }

  /** Sends now when the session is ready; otherwise queues until the handshake completes. */
  private post(message: Message): void {
    if (this.currentState === 'ready' && this.socket !== undefined) {
      this.write(this.socket, message);
    } else if (this.currentState !== 'closed') {
      this.queue.push(message);
    }
  }

  private write(socket: SocketLike, message: Message): void {
    socket.send(JSON.stringify(message));
    if (isNotification(message) && DOCUMENT_SYNC.has(message.method)) {
      this.recordSync(message);
    }
  }

  private recordSync(message: NotificationMessage): void {
    const document = (message.params as { textDocument?: { uri?: unknown; version?: unknown } } | undefined)?.textDocument;
    if (typeof document?.uri !== 'string') {
      return;
    }

    if (message.method === 'textDocument/didClose') {
      this.syncedVersions.delete(document.uri);
      return;
    }

    if (typeof document.version !== 'number') {
      return;
    }

    this.syncedVersions.set(document.uri, document.version);
    for (const waiter of [...this.syncWaiters]) {
      if (waiter.uri === document.uri && waiter.version <= document.version) {
        waiter.resolve(true);
      }
    }
  }

  private failPending(reason: string): void {
    const pending = [...this.pending];
    this.pending.clear();
    for (const [, entry] of pending) {
      if (entry.origin === 'self') {
        entry.reject(new Error(reason));
      } else {
        entry.channel.requests.delete(entry.id);
        entry.channel.deliver(errorResponse(entry.id, ErrorCodes.RequestFailed, reason));
      }
    }

    // Their pending entries were just failed, so queued requests must not reach the next session.
    this.queue = this.queue.filter((message) => !isRequest(message));
  }

  private failReadyWaiters(error: Error): void {
    for (const waiter of this.readyWaiters.splice(0)) {
      waiter.reject(error);
    }
  }

  private detachSocket(socket: SocketLike): void {
    socket.onopen = null;
    socket.onmessage = null;
    socket.onclose = null;
    socket.onerror = null;
  }

  private setState(state: ConnectionState): void {
    if (this.currentState !== state) {
      this.currentState = state;
      this.stateListeners.fire(state);
    }
  }
}

function errorResponse(id: RequestId, code: number, message: string): ResponseMessage {
  const error: ResponseError = { code, message };
  return { jsonrpc: '2.0', id, error };
}
