import { act, type MutableRefObject } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { type EditableModelLike, EditorBridge } from '../editor/editorBridge';
import { Inspector } from '../inspector/Inspector';
import { ErrorCodes, RpcError } from '../lsp/jsonrpc';
import type { BlockEditResult, ModuleModel, TextEdit } from '../lsp/protocol';
import { SchemaTree } from '../schema/SchemaTree';
import { everyKindModel, FIXTURE_URI, span } from '../test/moduleModels';
import { BlockCanvas } from './BlockCanvas';
import { APPLY_BLOCK_EDIT_METHOD, BlockEditClient, DOCUMENT_CHANGED_MESSAGE, NOT_SYNCED_MESSAGE, REFETCH_FAILED_MESSAGE } from './blockEditClient';
import { BlockModelSource } from './blockModelSource';
import { type CanvasDndDriver, CanvasDndProvider, DndIds } from './dnd/CanvasDnd';
import { insertRuleEdit, planDrop, RULE_LIST_ANCHOR, scopeReason } from './interactions';
import { indexBlocks } from './model';
import { Palette } from './Palette';
import { useBlockEdits } from './useBlockEdits';
import { useBlockModel } from './useBlockModel';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// dnd-kit observes element geometry; jsdom has no layout, so the observers are inert and the drags are driven by id.
class NoopObserver {
  observe() {}
  unobserve() {}
  disconnect() {}
  takeRecords() {
    return [];
  }
}
const globals = globalThis as Record<string, unknown>;
globals.IntersectionObserver ??= NoopObserver;
globals.ResizeObserver ??= NoopObserver;
(document as { elementFromPoint?: unknown }).elementFromPoint ??= () => null;

const settle = () => new Promise((resolve) => setTimeout(resolve, 50));

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (error: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

/** The mocked LSP connection: `rego/blockModel` answers at once, each `rego/applyBlockEdit` waits for the test. */
class MockLsp {
  model: ModuleModel = everyKindModel();
  /** When set, `rego/blockModel` fails with it. */
  modelError: Error | undefined;
  readonly requests: Array<{ method: string; params: unknown }> = [];
  readonly replies: Array<ReturnType<typeof deferred<BlockEditResult>>> = [];
  readonly whenDocumentSynced = vi.fn((_uri: string, _version: number) => Promise.resolve(true));

  sendRequest = <R,>(method: string, params?: unknown): Promise<R> => {
    this.requests.push({ method, params });
    if (method === 'rego/blockModel') {
      return this.modelError === undefined ? Promise.resolve(this.model as R) : Promise.reject(this.modelError);
    }

    const reply = deferred<BlockEditResult>();
    this.replies.push(reply);
    return reply.promise as Promise<R>;
  };

  onNotification = () => ({ dispose() {} });

  edits = () => this.requests.filter((request) => request.method === APPLY_BLOCK_EDIT_METHOD).map((request) => request.params);
  modelFetches = () => this.requests.filter((request) => request.method === 'rego/blockModel').length;
}

class MockDocument {
  versionId = 7;
  readonly applied: TextEdit[][] = [];
  version = () => this.versionId;
  apply = (edits: readonly TextEdit[]) => {
    this.applied.push([...edits]);
  };
}

function Designer({
  lsp,
  doc,
  driver,
  selectedId,
}: {
  lsp: MockLsp;
  doc: MockDocument;
  driver: MutableRefObject<CanvasDndDriver | undefined>;
  selectedId?: string;
}) {
  const blockModel = useBlockModel(lsp, FIXTURE_URI);
  const edits = useBlockEdits(lsp, FIXTURE_URI, () => doc, blockModel.model, blockModel.reload);
  const entry = selectedId === undefined ? undefined : indexBlocks(blockModel.model).get(selectedId);
  return (
    <CanvasDndProvider headless driverRef={driver} onDrop={edits.drop} check={edits.check}>
      <Palette enabled onInsertRule={(rule) => edits.submit(insertRuleEdit(rule, blockModel.model), RULE_LIST_ANCHOR)} />
      <SchemaTree roots={[{ path: 'input.user.name', type: 'string', children: [] }]} />
      <BlockCanvas model={blockModel.model} busy={edits.state.busy} feedback={edits.state.feedback} />
      <Inspector model={blockModel.model} entry={entry} onEdit={edits.submit} busy={edits.state.busy} feedback={edits.state.feedback} />
    </CanvasDndProvider>
  );
}

const EDIT: TextEdit = { range: span(5, 4, 4), newText: 'x' };

describe('canvas editing', () => {
  let container: HTMLDivElement;
  let root: Root;
  let lsp: MockLsp;
  let doc: MockDocument;
  const driver: MutableRefObject<CanvasDndDriver | undefined> = { current: undefined };

  const render = async (selectedId?: string) => {
    await act(async () => {
      root.render(<Designer lsp={lsp} doc={doc} driver={driver} selectedId={selectedId} />);
      await settle();
    });
  };

  const drag = async (source: string, target: string) => {
    await act(async () => {
      await driver.current?.hover(source, target);
    });
    await act(async () => {
      driver.current?.release();
      await settle();
    });
  };

  const reply = async (index: number, result: BlockEditResult | Error) => {
    await act(async () => {
      if (result instanceof Error) {
        lsp.replies[index]?.reject(result);
      } else {
        lsp.replies[index]?.resolve(result);
      }

      await settle();
    });
  };

  const groupFeedback = (id: string) => container.querySelector(`[data-block-id="${id}"] > [data-edit-feedback]`)?.textContent;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.append(container);
    root = createRoot(container);
    lsp = new MockLsp();
    doc = new MockDocument();
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  const interactions: Array<{ name: string; selectedId?: string; run: () => Promise<void>; expected: object }> = [
    {
      name: 'palette -> group inserts the palette condition',
      run: () => drag(DndIds.palette('compare'), DndIds.groupEnd('b3')),
      expected: { op: 'insert', parent: 'b3', payload: { kind: 'compare', op: '==', left: { kind: 'empty' }, right: { kind: 'empty' } } },
    },
    {
      name: 'schema field -> operand sets a ref operand',
      run: () => drag(DndIds.schema('input.user.name'), DndIds.operand('b10', 'right')),
      expected: { op: 'setOperand', target: 'b10', payload: { slot: 'right', operand: { kind: 'ref', text: 'input.user.name' } } },
    },
    {
      name: 'schema field -> group inserts a compare with an empty right slot before the hovered child',
      run: () => drag(DndIds.schema('input.user.name'), DndIds.block('b7')),
      expected: {
        op: 'insert',
        parent: 'b1',
        index: 2,
        payload: { kind: 'compare', op: '==', left: { kind: 'ref', text: 'input.user.name' }, right: { kind: 'empty' } },
      },
    },
    {
      name: 'block -> group moves the block',
      run: () => drag(DndIds.block('b2'), DndIds.groupEnd('b3')),
      expected: { op: 'move', target: 'b2', parent: 'b3', index: 2, payload: {} },
    },
    {
      name: 'rule -> operand sets a ref to the rule',
      run: () => drag(DndIds.rule('r2'), DndIds.operand('b10', 'right')),
      expected: { op: 'setOperand', target: 'b10', payload: { slot: 'right', operand: { kind: 'ref', text: 'max_age' } } },
    },
    {
      name: 'inspector group kind sets the group kind',
      selectedId: 'b3',
      run: async () => {
        const select = container.querySelector<HTMLSelectElement>('[data-edit="group-kind"]');
        expect(select).not.toBeNull();
        await act(async () => {
          select!.value = 'all';
          select!.dispatchEvent(new Event('change', { bubbles: true }));
          await settle();
        });
      },
      expected: { op: 'setGroupKind', target: 'b3', payload: { kind: 'all', explicitBody: false } },
    },
  ];

  it.each(interactions)('interaction mapping: $name', async ({ selectedId, run, expected }) => {
    await render(selectedId);
    await run();

    expect(lsp.edits()).toEqual([{ uri: FIXTURE_URI, version: 7, ...expected }]);
    expect(lsp.whenDocumentSynced).toHaveBeenCalledWith(FIXTURE_URI, 7);
  });

  it('counts a reorder index among the siblings other than the moved block', () => {
    const model = everyKindModel();
    // b2 (index 0) dropped before b8 (index 3) of the same group lands at index 2 once b2 is taken out.
    expect(planDrop({ kind: 'block', id: 'b2' }, { kind: 'group', groupId: 'b1', index: 3 }, model)).toMatchObject({
      draft: { op: 'move', target: 'b2', parent: 'b1', index: 2 },
    });
    expect(planDrop({ kind: 'block', id: 'b2' }, { kind: 'group', groupId: 'b1', index: 1 }, model)).toEqual({ kind: 'none' });
  });

  it('stale reply discarded: refetches, retries once, then drops the gesture', async () => {
    await render();
    await drag(DndIds.palette('compare'), DndIds.groupEnd('b3'));
    const fetches = lsp.modelFetches();

    doc.versionId = 8; // the user typed before the reply arrived
    await reply(0, { kind: 'applied', version: 7, edits: [EDIT] });

    expect(doc.applied).toEqual([]);
    expect(lsp.modelFetches()).toBe(fetches + 1);
    expect(lsp.edits()).toHaveLength(2);
    expect(lsp.edits()[1]).toMatchObject({ version: 8, op: 'insert', parent: 'b3' });

    doc.versionId = 9;
    await reply(1, { kind: 'applied', version: 8, edits: [EDIT] });

    expect(doc.applied).toEqual([]);
    expect(lsp.edits()).toHaveLength(2);
    expect(groupFeedback('b3')).toBe(DOCUMENT_CHANGED_MESSAGE);
    expect(container.querySelector('[data-canvas]')?.hasAttribute('data-busy')).toBe(false);
  });

  it('retries once on -32801 and applies the matching reply', async () => {
    await render();
    await drag(DndIds.palette('compare'), DndIds.groupEnd('b3'));
    await reply(0, new RpcError({ code: ErrorCodes.ContentModified, message: 'content modified' }));

    expect(lsp.edits()).toHaveLength(2);
    await reply(1, { kind: 'applied', version: 7, edits: [EDIT] });
    expect(doc.applied).toEqual([[EDIT]]);
  });

  it('one edit in flight: a second drop sends nothing and the canvas shows busy', async () => {
    await render();
    await drag(DndIds.palette('compare'), DndIds.groupEnd('b3'));
    const canvas = container.querySelector('[data-canvas]');
    expect(canvas?.hasAttribute('data-busy')).toBe(true);
    expect(canvas?.getAttribute('aria-busy')).toBe('true');
    expect(canvas?.classList.contains('canvas-busy')).toBe(true);

    await drag(DndIds.schema('input.user.name'), DndIds.operand('b10', 'right'));

    expect(lsp.edits()).toHaveLength(1);
    await reply(0, { kind: 'applied', version: 7, edits: [EDIT] });
    expect(canvas?.hasAttribute('data-busy')).toBe(false);
  });

  it('rejection shown, not retried; hover pre-validated it with the scope rules', async () => {
    await render();
    const reason = scopeReason('any');
    await act(async () => {
      await driver.current?.hover(DndIds.palette('some'), DndIds.groupEnd('b3'));
    });
    const zone = container.querySelector('[data-block-id="b3"] > ol > [data-drop-zone="group"]');
    expect(zone?.getAttribute('data-drop-verdict')).toBe('blocked');
    expect(zone?.textContent).toBe(reason);
    await act(async () => {
      driver.current?.release();
      await settle();
    });

    // The server is authoritative (S5): the drop is still sent.
    expect(lsp.edits()).toHaveLength(1);
    await reply(0, { kind: 'rejected', version: 7, code: 'scope_binding_in_operand', reason });

    expect(groupFeedback('b3')).toBe(reason);
    expect(container.querySelector('[data-edit-feedback="scope_binding_in_operand"]')).not.toBeNull();
    expect(doc.applied).toEqual([]);
    await act(settle);
    expect(lsp.edits()).toHaveLength(1);
  });

  it('waits for didChange to be flushed before sending the edit', async () => {
    const synced = deferred<boolean>();
    lsp.whenDocumentSynced.mockReturnValueOnce(synced.promise);
    await render();
    await drag(DndIds.palette('compare'), DndIds.groupEnd('b3'));

    expect(lsp.edits()).toEqual([]);
    expect(container.querySelector('[data-canvas]')?.hasAttribute('data-busy')).toBe(true);
    await act(async () => {
      synced.resolve(true);
      await settle();
    });
    expect(lsp.edits()).toHaveLength(1);
  });

  it('sends nothing and says so when didChange could not be flushed', async () => {
    lsp.whenDocumentSynced.mockResolvedValueOnce(false);
    await render();
    await drag(DndIds.palette('compare'), DndIds.groupEnd('b3'));

    expect(lsp.edits()).toEqual([]);
    expect(doc.applied).toEqual([]);
    expect(groupFeedback('b3')).toBe(NOT_SYNCED_MESSAGE);
    expect(container.querySelector('[data-canvas]')?.hasAttribute('data-busy')).toBe(false);
  });

  it('stops without retrying when the refetch after a stale reply fails', async () => {
    await render();
    await drag(DndIds.palette('compare'), DndIds.groupEnd('b3'));
    lsp.modelError = new Error('host unavailable');
    doc.versionId = 8;
    await reply(0, { kind: 'applied', version: 7, edits: [EDIT] });

    expect(lsp.edits()).toHaveLength(1);
    expect(doc.applied).toEqual([]);
    expect(groupFeedback('b3')).toBe(`${REFETCH_FAILED_MESSAGE} (host unavailable)`);
  });

  it('palette rule click inserts one rule with a fresh name; a rejection shows on the rule list', async () => {
    await render();
    await act(async () => {
      container.querySelector<HTMLButtonElement>('[data-palette-rule="boolean"] button')?.click();
      await settle();
    });

    expect(lsp.edits()).toEqual([{ uri: FIXTURE_URI, version: 7, op: 'insertRule', payload: { kind: 'boolean', name: 'new_rule' } }]);
    await reply(0, { kind: 'rejected', version: 7, code: 'would_break_syntax', reason: 'No rule list here.' });
    expect(container.querySelector('[data-drop-zone="rules"] [data-edit-feedback]')?.textContent).toBe('No rule list here.');
    expect(lsp.edits()).toHaveLength(1);
  });

  it('inspector wrap sends one wrapInGroup for the block and its next sibling; a rejection shows in the inspector', async () => {
    await render('b2');
    await act(async () => {
      container.querySelector<HTMLButtonElement>('[data-edit="wrap-any"]')?.click();
      await settle();
    });

    expect(lsp.edits()).toEqual([
      { uri: FIXTURE_URI, version: 7, op: 'wrapInGroup', target: 'b2', payload: { ids: ['b2', 'b3'], groupKind: 'any', explicitBody: false } },
    ]);
    await reply(0, { kind: 'rejected', version: 7, code: 'unmodelled_target', reason: 'Cannot wrap these blocks.' });
    expect(container.querySelector('fieldset [data-edit-feedback]')?.textContent).toBe('Cannot wrap these blocks.');
    expect(doc.applied).toEqual([]);
    expect(lsp.edits()).toHaveLength(1);
  });
});

describe('BlockModelSource.reload', () => {
  it('rejects and records the error instead of returning the old projection', async () => {
    const lsp = new MockLsp();
    const source = new BlockModelSource(lsp, FIXTURE_URI);
    await expect(source.reload()).resolves.toEqual(lsp.model);
    lsp.modelError = new Error('boom');

    await expect(source.reload()).rejects.toThrow('boom');
    expect(source.getSnapshot().error).toBe('boom');
  });
});

/** A Monaco text model mock with Monaco's undo grouping: edits join the open stack element until `pushStackElement`. */
class FakeTextModel implements EditableModelLike {
  readonly uri = { toString: () => FIXTURE_URI };
  private versionId = 1;
  private readonly stack: string[] = [];
  private open = false;

  constructor(public text: string) {}

  getVersionId = () => this.versionId;

  pushStackElement = () => {
    this.open = false;
  };

  pushEditOperations: EditableModelLike['pushEditOperations'] = (_before, operations) => {
    if (!this.open) {
      this.stack.push(this.text);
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

    this.versionId++;
    return null;
  };

  /** A keystroke: joins the open element like Monaco's typing does. */
  type(line: number, character: number, text: string) {
    this.pushEditOperations([], [{ range: { startLineNumber: line, startColumn: character, endLineNumber: line, endColumn: character }, text }], () => null);
  }

  undo() {
    const before = this.stack.pop();
    if (before !== undefined) {
      this.text = before;
      this.open = false;
      this.versionId++;
    }
  }
}

describe('one undo stop', () => {
  it('undoes a reply of three TextEdits with one Monaco undo', async () => {
    const model = new FakeTextModel('package authz\n\nallow if {\n  input.a == 1\n}\n');
    model.type(1, 14, ' '); // typing in progress: its undo group is still open
    const bridge = new EditorBridge();
    bridge.attach({
      getModel: () => model,
      getPosition: () => null,
      onDidChangeCursorPosition: () => ({ dispose() {} }),
      setSelection() {},
      revealRangeInCenterIfOutsideViewport() {},
      focus() {},
    });
    const before = model.text;
    const edits: TextEdit[] = [
      { range: span(2, 0, 0), newText: 'default allow := false\n\n' },
      { range: span(3, 2, 9), newText: 'input.user' },
      { range: span(3, 13, 14), newText: '2' },
    ];
    const connection = {
      sendRequest: vi.fn((_method: string, params?: unknown) =>
        Promise.resolve({ kind: 'applied', version: (params as { version: number }).version, edits }),
      ) as unknown as <R>(method: string, params?: unknown) => Promise<R>,
    };
    const client = new BlockEditClient({
      uri: FIXTURE_URI,
      connection,
      document: () => bridge.document(FIXTURE_URI),
      flush: () => Promise.resolve(true),
      refetchModel: () => Promise.resolve(undefined),
    });

    expect(await client.submit({ op: 'setOperator', target: 'b2', payload: { op: '==' } }, 'block:b2')).toEqual({ kind: 'applied' });
    expect(model.text).toBe('package authz \n\ndefault allow := false\n\nallow if {\n  input.user == 2\n}\n');

    model.undo();
    expect(model.text).toBe(before);
  });
});
