// A17 (CI-only, D10): the six drag-and-drop interactions of the design brief in a real browser against the real host
// (E2E-P9-04, E2E-P9-05, E2E-P9-07). After every gesture the Monaco text and the canvas agree, and text outside the
// edited expression is unchanged. Gate twins: E2E-P6-19, E2E-P7-04, E2E-P8-09, E2E-P8-14.

import { type Designer, expect, ROLES, test } from './support/designer';

const ALLOW_BLOCK = 'allow if {\n    input.user.role == "admin"\n    input.method == "GET" or input.method == "HEAD"\n}';

/** `ROLES` with `line` (indented four spaces) appended as the last statement of `allow`. */
function rolesWithAllowLine(line: string): string {
  return ROLES.replace(ALLOW_BLOCK, ALLOW_BLOCK.replace(/\n}$/, `\n    ${line}\n}`));
}

/** The Monaco text with every `__slot_<n>__` placeholder numbered `<n>`, for exact comparisons. */
async function textWithSlots(designer: Designer): Promise<string> {
  return (await designer.monacoText()).replace(/__slot_\d+__/g, '__slot_<n>__');
}

test.beforeEach(async ({ designer }) => {
  await designer.open('roles.rego');
  await expect(designer.children(designer.body('allow'))).toHaveCount(2);
  await expect(designer.schemaField('input.user.role')).toBeVisible();
});

test('1. palette condition into a group inserts a placeholder condition', async ({ designer }) => {
  const body = designer.body('allow');
  await designer.edit(() => designer.drag(designer.paletteCondition('compare'), designer.groupEnd(body)));

  await expect.poll(() => textWithSlots(designer)).toBe(rolesWithAllowLine('__slot_<n>__ == __slot_<n>__'));
  const children = designer.children(body);
  await expect(children).toHaveCount(3);
  const added = children.nth(2);
  await expect(added).toHaveAttribute('data-block-kind', 'compare');
  await expect(designer.slot(added, 'left').locator('[data-operand-kind]')).toHaveAttribute('data-operand-kind', 'empty');
  await expect(designer.slot(added, 'right').locator('[data-operand-kind]')).toHaveAttribute('data-operand-kind', 'empty');
});

test('2. schema field onto an operand slot inserts the reference', async ({ designer }) => {
  const body = designer.body('allow');
  await designer.edit(() => designer.drag(designer.paletteCondition('compare'), designer.groupEnd(body)));
  const added = designer.children(body).nth(2);

  await designer.edit(() => designer.drag(designer.schemaField('input.user.role'), designer.slot(added, 'left')));

  await expect.poll(() => textWithSlots(designer)).toBe(rolesWithAllowLine('input.user.role == __slot_<n>__'));
  const left = designer.slot(designer.children(body).nth(2), 'left').locator('[data-operand-kind]');
  await expect(left).toHaveAttribute('data-operand-kind', 'ref');
  await expect(left).toHaveText('input.user.role');
});

test('3. schema field onto a group inserts a comparison with an empty slot (S4)', async ({ designer }) => {
  const body = designer.body('allow');
  await designer.edit(() => designer.drag(designer.schemaField('input.user.role'), designer.groupEnd(body)));

  await expect.poll(() => designer.monacoText()).toMatch(/allow if \{\n(?:.*\n){2}    input\.user\.role == __slot_\d+__\n\}/);
  await expect.poll(() => textWithSlots(designer)).toBe(rolesWithAllowLine('input.user.role == __slot_<n>__'));
  const added = designer.children(body).nth(2);
  await expect(added).toHaveAttribute('data-block-kind', 'compare');
  await expect(designer.slot(added, 'left').locator('[data-operand-kind]')).toHaveText('input.user.role');
  await expect(designer.slot(added, 'right').locator('[data-operand-kind]')).toHaveAttribute('data-operand-kind', 'empty');
  await expect(designer.problems).toContainText('Empty slot: choose a value');
});

test('4. dragging a condition within its group moves the expression', async ({ designer }) => {
  const body = designer.body('allow');
  const role = designer.children(body).nth(0);
  await expect(role).toHaveAttribute('data-block-kind', 'compare');

  await designer.edit(() => designer.drag(designer.handle(role), designer.groupEnd(body)));

  const moved = 'allow if {\n    input.method == "GET" or input.method == "HEAD"\n    input.user.role == "admin"\n}';
  await expect.poll(() => designer.monacoText()).toBe(ROLES.replace(ALLOW_BLOCK, moved));
  const children = designer.children(body);
  await expect(children).toHaveCount(2);
  await expect(children.nth(0)).toHaveAttribute('data-block-kind', 'any');
  await expect(designer.slot(children.nth(1), 'left').locator('[data-operand-kind]')).toHaveText('input.user.role');
});

test('5. a rule onto an operand slot inserts a reference to it', async ({ designer }) => {
  const role = designer.children(designer.body('allow')).nth(0);

  await designer.edit(() => designer.drag(designer.handle(designer.rule('audit')), designer.slot(role, 'right')));

  await expect.poll(() => designer.monacoText()).toBe(ROLES.replace('input.user.role == "admin"', 'input.user.role == audit'));
  const right = designer.slot(designer.children(designer.body('allow')).nth(0), 'right').locator('[data-operand-kind]');
  await expect(right).toHaveAttribute('data-operand-kind', 'ref');
  await expect(right).toHaveText('audit');
});

test("6. changing a group's kind in the inspector rewrites `or` to `and`", async ({ designer, page }) => {
  const any = designer.children(designer.body('allow')).nth(1);
  await expect(any).toHaveAttribute('data-block-kind', 'any');
  await any.locator(':scope > .block-header > .block-kind').click();
  const kind = page.locator('select[data-edit="group-kind"]');
  await expect(kind).toHaveValue('any');

  await designer.edit(async () => {
    await kind.selectOption('all');
  });

  await expect
    .poll(() => designer.monacoText())
    .toBe(ROLES.replace('input.method == "GET" or input.method == "HEAD"', 'input.method == "GET" and input.method == "HEAD"'));
  // The `and` operands are flattened into the rule body: the body now holds three comparisons.
  const children = designer.children(designer.body('allow'));
  await expect(children).toHaveCount(3);
  await expect(designer.body('allow').locator('[data-block-kind="any"]')).toHaveCount(0);
  await expect(designer.slot(children.nth(2), 'right').locator('[data-operand-kind]')).toHaveText('"HEAD"');
});

test('a scope-violating drop is refused with the reason and leaves the text unchanged (S5)', async ({ designer, page }) => {
  const any = designer.children(designer.body('allow')).nth(1);
  await expect(any).toHaveAttribute('data-block-kind', 'any');
  const end = designer.groupEnd(any);
  const reason = "Variables bound inside an 'or' operand";

  await designer.drag(designer.paletteCondition('some'), end, { release: false });
  await expect(end).toHaveAttribute('data-drop-verdict', 'blocked');
  await expect(end.locator('[data-drop-reason]')).toContainText(reason);
  await page.mouse.up();

  // The server stays authoritative: the drop is still sent, and its rejection is shown on the group.
  await expect(designer.canvas.locator('[data-edit-feedback="scope_binding_in_operand"]')).toContainText(reason);
  await expect(designer.canvas).not.toHaveAttribute('data-busy', '');
  expect(await designer.monacoText()).toBe(ROLES);
  await expect(designer.children(designer.children(designer.body('allow')).nth(1))).toHaveCount(2);
});
