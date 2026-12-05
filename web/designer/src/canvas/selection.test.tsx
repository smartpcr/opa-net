import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { type CodeEditorLike, EditorBridge, type MonacoPosition } from '../editor/editorBridge';
import type { ModuleModel } from '../lsp/protocol';
import { everyKindModel, FIXTURE_URI } from '../test/moduleModels';
import { BlockCanvas } from './BlockCanvas';
import { blockIdAt } from './model';
import { useCanvasSelection } from './useCanvasSelection';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

/** A Monaco code editor over one model: moving the cursor (by the user or by setSelection) fires cursor listeners. */
class FakeEditor implements CodeEditorLike {
  private position: MonacoPosition | null = null;
  private readonly listeners = new Set<(event: { position: MonacoPosition }) => void>();
  readonly model = { uri: { toString: () => FIXTURE_URI } };
  readonly setSelection = vi.fn((selection: { startLineNumber: number; startColumn: number }) =>
    this.moveTo(selection.startLineNumber, selection.startColumn),
  );
  readonly revealRangeInCenterIfOutsideViewport = vi.fn();
  readonly focus = vi.fn();

  getModel = () => this.model;
  getPosition = () => this.position;
  onDidChangeCursorPosition = (listener: (event: { position: MonacoPosition }) => void) => {
    this.listeners.add(listener);
    return { dispose: () => this.listeners.delete(listener) };
  };

  /** Moves the cursor to a 1-based Monaco position. */
  moveTo(lineNumber: number, column: number): void {
    const position = { lineNumber, column };
    this.position = position;
    this.listeners.forEach((listener) => listener({ position }));
  }
}

function Harness({ bridge, model }: { bridge: EditorBridge; model: ModuleModel | undefined }) {
  const selection = useCanvasSelection(bridge, FIXTURE_URI, model);
  return (
    <BlockCanvas
      model={model}
      selectedId={selection.selectedId}
      onSelect={selection.select}
      onEditInText={selection.editInText}
    />
  );
}

describe('canvas selection sync', () => {
  let container: HTMLDivElement;
  let root: Root;
  let editor: FakeEditor;
  let bridge: EditorBridge;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    editor = new FakeEditor();
    bridge = new EditorBridge();
    bridge.attach(editor);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    bridge.dispose();
  });

  const selected = () => [...container.querySelectorAll('[data-selected="true"]')].map((node) => node.getAttribute('data-block-id'));
  const block = (id: string) => container.querySelector<HTMLElement>(`[data-block-id="${id}"]`);

  it('selects the block under the Monaco cursor in a fresh rule, and nothing inside a code or stale rule', () => {
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel({ staleScope: 'rules', staleRuleIds: ['r2'], stale: true })} />));

    // LSP (3, 5) is inside allow's first compare b2.
    act(() => editor.moveTo(4, 6));
    expect(selected()).toEqual(['b2']);

    // Inside the `code` rule `labels` (r7, lines 29-32): nothing is selected.
    act(() => editor.moveTo(31, 3));
    expect(selected()).toEqual([]);

    act(() => editor.moveTo(10, 8));
    expect(selected()).toEqual(['b10']);

    // Inside the stale rule max_age (r2): nothing is selected.
    act(() => editor.moveTo(17, 5));
    expect(selected()).toEqual([]);

    // Inside a `code` condition of a fresh rule, the nearest modelled ancestor is selected instead.
    act(() => editor.moveTo(13, 10));
    expect(selected()).toEqual(['b1']);
  });

  it('reveals a clicked fresh block in Monaco without re-selecting from the resulting cursor move', () => {
    const model = everyKindModel({ staleScope: 'rules', staleRuleIds: ['r2'], stale: true });
    act(() => root.render(<Harness bridge={bridge} model={model} />));

    act(() => block('b15')?.click());
    expect(editor.setSelection).toHaveBeenCalledExactlyOnceWith({ startLineNumber: 20, startColumn: 3, endLineNumber: 20, endColumn: 31 });
    expect(editor.revealRangeInCenterIfOutsideViewport).toHaveBeenCalledTimes(1);
    // The reveal put the cursor at the group's start, which is also inside its first child b16; the selection stays
    // on the clicked group.
    expect(blockIdAt(model, { line: 19, character: 2 })).toBe('b16');
    expect(selected()).toEqual(['b15']);

    // Clicking a stale rule or a code rule selects it (for the inspector) but never moves Monaco.
    act(() => block('b14')?.click());
    act(() => block('r7')?.click());
    expect(selected()).toEqual(['r7']);
    expect(editor.setSelection).toHaveBeenCalledTimes(1);

    // "Edit in text editor" on the code card is the explicit way to reach its text.
    act(() => block('r7')?.querySelector<HTMLButtonElement>('.code-edit')?.click());
    expect(editor.setSelection).toHaveBeenLastCalledWith({ startLineNumber: 30, startColumn: 1, endLineNumber: 33, endColumn: 2 });
    expect(editor.focus).toHaveBeenCalledTimes(1);
  });

  it('only scrolls to a code card in a stale rule or a stale module, without selecting its untrusted range or focusing', () => {
    // r7 (the `code` rule) is stale: its cached range may now cover unrelated text.
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel({ staleScope: 'rules', staleRuleIds: ['r7'], stale: true })} />));
    act(() => block('r7')?.querySelector<HTMLButtonElement>('.code-edit')?.click());
    expect(editor.setSelection).toHaveBeenCalledExactlyOnceWith({ startLineNumber: 30, startColumn: 1, endLineNumber: 30, endColumn: 1 });
    expect(editor.revealRangeInCenterIfOutsideViewport).toHaveBeenCalledTimes(1);
    expect(editor.focus).not.toHaveBeenCalled();

    // A `code` condition (b12) inside a rule that is stale because the whole module is.
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel({ version: 4, staleScope: 'module', stale: true })} />));
    act(() => block('b12')?.querySelector<HTMLButtonElement>('.code-edit')?.click());
    expect(editor.setSelection).toHaveBeenLastCalledWith({ startLineNumber: 13, startColumn: 3, endLineNumber: 13, endColumn: 3 });
    expect(editor.focus).not.toHaveBeenCalled();

    // The same condition in a fresh rule selects its whole range and focuses Monaco.
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel({ version: 5 })} />));
    act(() => block('b12')?.querySelector<HTMLButtonElement>('.code-edit')?.click());
    expect(editor.setSelection).toHaveBeenLastCalledWith({ startLineNumber: 13, startColumn: 3, endLineNumber: 13, endColumn: 37 });
    expect(editor.focus).toHaveBeenCalledTimes(1);
  });

  it('maps a cursor that moved before the first model once the model arrives, and remaps it on refresh', () => {
    act(() => root.render(<Harness bridge={bridge} model={undefined} />));
    // LSP (3, 5) is inside allow's first compare b2.
    act(() => editor.moveTo(4, 6));
    expect(selected()).toEqual([]);

    act(() => root.render(<Harness bridge={bridge} model={everyKindModel()} />));
    expect(selected()).toEqual(['b2']);

    // A refresh that makes the rule under the cursor stale drops the selection; a fresh one brings it back.
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel({ version: 2, staleScope: 'rules', staleRuleIds: ['r1'], stale: true })} />));
    expect(selected()).toEqual([]);
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel({ version: 3 })} />));
    expect(selected()).toEqual(['b2']);
  });

  it('keeps a canvas-click selection across refreshes while its id survives', () => {
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel()} />));
    act(() => block('b15')?.click());
    expect(selected()).toEqual(['b15']);

    // The reveal left the cursor inside b16, but the refresh keeps the clicked group selected.
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel({ version: 2 })} />));
    expect(selected()).toEqual(['b15']);

    const withoutDeny = everyKindModel({ version: 3 });
    withoutDeny.rules = withoutDeny.rules.filter((rule) => rule.id !== 'r3');
    act(() => root.render(<Harness bridge={bridge} model={withoutDeny} />));
    expect(selected()).toEqual([]);

    // A later cursor move takes over again.
    act(() => editor.moveTo(4, 6));
    expect(selected()).toEqual(['b2']);
  });

  it('never lets a stale rule cached range shadow a fresh rule under the cursor', () => {
    // r2 (stale) comes before r3 in the module; its last-good range still spans lines that now hold r3.
    const model = everyKindModel({ staleScope: 'rules', staleRuleIds: ['r2'], stale: true });
    model.rules = model.rules.map((rule) => (rule.id === 'r2' ? { ...rule, range: { start: { line: 14, character: 0 }, end: { line: 21, character: 1 } } } : rule));
    expect(blockIdAt(model, { line: 19, character: 8 })).toBe('b16');

    act(() => root.render(<Harness bridge={bridge} model={model} />));
    act(() => editor.moveTo(20, 9));
    expect(selected()).toEqual(['b16']);
  });

  it('ignores cursor moves in another document', () => {
    act(() => root.render(<Harness bridge={bridge} model={everyKindModel()} />));
    const other = new FakeEditor();
    (other.model as { uri: { toString(): string } }).uri = { toString: () => 'file:///workspaces/w/other.rego' };
    bridge.attach(other);
    act(() => other.moveTo(4, 6));
    expect(selected()).toEqual([]);
    expect(blockIdAt(everyKindModel(), { line: 3, character: 5 })).toBe('b2');
  });
});
