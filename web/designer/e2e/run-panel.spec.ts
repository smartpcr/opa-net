// A17 (CI-only, D10), E2E-P9-08: the run panel evaluates the open module on the real host and overlays the trace on
// the canvas. `authz.rego` is `allow if input.user.admin == true or not (… or …)`: with an admin user the `or`
// group's first operand fires; with a suspended user the negated group fails and `allow` is undefined.

import { type Designer, expect, test } from './support/designer';

async function run(designer: Designer, input: string): Promise<void> {
  const page = designer.page;
  await page.getByLabel('Query').fill('data.authz.allow');
  await page.getByLabel('Input (JSON)').fill(input);
  const button = page.locator('button.run-button');
  await expect(button).toBeEnabled();
  await button.click();
  await expect(button).not.toHaveAttribute('aria-busy', 'true');
}

test('Run shows the result and marks the fired operand of the `or` group', async ({ designer }) => {
  await designer.open('authz.rego');
  const any = designer.rule('allow').locator('[data-block-kind="any"]').first();
  await expect(any).toBeVisible();
  const operands = designer.children(any);
  await expect(operands).toHaveCount(2);

  await run(designer, '{"user":{"admin":true}}');

  const outcome = designer.page.locator('[data-run-outcome="result"]');
  await expect(outcome.locator('[data-run-result]')).toHaveText('true');
  await expect(operands.nth(0)).toHaveAttribute('data-trace', 'fired');
  await expect(any).toHaveAttribute('data-trace', 'fired');

  await run(designer, '{"user":{"suspended":true}}');

  await expect(outcome.locator('[data-run-result]')).toHaveText('No results (undefined).');
  await expect(operands.nth(0)).toHaveAttribute('data-trace', 'failed');
  await expect(designer.rule('allow').locator('[data-block-kind="none"]').first()).toHaveAttribute('data-trace', 'failed');
});
