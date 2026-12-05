import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { findEmptySlot } from '../canvas/interactions';
import { indexBlocks } from '../canvas/model';
import { everyKindModel, LEGACY_TEXT } from '../test/moduleModels';
import { Inspector } from './Inspector';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('Inspector', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    root = createRoot(container);
  });
  afterEach(() => act(() => root.unmount()));

  const rows = () =>
    Object.fromEntries(
      [...container.querySelectorAll('.inspector-row')].map((row) => [row.querySelector('dt')?.textContent, row.querySelector('dd')?.textContent]),
    );

  it('shows a compare block operator, operands and types read-only', () => {
    const model = everyKindModel();
    act(() => root.render(<Inspector model={model} entry={indexBlocks(model).get('b10')} />));

    expect(rows()).toMatchObject({
      Kind: 'compare',
      Operator: '!=',
      Left: 't',
      'Left kind': 'ref',
      Right: 'empty slot: string',
      'Right kind': 'empty',
      'Right expected type': 'string',
    });
    expect(container.querySelector('input, select, textarea')).toBeNull();

    act(() => root.render(<Inspector model={model} entry={indexBlocks(model).get('b2')} />));
    expect(rows()).toMatchObject({ Operator: '==', Left: 'input.user.role', 'Left type': 'string', 'Right type': 'string' });
  });

  it('edits operator and operands, and focuses the empty slot an "Empty slot" diagnostic points at', () => {
    const model = everyKindModel();
    const onEdit = vi.fn();
    const slot = findEmptySlot(model, { line: 9, character: 12 });
    expect(slot).toEqual({ blockId: 'b10', slot: 'right' });
    document.body.append(container);
    act(() =>
      root.render(<Inspector model={model} entry={indexBlocks(model).get('b10')} onEdit={onEdit} focusSlot={{ ...slot!, nonce: 1 }} />),
    );

    const input = container.querySelector<HTMLInputElement>('[data-slot-input="right"]');
    expect(document.activeElement).toBe(input);
    input!.value = '"prod"';
    act(() => container.querySelector<HTMLButtonElement>('[data-slot-apply="right"]')?.click());
    expect(onEdit).toHaveBeenLastCalledWith(
      { op: 'setOperand', target: 'b10', payload: { slot: 'right', operand: { kind: 'literal', text: '"prod"' } } },
      'operand:b10:right',
    );

    const operator = container.querySelector<HTMLSelectElement>('[data-edit="operator"]');
    act(() => {
      operator!.value = '==';
      operator!.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(onEdit).toHaveBeenLastCalledWith({ op: 'setOperator', target: 'b10', payload: { op: '==' } }, 'block:b10');
    container.remove();
  });

  it('shows a code rule text with "Edit in text editor" as its only action', () => {
    const model = everyKindModel();
    const onEditInText = vi.fn();
    act(() => root.render(<Inspector model={model} entry={indexBlocks(model).get('r7')} onEditInText={onEditInText} />));

    expect(container.querySelector('.inspector-code')?.textContent).toBe(LEGACY_TEXT);
    const buttons = container.querySelectorAll('button');
    expect([...buttons].map((button) => button.textContent)).toEqual(['Edit in text editor']);
    act(() => buttons[0]?.click());
    expect(onEditInText).toHaveBeenCalledExactlyOnceWith('r7');
  });
});
