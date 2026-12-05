// Keeps the canvas's `ModuleModel` current (S3 step 8): after `textDocument/publishDiagnostics` arrives for the open
// document, request `rego/blockModel` for it. Diagnostics are the server's signal that it has processed a version
// (syntax diagnostics immediately, compile/type diagnostics after the debounce), so refetching on them is never ahead
// of the server; the second publish for a version refreshes the operand types the type checker produced.

import type { Disposable } from '../lsp/jsonrpc';
import type { ModuleModel } from '../lsp/protocol';

/** The part of `LspConnection` the source needs; tests substitute a mock. */
export interface BlockModelConnection {
  sendRequest<R>(method: string, params?: unknown): Promise<R>;
  onNotification<P>(method: string, handler: (params: P) => void): Disposable;
}

export interface BlockModelSnapshot {
  model: ModuleModel | undefined;
  /** The last failed request's message; cleared by the next successful one. */
  error: string | undefined;
}

interface DiagnosticsNotification {
  uri: string;
  version?: number | null;
}

export const BLOCK_MODEL_METHOD = 'rego/blockModel';

export class BlockModelSource implements Disposable {
  private snapshot: BlockModelSnapshot = { model: undefined, error: undefined };
  private readonly listeners = new Set<() => void>();
  private subscription: Disposable | undefined;
  private inFlight = false;
  private again = false;
  /** Before the first diagnostics the document may not be open yet, so a failed fetch is not worth showing. */
  private sawDiagnostics = false;
  private disposed = false;

  constructor(
    private readonly connection: BlockModelConnection,
    readonly uri: string,
  ) {}

  /** Subscribes to diagnostics and fetches the current model once (the document may already be open). */
  start(): this {
    if (this.subscription === undefined && !this.disposed) {
      this.subscription = this.connection.onNotification<DiagnosticsNotification>(
        'textDocument/publishDiagnostics',
        (params) => this.onDiagnostics(params),
      );
      this.refresh();
    }

    return this;
  }

  readonly getSnapshot = (): BlockModelSnapshot => this.snapshot;

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  /** Requests the model now; a request made while one is in flight is coalesced into one follow-up. */
  refresh(): void {
    if (this.disposed) {
      return;
    }

    if (this.inFlight) {
      this.again = true;
      return;
    }

    this.inFlight = true;
    this.again = false;
    this.connection
      .sendRequest<ModuleModel>(BLOCK_MODEL_METHOD, { textDocument: { uri: this.uri } })
      .then(
        (model) => this.accept(model),
        (error: unknown) => {
          if (this.sawDiagnostics) {
            this.set({ ...this.snapshot, error: error instanceof Error ? error.message : String(error) });
          }
        },
      )
      .finally(() => {
        this.inFlight = false;
        if (this.again) {
          this.refresh();
        }
      });
  }

  /**
   * Fetches the model now, outside the coalescing of `refresh`, and resolves with the projection the canvas then
   * shows. The edit client uses it to re-resolve block ids before retrying a stale edit (architecture.md 4.4.2).
   * A failed fetch is recorded on the snapshot's `error` and rejects, so no caller mistakes the old projection for
   * a refreshed one.
   */
  async reload(): Promise<ModuleModel | undefined> {
    if (this.disposed) {
      throw new Error('The block model source is disposed.');
    }

    let model: ModuleModel;
    try {
      model = await this.connection.sendRequest<ModuleModel>(BLOCK_MODEL_METHOD, { textDocument: { uri: this.uri } });
    } catch (error) {
      this.set({ ...this.snapshot, error: error instanceof Error ? error.message : String(error) });
      throw error;
    }

    this.accept(model);
    return this.snapshot.model;
  }

  dispose(): void {
    this.disposed = true;
    this.subscription?.dispose();
    this.subscription = undefined;
    this.listeners.clear();
  }

  private onDiagnostics(params: DiagnosticsNotification): void {
    if (params.uri !== this.uri) {
      return;
    }

    this.sawDiagnostics = true;

    const current = this.snapshot.model;
    if (current !== undefined && typeof params.version === 'number' && params.version < current.version) {
      return;
    }

    this.refresh();
  }

  private accept(model: ModuleModel): void {
    const current = this.snapshot.model;
    // Never step back to an older projection (responses can race a reconnect).
    if (current === undefined || model.version >= current.version) {
      this.set({ model, error: undefined });
    }
  }

  private set(snapshot: BlockModelSnapshot): void {
    if (this.disposed) {
      return;
    }

    this.snapshot = snapshot;
    this.listeners.forEach((listener) => listener());
  }
}
