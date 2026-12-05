// A17 (CI-only, D10), E2E-P9-06: a canvas drop is one undo stop in Monaco, so Ctrl+Z in the text editor reverts both
// views and redo re-applies the drop in both. Gate twin: E2E-P7-05.

import { expect, REDO, ROLES, test, UNDO } from './support/designer';

test('undo in Monaco reverts a canvas drop in both views, and redo re-applies it', async ({ designer, page }) => {
  await designer.open('roles.rego');
  const body = designer.body('allow');
  await expect(designer.children(body)).toHaveCount(2);

  await designer.edit(() => designer.drag(designer.schemaField('input.user.role'), designer.groupEnd(body)));
  await expect.poll(() => designer.monacoText()).toMatch(/\n    input\.user\.role == __slot_\d+__\n\}/);
  await expect(designer.children(body)).toHaveCount(3);
  const dropped = await designer.monacoText();

  await designer.focusEditor();
  await designer.edit(() => page.keyboard.press(UNDO));

  await expect.poll(() => designer.monacoText()).toBe(ROLES);
  await expect(designer.children(body)).toHaveCount(2);
  await expect(designer.children(body).nth(1)).toHaveAttribute('data-block-kind', 'any');

  await designer.edit(() => page.keyboard.press(REDO));

  await expect.poll(() => designer.monacoText()).toBe(dropped);
  await expect(designer.children(body)).toHaveCount(3);
  await expect(designer.slot(designer.children(body).nth(2), 'left').locator('[data-operand-kind]')).toHaveText('input.user.role');
});
