// Shared by the Stage 8.3 canvas-editing spec: the App.tsx editing wiring (useBlockModel -> useBlockEdits ->
// CanvasDndProvider / Palette / SchemaTree / BlockCanvas / Inspector, EditorBridge over the Monaco model) around the
// real LspConnection, whose socket is a fake LSP server. The server answers `initialize` and `rego/blockModel` (the
// roles.rego model at the latest version it was synced to) and holds every `rego/applyBlockEdit` until the spec replies.
import { type MutableRefObject, useCallback, useMemo } from 'react';
import { BlockCanvas } from '../../canvas/BlockCanvas';
import { type CanvasDndDriver, CanvasDndProvider } from '../../canvas/dnd/CanvasDnd';
import { insertRuleEdit, RULE_LIST_ANCHOR } from '../../canvas/interactions';
import { indexBlocks, isModuleStale } from '../../canvas/model';
import { Palette } from '../../canvas/Palette';
import { useBlockEdits } from '../../canvas/useBlockEdits';
import { useBlockModel } from '../../canvas/useBlockModel';
import { useCanvasSelection } from '../../canvas/useCanvasSelection';
import type { EditableModelLike, EditorBridge } from '../../editor/editorBridge';
import { Inspector } from '../../inspector/Inspector';
import type { LspConnection } from '../../lsp/connection';
import type { Range } from '../../lsp/protocol';
import { SchemaTree } from '../../schema/SchemaTree';
import { FakeWebSocket, type Frame } from './harness';
import { ROLES_URI, rolesModel } from './roles-fixture';

/** The 0-based LSP position of `offset` in `text`. */
export function lspPosition(text: string, offset: number) {
  const before = text.slice(0, offset);
  return { line: before.split('\n').length - 1, character: offset - (before.lastIndexOf('\n') + 1) };
}

/** The LSP range of the first `snippet` in `text`; throws when absent. */
export function snippetRange(text: string, snippet: string): Range {
  const start = text.indexOf(snippet);
  if (start < 0) {
    throw new Error(`"${snippet}" is not in the editor text.`);
  }

  return { start: lspPosition(text, start), end: lspPosition(text, start + snippet.length) };
}

/** A fake `/lsp` peer: the socket the real LspConnection writes to. */
export class FakeLspServer extends FakeWebSocket {
  /** The latest version of roles.rego written by `didOpen` / `didChange`. */
  syncedVersion: number | undefined;
  /** Every frame, in wire order, as `{ method, id?, version? }`. */
  readonly wire: Frame[] = [];
  private readonly held: Frame[] = [];

  override send(data: string): void {
    super.send(data);
    const frame = JSON.parse(data) as Frame;
    const version = frame.params?.textDocument?.version ?? frame.params?.version;
    this.wire.push({ method: frame.method ?? '(response)', ...('id' in frame ? { id: frame.id } : {}), ...(version === undefined ? {} : { version }) });
    if (frame.method === 'textDocument/didOpen' || frame.method === 'textDocument/didChange') {
      this.syncedVersion = frame.params.textDocument.version as number;
    } else if (frame.method === 'initialize') {
      queueMicrotask(() => this.serverSend({ jsonrpc: '2.0', id: frame.id, result: { capabilities: {} } }));
    } else if (frame.method === 'rego/blockModel') {
      const model = rolesModel({ version: this.syncedVersion ?? 0 });
      queueMicrotask(() => this.serverSend({ jsonrpc: '2.0', id: frame.id, result: model }));
    } else if (frame.method === 'rego/applyBlockEdit') {
      this.held.push(frame);
    } else if ('id' in frame && frame.method !== undefined) {
      queueMicrotask(() => this.serverSend({ jsonrpc: '2.0', id: frame.id, result: null }));
    }
  }

  /** The params of every `rego/applyBlockEdit` the client sent. */
  edits(): Frame[] {
    return this.held.map((frame) => frame.params as Frame);
  }

  count(method: string): number {
    return this.wire.filter((frame) => frame.method === method).length;
  }

  /** Answers the `n`th (1-based) `rego/applyBlockEdit` with a result or a JSON-RPC error. */
  reply(n: number, answer: { result: unknown } | { error: { code: number; message: string } }): void {
    const request = this.held[n - 1];
    if (request === undefined) {
      throw new Error(`rego/applyBlockEdit request ${n} was never sent (${this.held.length} sent).`);
    }

    this.serverSend({ jsonrpc: '2.0', id: request.id, ...answer });
  }
}

/**
 * A Monaco text-model stand-in with Monaco's undo grouping: edits join the open undo element until
 * `pushStackElement`, typing keeps it open, and `undo` reverts one element. Every change is forwarded as a full-text
 * `didChange`, as the Monaco language client does.
 */
export class FakeTextModel implements EditableModelLike {
  readonly uri = { toString: () => ROLES_URI };
  private readonly undoStack: string[] = [];
  private readonly redoStack: string[] = [];
  private open = false;
  readonly changes = new Set<(model: FakeTextModel) => void>();

  constructor(
    public text: string,
    private versionId: number,
  ) {}

  getVersionId = () => this.versionId;

  getValue = () => this.text;

  pushStackElement = () => {
    this.open = false;
  };

  pushEditOperations: EditableModelLike['pushEditOperations'] = (_before, operations) => {
    if (!this.open) {
      this.undoStack.push(this.text);
      this.open = true;
    }

    const offset = (line: number, column: number) =>
      this.text.split('\n').slice(0, line - 1).reduce((sum, text) => sum + text.length + 1, 0) + column - 1;
    const edits = operations
      .map((op) => ({ start: offset(op.range.startLineNumber, op.range.startColumn), end: offset(op.range.endLineNumber, op.range.endColumn), text: op.text }))
      .sort((a, b) => b.start - a.start);
    for (const edit of edits) {
      this.text = this.text.slice(0, edit.start) + edit.text + this.text.slice(edit.end);
    }

    this.changed();
    return null;
  };

  /** A keystroke right after the first `after` snippet; it joins the open undo element like Monaco's typing. */
  type(after: string, text: string): void {
    const at = this.text.indexOf(after);
    if (at < 0) {
      throw new Error(`"${after}" is not in the editor text.`);
    }

    const position = lspPosition(this.text, at + after.length);
    const point = { startLineNumber: position.line + 1, startColumn: position.character + 1, endLineNumber: position.line + 1, endColumn: position.character + 1 };
    this.pushEditOperations([], [{ range: point, text }], () => null);
  }

  /** Monaco's Ctrl+Z: reverts the latest undo element. */
  undo(): void {
    const before = this.undoStack.pop();
    if (before !== undefined) {
      this.redoStack.push(this.text);
      this.text = before;
      this.open = false;
      this.changed();
    }
  }

  /** Monaco's Ctrl+Y: re-applies the latest undone element. */
  redo(): void {
    const after = this.redoStack.pop();
    if (after !== undefined) {
      this.undoStack.push(this.text);
      this.text = after;
      this.open = false;
      this.changed();
    }
  }

  private changed(): void {
    this.versionId += 1;
    this.changes.forEach((listener) => listener(this));
  }
}

const SCHEMA_TYPES: Record<string, string> = { 'input.user.role': 'string' };

/** The editing half of App.tsx over one document. */
export function EditingDesigner({
  connection,
  bridge,
  driver,
  schema,
}: {
  connection: LspConnection;
  bridge: EditorBridge;
  driver: MutableRefObject<CanvasDndDriver | undefined>;
  schema: string[];
}) {
  const blockModel = useBlockModel(connection, ROLES_URI);
  const selection = useCanvasSelection(bridge, ROLES_URI, blockModel.model);
  const blockIndex = useMemo(() => indexBlocks(blockModel.model), [blockModel.model]);
  const editorDocument = useCallback((target: string) => bridge.document(target), [bridge]);
  const edits = useBlockEdits(connection, ROLES_URI, editorDocument, blockModel.model, blockModel.reload);
  const editable = blockModel.model !== undefined && !isModuleStale(blockModel.model);
  const roots = schema.map((path) => ({ path, type: SCHEMA_TYPES[path] ?? 'any', children: [] }));
  return (
    <CanvasDndProvider headless driverRef={driver} onDrop={edits.drop} check={edits.check}>
      <Palette enabled={editable} onInsertRule={(rule) => edits.submit(insertRuleEdit(rule, blockModel.model), RULE_LIST_ANCHOR)} />
      <SchemaTree roots={roots} />
      <BlockCanvas
        model={blockModel.model}
        error={blockModel.error}
        selectedId={selection.selectedId}
        onSelect={selection.select}
        onEditInText={selection.editInText}
        busy={edits.state.busy}
        feedback={edits.state.feedback}
      />
      <Inspector
        model={blockModel.model}
        entry={selection.selectedId === undefined ? undefined : blockIndex.get(selection.selectedId)}
        onEditInText={selection.editInText}
        onEdit={edits.submit}
        busy={edits.state.busy}
        feedback={edits.state.feedback}
      />
    </CanvasDndProvider>
  );
}
