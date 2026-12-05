// E2E-P8-05 / -06 / -07: renders the QA roles.rego `ModuleModel` with the real BlockCanvas in jsdom, at the staleness
// the scenario sets, and records a DOM census of every block (its node, drag handles, drop targets, stale badge, code
// card text) for the Reqnroll steps to assert. When the scenario wires the canvas to a mocked Monaco editor, it then
// clicks "Edit in text editor" on each code card through the production wiring and records what reached Monaco.
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { it } from 'vitest';
import { BlockCanvas } from '../../canvas/BlockCanvas';
import { EditorBridge } from '../../editor/editorBridge';
import type { BlockId, ModuleModel, StaleScope } from '../../lsp/protocol';
import { Designer, MockCodeEditor, selectedIn } from './designer-wiring';
import { input, record } from './harness';
import { rolesModel, walk, type WalkedBlock } from './roles-fixture';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

interface Input {
  staleScope: StaleScope;
  staleRuleIds: BlockId[];
  /** Click "Edit in text editor" on each code card of the canvas wired to a mocked Monaco editor. */
  editInText?: boolean;
}

/** Clicks each code card's "Edit in text editor" in turn, in a freshly wired canvas, and records what reached Monaco. */
function clickEditInText(model: ModuleModel, codeBlocks: WalkedBlock[]) {
  const editor = new MockCodeEditor();
  const bridge = new EditorBridge();
  bridge.attach(editor);
  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  try {
    act(() => root.render(<Designer bridge={bridge} model={model} />));
    editor.takeCalls();
    return codeBlocks.map((block) => {
      const button = container.querySelector<HTMLButtonElement>(`[data-block-id="${block.id}"] [data-code-card] button`);
      if (button === null) {
        throw new Error(`Code block ${block.id} has no "Edit in text editor" button.`);
      }

      act(() => button.click());
      return { id: block.id, range: block.range, buttonText: button.textContent, ...selectedIn(container), editorCalls: editor.takeCalls() };
    });
  } finally {
    act(() => root.unmount());
    container.remove();
    bridge.dispose();
  }
}

/** The nearest enclosing block node of `element` (itself included). */
function ownerBlock(element: Element): Element | null {
  return element.closest('[data-block-id]');
}

it('canvas render', () => {
  const data = input<Input>();
  const model = rolesModel({ staleScope: data.staleScope, staleRuleIds: data.staleRuleIds, stale: data.staleScope !== 'none' });
  const { blocks, operandKinds } = walk(model);

  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  try {
    act(() => root.render(<BlockCanvas model={model} />));
    const canvas = container.querySelector('[data-canvas]');

    const census = blocks.map((block) => {
      const nodes = [...container.querySelectorAll(`[data-block-id="${block.id}"]`)];
      const node = nodes[0];
      const subtree = (selector: string) => (node === undefined ? 0 : node.querySelectorAll(selector).length + (node.matches(selector) ? 1 : 0));
      const own = (selector: string) =>
        node === undefined ? 0 : [...node.querySelectorAll(selector)].filter((element) => ownerBlock(element) === node).length;
      const codeText = node?.querySelector('[data-code-card] pre');
      const badge = node?.querySelector(':scope > header [data-stale-badge]');
      return {
        ...block,
        nodes: nodes.length,
        domKind: node?.getAttribute('data-block-kind') ?? null,
        ownDragHandles: own('[data-drag-handle]'),
        subtreeDragHandles: subtree('[data-drag-handle]'),
        dropTarget: node?.hasAttribute('data-drop-target') ?? false,
        subtreeDropTargets: subtree('[data-drop-target]'),
        draggable: node?.getAttribute('draggable') ?? null,
        ariaReadonly: node?.getAttribute('aria-readonly') ?? null,
        dataStale: node?.hasAttribute('data-stale') ?? false,
        greyed: node?.classList.contains('rule-stale') ?? false,
        staleBadge: badge?.textContent ?? null,
        codeCardText: codeText?.textContent ?? null,
        codeCardActions: block.text === null || node === undefined
          ? []
          : [...node.querySelectorAll('[data-code-card] button')].map((button) => button.textContent ?? ''),
      };
    });

    record({
      staleScope: data.staleScope,
      ruleKinds: [...new Set(blocks.filter((block) => block.isRule).map((block) => block.kind))],
      conditionKinds: [...new Set(blocks.filter((block) => !block.isRule).map((block) => block.kind))],
      operandKinds,
      renderedOperandKinds: [...new Set([...container.querySelectorAll('[data-operand-kind]')].map((node) => node.getAttribute('data-operand-kind')))],
      emptySlots: [...container.querySelectorAll('[data-operand-kind="empty"]')].map((node) => node.textContent),
      canvas: {
        present: canvas !== null,
        staleScope: canvas?.getAttribute('data-stale-scope') ?? null,
        ariaReadonly: canvas?.getAttribute('aria-readonly') ?? null,
        banners: [...container.querySelectorAll('[data-read-only-banner]')].map((node) => ({
          text: node.textContent,
          role: node.getAttribute('role'),
        })),
        dragHandles: container.querySelectorAll('[data-drag-handle]').length,
        dropTargets: container.querySelectorAll('[data-drop-target]').length,
        draggables: container.querySelectorAll('[draggable="true"]').length,
      },
      blocks: census,
      editInText: data.editInText === true ? clickEditInText(model, blocks.filter((block) => block.text !== null)) : null,
    });
  } finally {
    act(() => root.unmount());
    container.remove();
  }
});
