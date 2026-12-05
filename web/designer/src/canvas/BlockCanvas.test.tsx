import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CODE_CONDITION_TEXT, everyKindModel, LEGACY_TEXT } from '../test/moduleModels';
import { BlockCanvas, EDIT_IN_TEXT_EDITOR, REFRESH_FAILED, STALE_BADGE } from './BlockCanvas';
import { indexBlocks } from './model';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const INTERACTIVE_MARKERS = '[data-drag-handle], [data-drop-target]';

describe('BlockCanvas', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  const block = (id: string) => container.querySelector<HTMLElement>(`[data-block-id="${id}"]`);

  it('keeps the last projection visible behind an alert when a refresh fails, and clears it on the next success', () => {
    const model = everyKindModel();
    act(() => root.render(<BlockCanvas model={model} />));
    expect(container.querySelector('[role="alert"]')).toBeNull();

    act(() => root.render(<BlockCanvas model={model} error="request failed: canvas disabled" />));
    const alert = container.querySelector<HTMLElement>('[data-refresh-error]');
    expect(alert?.getAttribute('role')).toBe('alert');
    expect(alert?.textContent).toBe(`${REFRESH_FAILED} request failed: canvas disabled`);
    expect(container.querySelector('[data-canvas]')?.hasAttribute('data-refresh-failed')).toBe(true);
    expect(block('r1')).not.toBeNull();

    act(() => root.render(<BlockCanvas model={everyKindModel({ version: model.version + 1 })} />));
    expect(container.querySelector('[data-refresh-error]')).toBeNull();
    expect(container.querySelector('[data-canvas]')?.hasAttribute('data-refresh-failed')).toBe(false);
  });

  it('renders every rule, condition and operand kind with a data-block-id node', () => {
    const model = everyKindModel();
    const onEditInText = vi.fn();
    act(() => root.render(<BlockCanvas model={model} onEditInText={onEditInText} />));

    const ids = [...indexBlocks(model).keys()];
    expect(ids).toHaveLength(27);
    for (const id of ids) {
      expect(block(id), id).not.toBeNull();
      expect(container.querySelectorAll(`[data-block-id="${id}"]`), id).toHaveLength(1);
    }

    const kinds = new Set([...container.querySelectorAll('[data-block-kind]')].map((node) => node.getAttribute('data-block-kind')));
    for (const kind of ['boolean', 'value', 'set', 'object', 'function', 'default', 'code']) {
      expect(container.querySelector(`[data-rule][data-block-kind="${kind}"]`), kind).not.toBeNull();
    }
    for (const kind of ['all', 'any', 'none', 'compare', 'call', 'iterate', 'assign', 'code']) {
      expect(kinds.has(kind), kind).toBe(true);
    }

    const operandKinds = [...container.querySelectorAll('[data-operand-kind]')].map((node) => node.getAttribute('data-operand-kind'));
    expect(new Set(operandKinds)).toEqual(new Set(['ref', 'literal', 'call', 'template', 'empty', 'code']));
    expect(block('b10')?.querySelector('[data-operand-kind="empty"]')?.textContent).toBe('empty slot: string');

    // Code rule and code condition: exact text in a monospace card, with "Edit in text editor" revealing the range.
    expect(block('r7')?.querySelector('.code-text')?.textContent).toBe(LEGACY_TEXT);
    expect(block('b12')?.querySelector('.code-text')?.textContent).toBe(CODE_CONDITION_TEXT);
    const edit = block('r7')?.querySelector<HTMLButtonElement>('.code-edit');
    expect(edit?.textContent).toBe(EDIT_IN_TEXT_EDITOR);
    act(() => edit?.click());
    expect(onEditInText).toHaveBeenCalledExactlyOnceWith(model.rules[6]?.range);
  });

  it('greys a stale rule with a badge and no drag or drop markers, while other rules stay interactive', () => {
    const model = everyKindModel({ staleScope: 'rules', staleRuleIds: ['r2'], stale: true });
    act(() => root.render(<BlockCanvas model={model} />));

    const stale = block('r2');
    expect(stale?.classList.contains('rule-stale')).toBe(true);
    expect(stale?.getAttribute('aria-readonly')).toBe('true');
    expect(stale?.querySelector('[data-stale-badge]')?.textContent).toBe(STALE_BADGE);
    expect(stale?.querySelectorAll(INTERACTIVE_MARKERS)).toHaveLength(0);
    expect(stale?.getAttribute('draggable')).not.toBe('true');

    const fresh = block('r1');
    expect(fresh?.getAttribute('aria-readonly')).toBe('false');
    expect(fresh?.querySelector('[data-stale-badge]')).toBeNull();
    expect(fresh?.querySelector(':scope > header [data-drag-handle]')).not.toBeNull();
    expect(block('b1')?.hasAttribute('data-drop-target')).toBe(true);

    // A fresh `code` rule and a `code` condition are read-only too, without being stale.
    expect(block('r7')?.querySelectorAll(INTERACTIVE_MARKERS)).toHaveLength(0);
    expect(block('r7')?.getAttribute('aria-readonly')).toBe('true');
    expect(block('r7')?.querySelector('[data-stale-badge]')).toBeNull();
    expect(block('b12')?.querySelectorAll(INTERACTIVE_MARKERS)).toHaveLength(0);
    expect(container.querySelector('[data-read-only-banner]')).toBeNull();
  });

  it('shows a read-only banner and no drag handle anywhere when staleScope is module', () => {
    const fresh = everyKindModel();
    const model = everyKindModel({
      staleScope: 'module',
      stale: true,
      staleRuleIds: fresh.rules.map((rule) => rule.id),
    });
    act(() => root.render(<BlockCanvas model={model} />));

    const banner = container.querySelector('[data-read-only-banner]');
    expect(banner?.getAttribute('role')).toBe('status');
    expect(banner?.textContent).toContain('Read-only');
    expect(container.querySelectorAll('[data-drag-handle]')).toHaveLength(0);
    expect(container.querySelectorAll('[data-drop-target]')).toHaveLength(0);
    expect(container.querySelectorAll('[data-stale-badge]')).toHaveLength(model.rules.length);
    expect(container.querySelector('[data-canvas]')?.getAttribute('aria-readonly')).toBe('true');
  });
});
