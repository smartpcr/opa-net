import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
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

  it('shows a code rule text with "Edit in text editor" as its only action', () => {
    const model = everyKindModel();
    const onEditInText = vi.fn();
    act(() => root.render(<Inspector model={model} entry={indexBlocks(model).get('r7')} onEditInText={onEditInText} />));

    expect(container.querySelector('.inspector-code')?.textContent).toBe(LEGACY_TEXT);
    const buttons = container.querySelectorAll('button');
    expect([...buttons].map((button) => button.textContent)).toEqual(['Edit in text editor']);
    act(() => buttons[0]?.click());
    expect(onEditInText).toHaveBeenCalledExactlyOnceWith(model.rules[6]?.range);
  });
});
