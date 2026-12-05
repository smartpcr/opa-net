// Shared fixture and page helpers for the A17 specs. Every test seeds its own workspace `pw-<workerIndex>-<guid>`
// through the host's workspace API (so tests never share state), opens the designer on it, and drives the canvas with
// real pointer input, the way a user does; dnd-kit sees ordinary pointer events from Chromium.

import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { type APIRequestContext, expect, type Locator, type Page, test as base } from '@playwright/test';

const fixturesDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'fixtures');

/** A fixture file, with line endings normalized: block ranges and Monaco positions assume `\n`. */
export function fixture(name: string): string {
  return readFileSync(path.join(fixturesDir, name), 'utf8').replace(/\r\n/g, '\n');
}

/** The input schema as the host reads it (`schema/input.json`, StoreSchemaWorkspaceLoader). */
export const SCHEMA_PATH = 'schema/input.json';

export const ROLES = fixture('roles.rego');
export const AUTHZ = fixture('authz.rego');
export const USER_SCHEMA = fixture('user.schema.json');

export async function seedWorkspace(request: APIRequestContext, id: string, files: Record<string, string>): Promise<void> {
  for (const [file, text] of Object.entries(files)) {
    const response = await request.put(`/api/v1/workspaces/${encodeURIComponent(id)}/files/${file}`, {
      data: text,
      headers: { 'content-type': 'text/plain; charset=utf-8' },
    });
    expect(response.status(), `PUT ${file}: ${await response.text()}`).toBeLessThan(300);
  }
}

export class Designer {
  constructor(
    readonly page: Page,
    readonly workspaceId: string,
  ) {}

  get canvas(): Locator {
    return this.page.locator('[data-canvas]');
  }

  get problems(): Locator {
    return this.page.locator('ul.problems');
  }

  /** Opens the workspace's designer page and `file`, and waits until the canvas and Monaco show it. */
  async open(file: string): Promise<void> {
    await this.page.goto(`/workspaces/${encodeURIComponent(this.workspaceId)}`);
    await expect(this.page.locator('.connection.connection-ready')).toBeVisible();
    await this.page.locator('ul.file-list').locator(`li[data-path="${file}"] .file-name`).click();
    await expect(this.canvas).toBeVisible();
    await expect(this.canvas).not.toHaveAttribute('data-busy', '');
    await expect.poll(() => this.monacoText()).toContain('package ');
  }

  /**
   * The text Monaco renders, line by line in visual order (`.view-line` nodes are absolutely positioned and Monaco
   * recycles them, so DOM order is not line order). Monaco renders spaces as U+00A0.
   */
  async monacoText(): Promise<string> {
    return this.page.locator('.monaco-editor .view-lines').first().evaluate((root) =>
      [...root.querySelectorAll<HTMLElement>(':scope > .view-line')]
        .map((line) => ({ top: Number.parseFloat(line.style.top || '0'), text: line.textContent ?? '' }))
        .sort((a, b) => a.top - b.top)
        .map((line) => line.text.replace(/\u00a0/g, ' ').trimEnd())
        .join('\n'),
    );
  }

  /** Clicks into Monaco's text area so keyboard shortcuts go to the editor. */
  async focusEditor(): Promise<void> {
    await this.page.locator('.monaco-editor .view-lines').first().click({ position: { x: 5, y: 5 } });
  }

  rule(name: string): Locator {
    return this.canvas.locator(`article[data-rule][aria-label$=" rule ${name}"]`);
  }

  /** A rule's top-level body group. */
  body(rule: string): Locator {
    return this.rule(rule).locator(':scope > [data-block-kind="all"]');
  }

  /** The direct conditions of a group, in order. */
  children(group: Locator): Locator {
    return group.locator(':scope > ol.group-children > li:not(.group-end) > [data-block-id]');
  }

  /** The append zone at the end of a group. */
  groupEnd(group: Locator): Locator {
    return group.locator(':scope > ol.group-children > li.group-end');
  }

  /** An operand slot of a condition (not of a nested one). */
  slot(block: Locator, slot: string): Locator {
    return block.locator(`:scope > .block-header [data-operand-slot="${slot}"]`);
  }

  /** The drag handle of a condition or a rule. */
  handle(block: Locator): Locator {
    return block.locator(':scope > .block-header > .drag-handle, :scope > header > .drag-handle').first();
  }

  schemaField(fieldPath: string): Locator {
    return this.page.locator(`[data-schema-field="${fieldPath}"]`);
  }

  paletteCondition(key: string): Locator {
    return this.page.locator(`[data-palette-item="${key}"]`);
  }

  async version(): Promise<number> {
    return Number(await this.canvas.getAttribute('data-version'));
  }

  /** Runs `gesture` and waits until the canvas re-rendered from a newer `rego/blockModel` and is idle again. */
  async edit(gesture: () => Promise<void>): Promise<void> {
    const before = await this.version();
    await gesture();
    await expect.poll(() => this.version(), { message: 'the canvas re-renders from the edited text' }).toBeGreaterThan(before);
    await expect(this.canvas).not.toHaveAttribute('data-busy', '');
  }

  /**
   * Drags `source` onto `target` with the mouse: press, move past the activation distance, glide onto the target,
   * release.
   *
   * - dnd-kit ignores a press during the short settle after the previous drop, so the press is retried until the
   *   drag has really started (`[data-dnd-dragging]`).
   * - Hover verdicts add a reason line to the hovered target, which shifts everything below it, so the pointer
   *   follows `target` until its box stops moving.
   * - dnd-kit falls back to shape intersection and lets deeper targets win, so the dragged shape must not graze a
   *   nested group's append zone just above `target`: the source is grabbed near its top edge (the shape hangs below
   *   the pointer) and an append zone is aimed at near its bottom edge.
   */
  async drag(source: Locator, target: Locator, options: { release?: boolean } = {}): Promise<void> {
    const dragging = this.page.locator('[data-dnd-dragging]');
    for (let attempt = 1; ; attempt++) {
      await source.scrollIntoViewIfNeeded();
      const from = await point(source, 'top');
      await this.page.mouse.move(from.x, from.y);
      await this.page.mouse.down();
      await this.page.mouse.move(from.x + 12, from.y + 12, { steps: 6 });
      try {
        await expect(dragging.first()).toBeAttached({ timeout: 1_000 });
        break;
      } catch (error) {
        await this.page.mouse.up();
        if (attempt === 5) {
          throw error;
        }

        await this.page.waitForTimeout(250);
      }
    }

    await target.scrollIntoViewIfNeeded();
    const at = (await target.getAttribute('data-drop-zone')) !== null ? 'bottom' : 'center';
    let to = await point(target, at);
    await this.page.mouse.move(to.x, to.y, { steps: 20 });
    for (let settle = 0; settle < 5; settle++) {
      // A small move lets the collision detector settle on the innermost target under the pointer.
      await this.page.mouse.move(to.x + 1, to.y, { steps: 2 });
      await this.page.waitForTimeout(100);
      const next = await point(target, at);
      if (Math.abs(next.x - to.x) < 1 && Math.abs(next.y - to.y) < 1) {
        break;
      }

      to = next;
      await this.page.mouse.move(to.x, to.y, { steps: 5 });
    }

    if (options.release !== false) {
      await this.page.mouse.up();
    }
  }
}

async function point(locator: Locator, at: 'top' | 'center' | 'bottom'): Promise<{ x: number; y: number }> {
  const box = await locator.boundingBox();
  if (box === null) {
    throw new Error(`${locator} has no bounding box`);
  }

  const inset = Math.min(2, box.height / 2);
  const y = at === 'top' ? box.y + inset : at === 'bottom' ? box.y + box.height - inset : box.y + box.height / 2;
  return { x: box.x + box.width / 2, y };
}

/**
 * Deletes every file of workspace `id` (the seeded ones and any the designer saved) and checks none is left. A file that
 * is already gone (404) is fine.
 *
 * Only files are removed. The workspace API has no endpoint that deletes a workspace, and
 * `FileSystemWorkspaceStore.DeleteAsync` deletes only the file. The empty `pw-<n>-<guid>/` directory, with its
 * subdirectories such as `schema/`, stays under the workspace root, and `GET /api/v1/workspaces` still lists it. On a
 * shared root (compose or `OPANET_DESIGNER_HOST_URL`), these empty workspaces build up until someone removes them from
 * the root directory or volume.
 */
export async function cleanWorkspace(request: APIRequestContext, id: string, seeded: string[]): Promise<void> {
  const base = `/api/v1/workspaces/${encodeURIComponent(id)}/files`;
  const listed = await request.get(base);
  const extra = listed.ok() ? ((await listed.json()) as { path: string }[]).map((f) => f.path) : [];
  for (const file of new Set([...seeded, ...extra])) {
    const response = await request.delete(`${base}/${file}`);
    expect([200, 204, 404], `DELETE ${file}: ${await response.text()}`).toContain(response.status());
  }

  const after = await request.get(base);
  if (after.ok()) {
    expect((await after.json()) as unknown[], `workspace ${id} is empty after teardown`).toEqual([]);
  } else {
    expect(after.status(), `GET ${base} after teardown`).toBe(404);
  }
}

/**
 * `designer`: a fresh workspace holding `roles.rego`, `authz.rego` and the input schema, not yet opened. The teardown
 * deletes every file through the workspace API, also when the test failed.
 */
export const test = base.extend<{ designer: Designer }>({
  designer: async ({ page, request }, use, testInfo) => {
    const id = `pw-${testInfo.workerIndex}-${randomUUID()}`;
    const files = { 'roles.rego': ROLES, 'authz.rego': AUTHZ, [SCHEMA_PATH]: USER_SCHEMA };
    try {
      await seedWorkspace(request, id, files);
      await use(new Designer(page, id));
    } finally {
      // Leave the designer first so it cannot save into the workspace while it is being emptied.
      await page.goto('about:blank').catch(() => undefined);
      await cleanWorkspace(request, id, Object.keys(files));
    }
  },
});

export { expect };

/** The platform's redo chord in Monaco: Ctrl+Y on Windows and Linux, Cmd+Shift+Z on macOS. */
export const REDO = process.platform === 'darwin' ? 'Meta+Shift+z' : 'Control+y';
export const UNDO = 'ControlOrMeta+z';
