// QA-owned A17 browser spec (Stage 9.1 E2E, CI-only per D10). Staged by playwright-browser-suiteSteps.cs under
// web/designer/e2e/__forge_e2e__/<run>/ and run by the real Playwright config, so `globalSetup` starts the published
// designer host (or targets OPANET_DESIGNER_HOST_URL) and Chromium drives it with real pointer and keyboard input.
// The spec performs the gestures, records what Monaco and the canvas show, and asserts the scenario's invariants itself
// (so the compose path, which runs it without Reqnroll, still proves them); the Reqnroll Then steps assert the
// Gherkin's values on the recorded observation.
// Scenario data comes from FORGE_E2E_INPUT; observations go to FORGE_E2E_OBSERVATIONS (both optional, so the compose
// path can run the spec with its defaults).

import { readFileSync, writeFileSync } from 'node:fs';
import type { Locator } from '@playwright/test';
import { type Designer, expect, test, UNDO } from '../../support/designer';

interface Input {
  file?: string;
  field?: string;
  rule?: string;
  key?: string;
  query?: string;
  input?: string;
  group?: string;
}

interface Operand {
  kind: string | null;
  text: string;
}

interface Block {
  kind: string | null;
  left: Operand | null;
  right: Operand | null;
}

const inputFile = process.env.FORGE_E2E_INPUT;
const input: Input = inputFile ? (JSON.parse(readFileSync(inputFile, 'utf8')) as Input) : {};

/** Under Reqnroll the Then steps own the scenario-specific values; standalone (compose) the spec's defaults apply. */
const standalone = !inputFile;

function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/**
 * A schema field dropped on `rule`'s body group: one new `<field> == __slot_<n>__` line as the last condition of
 * `<rule> if {` (formatter layout: header and closing `}` at column 0), one new compare block, nothing else.
 */
function expectDropped(field: string, rule: string, beforeText: string, afterText: string, before: Block[], after: Block[]): void {
  const added = new RegExp(`^ +${escapeRegExp(field)} == __slot_\\d+__$`);
  const beforeLines = beforeText.split('\n');
  const afterLines = afterText.split('\n');
  expect(afterLines.filter((line) => added.test(line)), 'Monaco shows exactly one dropped comparison').toHaveLength(1);
  expect(afterLines.filter((line) => !added.test(line)), 'text outside the dropped line is unchanged').toEqual(beforeLines);

  // The enclosing top-level statement is the nearest column-0 line above the drop; it must be `<rule> if {`, and the
  // drop must sit directly before that rule's closing `}`.
  const index = afterLines.findIndex((line) => added.test(line));
  let header = index - 1;
  while (header >= 0 && /^(\s|$)/.test(afterLines[header])) {
    header--;
  }
  expect(header >= 0 ? afterLines[header] : null, `the dropped line is inside rule ${rule}:\n${afterText}`).toBe(`${rule} if {`);
  expect(afterLines[index + 1], `the dropped line is the last condition of rule ${rule}:\n${afterText}`).toBe('}');
  expect(after, 'the canvas shows one new block').toHaveLength(before.length + 1);
  expect(after.slice(0, before.length), 'existing blocks are unchanged').toEqual(before);
  expect(after[before.length]).toEqual({ kind: 'compare', left: { kind: 'ref', text: field }, right: { kind: 'empty', text: expect.any(String) } });
}

function record(observation: Record<string, unknown>): void {
  const out = process.env.FORGE_E2E_OBSERVATIONS;
  if (out) {
    writeFileSync(out, JSON.stringify(observation, null, 2));
  }
}

async function operand(designer: Designer, block: Locator, slot: string): Promise<Operand | null> {
  const value = designer.slot(block, slot).locator('[data-operand-kind]');
  if ((await value.count()) === 0) {
    return null;
  }

  return { kind: await value.first().getAttribute('data-operand-kind'), text: ((await value.first().textContent()) ?? '').trim() };
}

/** The direct conditions of `group`, in canvas order. */
async function snapshot(designer: Designer, group: Locator): Promise<Block[]> {
  const children = designer.children(group);
  const blocks: Block[] = [];
  for (let i = 0, n = await children.count(); i < n; i++) {
    const child = children.nth(i);
    blocks.push({
      kind: await child.getAttribute('data-block-kind'),
      left: await operand(designer, child, 'left'),
      right: await operand(designer, child, 'right'),
    });
  }

  return blocks;
}

/** Drags schema field `field` onto the append zone of `rule`'s body group and waits for both views to update. */
async function dropField(designer: Designer, field: string, rule: string): Promise<string> {
  const before = await designer.monacoText();
  const body = designer.body(rule);
  await designer.edit(() => designer.drag(designer.schemaField(field), designer.groupEnd(body)));
  await expect.poll(() => designer.monacoText(), { message: 'Monaco shows the dropped text' }).not.toBe(before);
  return designer.monacoText();
}

test('QA A17 drop: schema field onto a rule group', async ({ designer }) => {
  const file = input.file ?? 'roles.rego';
  const field = input.field ?? 'input.user.role';
  const rule = input.rule ?? 'allow';
  const observation: Record<string, unknown> = { workspace: designer.workspaceId };
  try {
    await designer.open(file);
    await expect(designer.schemaField(field)).toBeVisible();
    const body = designer.body(rule);
    observation.beforeText = await designer.monacoText();
    observation.beforeCanvas = await snapshot(designer, body);
    observation.beforeVersion = await designer.version();

    observation.afterText = await dropField(designer, field, rule);
    observation.afterCanvas = await snapshot(designer, body);
    observation.afterVersion = await designer.version();
  } finally {
    record(observation);
  }

  expectDropped(
    field,
    rule,
    observation.beforeText as string,
    observation.afterText as string,
    observation.beforeCanvas as Block[],
    observation.afterCanvas as Block[],
  );
  expect(observation.afterVersion as number).toBeGreaterThan(observation.beforeVersion as number);
});

test('QA A17 undo: Monaco undo reverts a canvas drop in both views', async ({ designer, page }) => {
  const file = input.file ?? 'roles.rego';
  const field = input.field ?? 'input.user.role';
  const rule = input.rule ?? 'allow';
  const key = input.key ?? UNDO;
  const observation: Record<string, unknown> = { workspace: designer.workspaceId, key };
  try {
    await designer.open(file);
    await expect(designer.schemaField(field)).toBeVisible();
    const body = designer.body(rule);
    observation.beforeText = await designer.monacoText();
    observation.beforeCanvas = await snapshot(designer, body);

    const dropped = await dropField(designer, field, rule);
    observation.droppedText = dropped;
    observation.droppedCanvas = await snapshot(designer, body);

    await designer.focusEditor();
    await designer.edit(() => page.keyboard.press(key));
    await expect.poll(() => designer.monacoText(), { message: 'Monaco shows the undone text' }).not.toBe(dropped);
    observation.undoneText = await designer.monacoText();
    observation.undoneCanvas = await snapshot(designer, body);
  } finally {
    record(observation);
  }

  expectDropped(
    field,
    rule,
    observation.beforeText as string,
    observation.droppedText as string,
    observation.beforeCanvas as Block[],
    observation.droppedCanvas as Block[],
  );
  expect(observation.undoneText, 'undo restores the pre-drop text').toBe(observation.beforeText);
  expect(observation.undoneCanvas, 'undo restores the pre-drop canvas').toEqual(observation.beforeCanvas);
});

test('QA A17 run: Run shows the decision and marks the fired operand', async ({ designer, page }) => {
  const file = input.file ?? 'authz.rego';
  const rule = input.rule ?? 'allow';
  const group = input.group ?? 'any';
  const observation: Record<string, unknown> = { workspace: designer.workspaceId };
  try {
    await designer.open(file);
    const target = designer.rule(rule).locator(`[data-block-kind="${group}"]`).first();
    await expect(target).toBeVisible();
    const operands = designer.children(target);
    const traces = async (): Promise<(string | null)[]> => {
      const out: (string | null)[] = [];
      for (let i = 0, n = await operands.count(); i < n; i++) {
        out.push(await operands.nth(i).getAttribute('data-trace'));
      }

      return out;
    };
    observation.operandTracesBefore = await traces();
    observation.groupTraceBefore = await target.getAttribute('data-trace');

    await page.getByLabel('Query').fill(input.query ?? 'data.authz.allow');
    await page.getByLabel('Input (JSON)').fill(input.input ?? '{"user":{"admin":true}}');
    const button = page.locator('button.run-button');
    await expect(button).toBeEnabled();
    await button.click();
    await expect(button).not.toHaveAttribute('aria-busy', 'true');

    const outcome = page.locator('[data-run-outcome]').first();
    await expect(outcome).toBeVisible();
    observation.outcome = await outcome.getAttribute('data-run-outcome');
    const result = outcome.locator('[data-run-result]');
    await expect(result).toBeVisible();
    observation.result = ((await result.textContent()) ?? '').trim();
    await expect.poll(() => operands.first().getAttribute('data-trace'), { message: 'the trace overlay is applied' }).not.toBeNull();
    observation.operandTraces = await traces();
    observation.groupTrace = await target.getAttribute('data-trace');
  } finally {
    record(observation);
  }

  expect(observation.outcome, 'Run produced a result, not an error').toBe('result');
  const before = observation.operandTracesBefore as unknown[];
  expect(before.length, 'the group has operands').toBeGreaterThan(0);
  expect(before.filter((trace) => trace !== null), 'no trace marks before Run').toEqual([]);
  if (standalone) {
    // The defaults: {"user":{"admin":true}} makes `allow` true through the `or` group's first operand.
    expect(observation.result).toBe('true');
    expect((observation.operandTraces as unknown[])[0]).toBe('fired');
    expect(observation.groupTrace).toBe('fired');
  }
});
