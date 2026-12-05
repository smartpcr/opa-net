// The canvas's `rego/applyBlockEdit` client with the mandatory version guard of architecture.md 4.4.2:
//   1. flush pending `didChange` so the request carries the version the server has;
//   2. one edit in flight at a time (a second gesture while one is pending is refused; the canvas shows busy);
//   3. apply a reply only when the reply version, the request version and the editor model's version all match,
//      decided synchronously in the reply's continuation so no keystroke can slip in between;
//   4. on a version mismatch or `-32801` refetch `rego/blockModel`, re-resolve the block ids and retry once; a second
//      stale reply drops the gesture with "Document changed -- drop again";
//   5. never retry a rejection: show its `reason` on the drop target and leave the text untouched (S5).
// Applying goes through `EditableDocument.apply`, which makes the whole reply one undo stop (editorBridge).

import { ErrorCodes, RpcError } from '../lsp/jsonrpc';
import type { BlockEdit, BlockEditRejectionCode, BlockEditResult, ModuleModel, TextEdit } from '../lsp/protocol';
import { type BlockEditDraft, referencedIds } from './interactions';
import { indexBlocks, isBlockInteractive } from './model';

export const APPLY_BLOCK_EDIT_METHOD = 'rego/applyBlockEdit';

export const DOCUMENT_CHANGED_MESSAGE = 'Document changed -- drop again';

export const NOT_SYNCED_MESSAGE = 'The language server has not received the latest text -- drop again';

export const REFETCH_FAILED_MESSAGE = 'Could not refresh the canvas -- drop again';

/** The editor document the client applies to; `editorBridge.document(uri)` provides it over the Monaco model. */
export interface EditableDocument {
  /** The model's version (`getVersionId()`, the LSP document version), or `undefined` when it is gone. */
  version(): number | undefined;
  /** Applies `edits` as a single undo stop. */
  apply(edits: readonly TextEdit[]): void;
}

export interface BlockEditClientOptions {
  uri: string;
  connection: { sendRequest<R>(method: string, params?: unknown): Promise<R> };
  document(): EditableDocument | undefined;
  /**
   * Resolves `true` once `didChange` for `version` has been written (`LspConnection.whenDocumentSynced`), `false` when
   * it could not be (timeout, closed session). Nothing is sent unless it resolves `true`.
   */
  flush(uri: string, version: number): Promise<boolean>;
  /** Refetches `rego/blockModel` and resolves with the projection the canvas now shows; rejects when the fetch fails. */
  refetchModel(): Promise<ModuleModel | undefined>;
}

export interface BlockEditFeedback {
  /** The drop target or block key (`interactions.dropAnchor`) the message is shown on. */
  anchor: string;
  message: string;
  code?: BlockEditRejectionCode;
}

export interface BlockEditState {
  busy: boolean;
  feedback: BlockEditFeedback | undefined;
}

export type BlockEditOutcome =
  | { kind: 'applied' }
  | { kind: 'busy' }
  | { kind: 'rejected'; code: BlockEditRejectionCode; reason: string }
  | { kind: 'dropped'; reason: string };

type Attempt = { kind: 'done'; outcome: BlockEditOutcome } | { kind: 'stale' };

export class BlockEditClient {
  private state: BlockEditState = { busy: false, feedback: undefined };
  private readonly listeners = new Set<() => void>();

  constructor(private readonly options: BlockEditClientOptions) {}

  readonly getSnapshot = (): BlockEditState => this.state;

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  get busy(): boolean {
    return this.state.busy;
  }

  /** Shows `message` on `anchor` without sending anything (structurally invalid drops). */
  showFeedback(feedback: BlockEditFeedback | undefined): void {
    this.set({ ...this.state, feedback });
  }

  /** Sends one gesture's edit; refused without a request while another is in flight. */
  async submit(draft: BlockEditDraft, anchor: string): Promise<BlockEditOutcome> {
    if (this.state.busy) {
      return { kind: 'busy' };
    }

    this.set({ busy: true, feedback: undefined });
    let outcome: BlockEditOutcome;
    try {
      outcome = await this.run(draft);
    } catch (error) {
      outcome = { kind: 'dropped', reason: error instanceof Error ? error.message : String(error) };
    }

    const feedback =
      outcome.kind === 'rejected'
        ? { anchor, message: outcome.reason, code: outcome.code }
        : outcome.kind === 'dropped'
          ? { anchor, message: outcome.reason }
          : undefined;
    this.set({ busy: false, feedback });
    return outcome;
  }

  private async run(draft: BlockEditDraft): Promise<BlockEditOutcome> {
    const first = await this.attempt(draft);
    if (first.kind === 'done') {
      return first.outcome;
    }

    let model: ModuleModel | undefined;
    try {
      model = await this.options.refetchModel();
    } catch (error) {
      // Never re-resolve or retry against a projection that was not refreshed.
      const detail = error instanceof Error ? error.message : String(error);
      return { kind: 'dropped', reason: `${REFETCH_FAILED_MESSAGE} (${detail})` };
    }

    if (!resolves(draft, model)) {
      return { kind: 'dropped', reason: DOCUMENT_CHANGED_MESSAGE };
    }

    const second = await this.attempt(draft);
    return second.kind === 'done' ? second.outcome : { kind: 'dropped', reason: DOCUMENT_CHANGED_MESSAGE };
  }

  private async attempt(draft: BlockEditDraft): Promise<Attempt> {
    const version = this.options.document()?.version();
    if (version === undefined) {
      return { kind: 'done', outcome: { kind: 'dropped', reason: 'The document is not open in the editor.' } };
    }

    if ((await this.options.flush(this.options.uri, version)) !== true) {
      return { kind: 'done', outcome: { kind: 'dropped', reason: NOT_SYNCED_MESSAGE } };
    }

    const request: BlockEdit = { uri: this.options.uri, version, ...draft };
    let reply: BlockEditResult;
    try {
      reply = await this.options.connection.sendRequest<BlockEditResult>(APPLY_BLOCK_EDIT_METHOD, request);
    } catch (error) {
      if (error instanceof RpcError && error.code === ErrorCodes.ContentModified) {
        return { kind: 'stale' };
      }

      throw error;
    }

    if (reply.kind === 'rejected') {
      // Never retried; the model is refreshed so the canvas reflects what the server judged against.
      // A failed refresh is already surfaced on the block model's error.
      this.options.refetchModel().catch(() => undefined);
      return { kind: 'done', outcome: { kind: 'rejected', code: reply.code, reason: reply.reason } };
    }

    // Decided synchronously in the reply's continuation: no keystroke can change the model between check and apply.
    const document = this.options.document();
    if (reply.version !== version || document?.version() !== version) {
      return { kind: 'stale' };
    }

    document.apply(reply.edits);
    return { kind: 'done', outcome: { kind: 'applied' } };
  }

  private set(state: BlockEditState): void {
    this.state = state;
    this.listeners.forEach((listener) => listener());
  }
}

/** Whether every block the draft names still exists and is editable in `model` (the retry re-resolution). */
function resolves(draft: BlockEditDraft, model: ModuleModel | undefined): boolean {
  if (model === undefined) {
    return false;
  }

  const index = indexBlocks(model);
  return referencedIds(draft).every((id) => {
    const entry = index.get(id);
    return entry !== undefined && isBlockInteractive(model, entry);
  });
}
