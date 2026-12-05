// E2E-P8-08 selection syncs both ways, but not through code or stale rules: the production wiring of App.tsx
// (EditorBridge -> useCanvasSelection -> BlockCanvas) over a mocked Monaco code editor holding roles.rego. The spec
// plays the scenario's actions in order (Monaco cursor moves, canvas clicks, model refreshes) and records, after each,
// which canvas blocks are selected and exactly what the canvas asked Monaco to do.
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { it } from 'vitest';
import { EditorBridge } from '../../editor/editorBridge';
import type { BlockId, Position, StaleScope } from '../../lsp/protocol';
import { input, record } from './harness';
import { Designer, MockCodeEditor, selectedIn } from './designer-wiring';
import { contains, offsetOf, positionAt, rolesModel, walk } from './roles-fixture';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

type Action =
  | { type: 'move'; text: string }
  | { type: 'click'; id: BlockId }
  | { type: 'refresh'; staleScope: StaleScope; staleRuleIds: BlockId[] };

interface Input {
  actions: Action[];
}

it('selection sync', () => {
  const data = input<Input>();
  let model = rolesModel();
  const editor = new MockCodeEditor();
  const bridge = new EditorBridge();
  bridge.attach(editor);

  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  // Computed from the QA fixture walk, never from the designer's own index, so the spec checks the designer.
  const blocksAt = (position: Position) => walk(model).blocks.filter((block) => contains(block.range, position));
  try {
    act(() => root.render(<Designer bridge={bridge} model={model} />));
    const initiallySelected = selectedIn(container).selected;
    editor.takeCalls();

    const actions = data.actions.map((action) => {
      switch (action.type) {
        case 'move': {
          // Inside the snippet, not on its first character, so no neighbouring range's end-inclusive edge can claim it.
          const offset = offsetOf(action.text) + Math.floor(action.text.length / 2);
          let monaco: unknown;
          act(() => {
            monaco = editor.typeCaretAt(offset);
          });
          const lsp = positionAt(offset);
          const under = blocksAt(lsp);
          return {
            ...action,
            monaco,
            lsp,
            containingRules: under.filter((block) => block.isRule).map((block) => block.id),
            containingBlocks: under.map((block) => block.id),
            ...selectedIn(container),
            editorCalls: editor.takeCalls(),
          };
        }
        case 'click': {
          const node = container.querySelector<HTMLElement>(`[data-block-id="${action.id}"]`);
          const block = walk(model).blocks.find((candidate) => candidate.id === action.id);
          if (node === null || block === undefined) {
            throw new Error(`Block ${action.id} is not rendered.`);
          }

          act(() => node.click());
          const cursor = editor.getPosition();
          const cursorLsp = cursor === null ? null : { line: cursor.lineNumber - 1, character: cursor.column - 1 };
          return {
            ...action,
            blockRange: block.range,
            cursorAfter: cursor,
            blocksAtCursor: cursorLsp === null ? [] : blocksAt(cursorLsp).map((candidate) => candidate.id),
            ...selectedIn(container),
            editorCalls: editor.takeCalls(),
          };
        }
        case 'refresh': {
          model = rolesModel({
            version: model.version + 1,
            staleScope: action.staleScope,
            staleRuleIds: action.staleRuleIds,
            stale: action.staleScope !== 'none',
          });
          const next = model;
          act(() => root.render(<Designer bridge={bridge} model={next} />));
          return {
            ...action,
            staleRules: [...container.querySelectorAll('[data-stale]')].map((node) => node.getAttribute('data-block-id')),
            ...selectedIn(container),
            editorCalls: editor.takeCalls(),
          };
        }
      }
    });

    record({ initiallySelected, actions });
  } finally {
    act(() => root.unmount());
    container.remove();
    bridge.dispose();
  }
});