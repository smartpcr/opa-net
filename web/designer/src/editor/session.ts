// Editor adapter session (C-29: `editor/` is the only module that touches monaco-languageclient and
// @typefox/monaco-editor-react). This file stays free of static Monaco imports so it loads in jsdom; the Monaco
// language client is loaded on demand from `./monacoClient`.

import { type ClientChannel, LspConnection, type OpenDocument, type SocketFactory } from '../lsp/connection';
import type { Disposable } from '../lsp/jsonrpc';

export const REGO_LANGUAGE_ID = 'rego';

/** The designer only emits Rego v2 (brief "Design consequences"; architecture.md 4.4.1). */
export const DEFAULT_REGO_VERSION = 2;

export interface RegoInitializationOptions {
  workspaceId: string;
  defaultRegoVersion: 2;
}

/** The minimal view of a Monaco text model the adapter needs; `monaco.editor.ITextModel` satisfies it. */
export interface TextModelLike {
  readonly uri: { toString(): string };
  getLanguageId(): string;
  getVersionId(): number;
  getValue(): string;
  isDisposed?(): boolean;
}

/** The LSP document URI of a workspace file. */
export function documentUri(workspaceId: string, path: string): string {
  const segments = [workspaceId, ...path.split('/')].filter((segment) => segment.length > 0);
  return `file:///workspaces/${segments.map(encodeURIComponent).join('/')}`;
}

/** The workspace path of a document URI from {@link documentUri}, or `undefined` for another workspace or scheme. */
export function pathFromDocumentUri(workspaceId: string, uri: string): string | undefined {
  const prefix = `${documentUri(workspaceId, '')}/`;
  if (!uri.startsWith(prefix)) {
    return undefined;
  }

  const path = uri.slice(prefix.length).split('/').map(decodeURIComponent).join('/');
  return path.length > 0 ? path : undefined;
}

export function buildInitializationOptions(workspaceId: string): RegoInitializationOptions {
  return { workspaceId, defaultRegoVersion: DEFAULT_REGO_VERSION };
}

export function buildInitializeParams(workspaceId: string): object {
  return {
    processId: null,
    clientInfo: { name: 'opanet-designer' },
    rootUri: documentUri(workspaceId, ''),
    capabilities: {
      textDocument: {
        synchronization: { dynamicRegistration: false, didSave: false },
        publishDiagnostics: { relatedInformation: true },
        completion: { completionItem: { snippetSupport: true } },
        hover: { contentFormat: ['markdown', 'plaintext'] },
        signatureHelp: {},
        definition: {},
        references: {},
        rename: {},
        formatting: {},
        documentSymbol: { hierarchicalDocumentSymbolSupport: true },
        semanticTokens: { requests: { full: true }, tokenTypes: [], tokenModifiers: [], formats: ['relative'] },
        codeAction: {},
      },
    },
    initializationOptions: buildInitializationOptions(workspaceId),
  };
}

/** The Rego documents to replay after a reconnect: every live Rego model with its current text and version. */
export function documentsFromModels(models: readonly TextModelLike[]): OpenDocument[] {
  return models
    .filter((model) => model.getLanguageId() === REGO_LANGUAGE_ID && !(model.isDisposed?.() ?? false))
    .map((model) => ({
      uri: model.uri.toString(),
      languageId: REGO_LANGUAGE_ID,
      version: model.getVersionId(),
      text: model.getValue(),
    }));
}

export type LanguageClientStarter = (channel: ClientChannel) => Promise<Disposable>;

export interface EditorSessionOptions {
  workspaceId: string;
  url: string;
  /** The live Monaco models; defaults to none until the editor registers its model source. */
  models?: () => readonly TextModelLike[];
  socketFactory?: SocketFactory;
  reconnectDelayMs?: (attempt: number) => number;
  /** Starts the Monaco language client on a channel; `false` runs without one (tests, canvas-only). */
  languageClient?: LanguageClientStarter | false;
}

/** One designer session: the shared `/lsp` connection plus the Monaco language client multiplexed onto it. */
export class EditorSession implements Disposable {
  readonly workspaceId: string;
  readonly connection: LspConnection;
  private readonly options: EditorSessionOptions;
  private modelSource: () => readonly TextModelLike[];
  private client: Disposable | undefined;
  private clientStarting = false;
  private clientError: Error | undefined;
  private readonly clientErrorListeners = new Set<() => void>();
  private disposed = false;

  constructor(options: EditorSessionOptions) {
    this.options = options;
    this.workspaceId = options.workspaceId;
    this.modelSource = options.models ?? (() => []);
    this.connection = new LspConnection({
      url: options.url,
      initializeParams: () => buildInitializeParams(options.workspaceId),
      documents: () => documentsFromModels(this.modelSource()),
      socketFactory: options.socketFactory,
      reconnectDelayMs: options.reconnectDelayMs,
    });
  }

  /** Points replay at the editor's models once Monaco is up. */
  setModelSource(models: () => readonly TextModelLike[]): void {
    this.modelSource = models;
  }

  /** Connects; the first frame on the socket is `initialize`. Resolves with the server's `InitializeResult`. */
  start(): Promise<unknown> {
    return this.connection.start();
  }

  /** The last language-client startup failure; cleared when a retry succeeds. */
  readonly getLanguageClientError = (): Error | undefined => this.clientError;

  readonly onLanguageClientError = (listener: () => void): (() => void) => {
    this.clientErrorListeners.add(listener);
    return () => this.clientErrorListeners.delete(listener);
  };

  /**
   * Attaches the Monaco language client once the monaco-vscode API is initialised. Idempotent while a client is
   * running or starting. A failed start disposes its channel, records the error and rejects; calling again retries.
   */
  async startLanguageClient(): Promise<void> {
    const starter = this.options.languageClient ?? defaultLanguageClient;
    if (starter === false || this.disposed || this.client !== undefined || this.clientStarting) {
      return;
    }

    this.clientStarting = true;
    let channel: ClientChannel | undefined;
    try {
      await this.connection.start();
      channel = this.connection.createChannel();
      const client = await starter(channel);
      if (this.disposed) {
        client.dispose();
      } else {
        this.client = client;
        this.setClientError(undefined);
      }
    } catch (error) {
      channel?.dispose();
      const failure = error instanceof Error ? error : new Error(String(error));
      if (!this.disposed) {
        this.setClientError(failure);
      }

      throw failure;
    } finally {
      this.clientStarting = false;
    }
  }

  dispose(): void {
    this.disposed = true;
    this.client?.dispose();
    this.client = undefined;
    this.connection.dispose();
    this.clientErrorListeners.clear();
  }

  private setClientError(error: Error | undefined): void {
    if (this.clientError !== error) {
      this.clientError = error;
      this.clientErrorListeners.forEach((listener) => listener());
    }
  }
}

async function defaultLanguageClient(channel: ClientChannel): Promise<Disposable> {
  const { startMonacoLanguageClient } = await import('./monacoClient');
  return startMonacoLanguageClient(channel);
}
