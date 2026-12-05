// E2E-P8-09..14 canvas editing: plays the scenario's actions (FORGE_E2E_INPUT) against the real editing wiring and the
// real LspConnection over a fake LSP server, and records a snapshot of the wire, the editor model and the canvas
// after every action. The Reqnroll steps assert the snapshots.
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, expect, it, vi } from 'vitest';
import type { CanvasDndDriver } from '../../canvas/dnd/CanvasDnd';
import { EditorBridge } from '../../editor/editorBridge';
import { LspConnection } from '../../lsp/connection';
import { EditingDesigner, FakeLspServer, FakeTextModel, snippetRange } from './editing-wiring';
import { FakeWebSocket, input, record } from './harness';
import { ROLES_TEXT, ROLES_URI } from './roles-fixture';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// dnd-kit observes element geometry; jsdom has no layout, so the observers are inert and drags are driven by dnd id.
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

type Reply =
  | { kind: 'applied'; version: number; edits: { replace: string; with: string }[] }
  | { kind: 'rejected'; version: number; code: string; reason: string };

type Action =
  | { do: 'drag'; source: string; target: string }
  | { do: 'hover'; source: string; target: string }
  | { do: 'release' }
  | { do: 'type'; after: string; text: string }
  | { do: 'reply'; request: number; reply: Reply }
  | { do: 'replyError'; request: number; code: number; message: string }
  | { do: 'select'; block: string }
  | { do: 'groupKind'; kind: string }
  | { do: 'undo' }
  | { do: 'redo' }
  | { do: 'idle'; ms: number };

interface Input {
  editorVersion: number;
  schema: string[];
  actions: Action[];
}

const settle = (ms = 50) => new Promise((resolve) => setTimeout(resolve, ms));

afterEach(() => {
  FakeWebSocket.opened.length = 0;
});

it('canvas editing', async () => {
  const data = input<Input>();
  let server: FakeLspServer | undefined;
  const connection = new LspConnection({
    url: 'ws://designer.test/lsp',
    initializeParams: () => ({}),
    documents: () => [],
    socketFactory: (url) => (server = new FakeLspServer(url)),
  });
  const started = connection.start();
  expect(server).toBeDefined();
  const lsp = server!;
  lsp.serverOpen();
  await started;

  // The editor opened roles.rego; the language client sends didOpen and a didChange for every model change.
  const model = new FakeTextModel(ROLES_TEXT, data.editorVersion);
  connection.sendNotification('textDocument/didOpen', {
    textDocument: { uri: ROLES_URI, languageId: 'rego', version: model.getVersionId(), text: model.getValue() },
  });
  model.changes.add((changed) =>
    connection.sendNotification('textDocument/didChange', {
      textDocument: { uri: ROLES_URI, version: changed.getVersionId() },
      contentChanges: [{ text: changed.getValue() }],
    }),
  );

  const bridge = new EditorBridge();
  bridge.attach({
    getModel: () => model,
    getPosition: () => null,
    onDidChangeCursorPosition: () => ({ dispose() {} }),
    setSelection() {},
    revealRangeInCenterIfOutsideViewport() {},
    focus() {},
  });

  const container = document.createElement('div');
  document.body.append(container);
  const root = createRoot(container);
  const driver: { current: CanvasDndDriver | undefined } = { current: undefined };

  const snapshot = (action: string) => {
    const canvas = container.querySelector('[data-canvas]');
    const owner = (node: Element) => node.closest('[data-block-id]')?.getAttribute('data-block-id') ?? null;
    return {
      action,
      edits: lsp.edits(),
      blockModelFetches: lsp.count('rego/blockModel'),
      text: model.getValue(),
      version: model.getVersionId(),
      canvas: {
        present: canvas !== null,
        modelVersion: canvas?.getAttribute('data-version') ?? null,
        dataBusy: canvas?.hasAttribute('data-busy') ?? false,
        ariaBusy: canvas?.getAttribute('aria-busy') ?? null,
        busyClass: canvas?.classList.contains('canvas-busy') ?? false,
      },
      feedback: [...container.querySelectorAll('[data-edit-feedback]')].map((node) => ({
        block: owner(node),
        slot: node.closest('[data-operand-slot]')?.getAttribute('data-operand-slot') ?? null,
        inInspector: node.closest('[data-inspector-editor]') !== null,
        code: node.getAttribute('data-edit-feedback'),
        text: node.textContent,
      })),
      verdicts: [...container.querySelectorAll('[data-drop-verdict]')].map((node) => ({
        block: owner(node),
        zone: node.getAttribute('data-drop-zone'),
        verdict: node.getAttribute('data-drop-verdict'),
        title: node.getAttribute('title'),
        reason: node.querySelector(':scope > [data-drop-reason]')?.textContent ?? null,
      })),
      inspected: container.querySelector('[data-inspected-block]')?.getAttribute('data-inspected-block') ?? null,
    };
  };

  try {
    await act(async () => {
      root.render(<EditingDesigner connection={connection} bridge={bridge} driver={driver} schema={data.schema} />);
      await settle();
    });
    await vi.waitFor(() => expect(container.querySelector('[data-canvas]')).not.toBeNull());
    expect(driver.current, 'the dnd driver is mounted').toBeDefined();
    const steps = [snapshot('rendered')];

    for (const action of data.actions) {
      await act(async () => {
        switch (action.do) {
          case 'drag':
            await driver.current!.hover(action.source, action.target);
            break;
          case 'hover':
            await driver.current!.hover(action.source, action.target);
            break;
          case 'release':
            driver.current!.release();
            break;
          case 'type':
            model.type(action.after, action.text);
            break;
          case 'reply': {
            const reply = action.reply;
            const result =
              reply.kind === 'applied'
                ? { kind: 'applied', version: reply.version, edits: reply.edits.map((e) => ({ range: snippetRange(model.getValue(), e.replace), newText: e.with })) }
                : reply;
            lsp.reply(action.request, { result });
            break;
          }
          case 'replyError':
            lsp.reply(action.request, { error: { code: action.code, message: action.message } });
            break;
          case 'select': {
            const block = container.querySelector<HTMLElement>(`[data-block-id="${action.block}"]`);
            expect(block, `block ${action.block}`).not.toBeNull();
            block!.click();
            break;
          }
          case 'groupKind': {
            const select = container.querySelector<HTMLSelectElement>('[data-edit="group-kind"]');
            expect(select, 'the inspector group-kind editor').not.toBeNull();
            select!.value = action.kind;
            select!.dispatchEvent(new Event('change', { bubbles: true }));
            break;
          }
          case 'undo':
            model.undo();
            break;
          case 'redo':
            model.redo();
            break;
          case 'idle':
            await settle(action.ms);
            break;
        }

        await settle();
      });

      // A drag is a hover followed by a release; the hover snapshot is not needed.
      if (action.do === 'drag') {
        await act(async () => {
          driver.current!.release();
          await settle();
        });
      }

      steps.push(snapshot(action.do));
    }

    record({ uri: ROLES_URI, initialText: ROLES_TEXT, steps, wire: lsp.wire });
  } finally {
    act(() => root.unmount());
    container.remove();
    bridge.dispose();
    connection.dispose();
  }
});
