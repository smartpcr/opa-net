import { act, useMemo, useSyncExternalStore } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { BlockCanvas } from '../canvas/BlockCanvas';
import type { BlockModelSnapshot } from '../canvas/blockModelSource';
import { ProblemsPanel } from '../layout/ProblemsPanel';
import type { ModuleModel, Range } from '../lsp/protocol';
import { flush } from '../test/mockSocket';
import { everyKindModel } from '../test/moduleModels';
import { WorkspaceApi } from '../workspace/api';
import { WorkspaceStore } from '../workspace/store';
import { EVAL_URL, EvalApi, UNEXPECTED_RESPONSE_CODE, type EvalLocation, type TraceEvent } from './api';
import { RunController, runTargetOf } from './runController';
import { COMPILE_FAILED_TEXT, EVAL_DISABLED_TEXT, NO_RESULTS_TEXT, RunPanel, TIMED_OUT_TEXT } from './RunPanel';
import { buildTraceOverlay, locationToRange } from './traceOverlay';
import { OVERLAY_NOTICE, useRunView } from './useRunView';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const PATH = 'policies/authz.rego';
const FIXTURE_URI = everyKindModel().uri;
// Wide ASCII lines so OPA's code-point columns equal the fixture's UTF-16 characters.
const SOURCE = Array.from({ length: 40 }, () => ' '.repeat(80)).join('\n');
const JSON_HEADERS = { 'Content-Type': 'application/json; charset=utf-8' };

/** An OPA location whose start and `text` reproduce `range` exactly. */
function locationOf(range: Range, file = PATH): EvalLocation {
  const lineCount = range.end.line - range.start.line + 1;
  const text =
    lineCount === 1
      ? 'x'.repeat(range.end.character - range.start.character)
      : [...Array.from({ length: lineCount - 1 }, () => 'x'), 'y'.repeat(range.end.character)].join('\n');
  return { file, row: range.start.line + 1, col: range.start.character + 1, text };
}

function event(op: TraceEvent['op'], range: Range, file = PATH): TraceEvent {
  return { op, queryId: 1, parentId: 0, node: 'expr', location: locationOf(range, file), locals: {} };
}

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: JSON_HEADERS });
}

function rangeOf(model: ModuleModel, id: string): Range {
  const find = (blocks: { id: string; range: Range; children?: unknown; body?: unknown }[]): Range | undefined => {
    for (const block of blocks) {
      if (block.id === id) {
        return block.range;
      }

      const nested = [
        ...((block.children as typeof blocks | undefined) ?? []),
        ...(block.body === null || block.body === undefined ? [] : [block.body as (typeof blocks)[number]]),
      ];
      const found = find(nested);
      if (found !== undefined) {
        return found;
      }
    }

    return undefined;
  };
  const range = find(model.rules as unknown as Parameters<typeof find>[0]);
  if (range === undefined) {
    throw new Error(`no block ${id}`);
  }

  return range;
}

/** The App's run wiring: run panel, Problems panel and canvas over one controller and workspace store. */
function Harness({ controller, store, blockModel, version }: HarnessProps) {
  const workspace = useSyncExternalStore(store.subscribe, store.getSnapshot);
  const active = workspace.activePath === undefined ? undefined : store.file(workspace.activePath);
  const document = useMemo(
    () => (workspace.activePath === undefined ? undefined : { path: workspace.activePath, uri: FIXTURE_URI, buffer: active?.buffer }),
    [workspace.activePath, active?.buffer],
  );
  const view = useRunView(controller, document, blockModel);
  return (
    <>
      <ProblemsPanel connection={undefined} runErrors={view.runErrors} />
      <RunPanel
        controller={controller}
        onRun={() => void controller.run(runTargetOf(store.getSnapshot(), () => version()))}
        overlayNotice={view.overlayNotice}
      />
      <BlockCanvas model={blockModel.model} overlay={view.overlay} />
    </>
  );
}

interface HarnessProps {
  controller: RunController;
  store: WorkspaceStore;
  blockModel: BlockModelSnapshot;
  /** The editor's document version at the time of a run. */
  version: () => number;
}

describe('run panel and trace overlay (S6)', () => {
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
  const runButton = () => container.querySelector<HTMLButtonElement>('.run-button')!;

  /**
   * Loads the workspace, opens and edits `PATH` (unsaved), and renders the harness; `evalResponse` answers the run.
   * `version` is the editor's document version at run time; it defaults to the projected model's version.
   */
  async function setUp(evalResponse: () => Response, model: ModuleModel = everyKindModel(), version = model.version) {
    const evalBodies: unknown[] = [];
    const fetchFn = vi.fn(async (url: string, init?: RequestInit) => {
      if (url === EVAL_URL) {
        evalBodies.push(JSON.parse(String(init?.body)));
        return evalResponse();
      }

      if (url === '/api/v1/workspaces/w/files') {
        return json(200, [{ path: PATH, etag: '"v1"' }]);
      }

      if (url === `/api/v1/workspaces/w/files/${PATH}`) {
        return new Response('package authz\n', { status: 200, headers: { ETag: '"v1"' } });
      }

      return new Response('', { status: 404 });
    });
    const store = new WorkspaceStore(new WorkspaceApi(fetchFn));
    const controller = new RunController(new EvalApi(fetchFn));
    const render = (blockModel: BlockModelSnapshot) =>
      root.render(<Harness controller={controller} store={store} blockModel={blockModel} version={() => version} />);
    await act(async () => {
      await store.load('w');
      await store.open(PATH);
      store.edit(PATH, SOURCE);
      render({ model, error: undefined });
    });
    return { controller, store, evalBodies, fetchFn, render };
  }

  async function clickRun() {
    await act(async () => {
      runButton().click();
      await flush();
    });
  }

  it('sends the unsaved buffer, the input and trace "full", and shows the result (E2E-P8-16)', async () => {
    const { controller, evalBodies } = await setUp(() => json(200, { results: [true], trace: [], metrics: {}, durationMs: 3 }));
    act(() => {
      controller.setQuery('data.authz.allow');
      controller.setInput('{"user":{"admin":true}}');
    });
    await clickRun();

    expect(evalBodies).toEqual([
      {
        workspaceId: 'w',
        modules: [{ path: PATH, text: SOURCE }],
        query: 'data.authz.allow',
        input: { user: { admin: true } },
        trace: 'full',
        timeoutMs: 5000,
      },
    ]);
    expect(container.querySelector('[data-run-result]')?.textContent).toBe('true');
  });

  it('does not send a run whose input is not JSON', async () => {
    const { controller, evalBodies } = await setUp(() => json(200, { results: [] }));
    act(() => {
      controller.setQuery('data.authz.allow');
      controller.setInput('{"user":');
    });
    await clickRun();

    expect(evalBodies).toEqual([]);
    expect(container.querySelector('[data-input-error]')).not.toBeNull();
  });

  it('marks fired, failed and not-reached blocks from the mocked trace (E2E-P8-17)', async () => {
    const model = everyKindModel();
    const { controller } = await setUp(
      () =>
        json(200, {
          results: [true],
          trace: [event('exit', rangeOf(model, 'b3')), event('eval', rangeOf(model, 'b4')), event('fail', rangeOf(model, 'b4'))],
          traceTruncated: false,
          metrics: {},
          durationMs: 1,
        }),
      model,
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    expect(block('b3')?.getAttribute('data-trace')).toBe('fired');
    expect(block('b4')?.getAttribute('data-trace')).toBe('failed');
    expect(block('b5')?.getAttribute('data-trace')).toBe('not-reached');
    expect(block('b3')?.classList.contains('trace-fired')).toBe(true);
    // Code rules and code conditions never carry a trace state.
    expect(block('r7')?.hasAttribute('data-trace')).toBe(false);
    expect(block('b12')?.hasAttribute('data-trace')).toBe(false);
  });

  it('withholds the overlay once the buffer no longer matches the evaluated text', async () => {
    const model = everyKindModel();
    const { controller, store } = await setUp(
      () => json(200, { results: [true], trace: [event('exit', rangeOf(model, 'b3'))], metrics: {}, durationMs: 1 }),
      model,
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();
    expect(block('b3')?.getAttribute('data-trace')).toBe('fired');

    act(() => store.edit(PATH, `${SOURCE}\n`));
    expect(block('b3')?.hasAttribute('data-trace')).toBe(false);
    expect(container.querySelector('[data-overlay-notice]')?.textContent).toBe(OVERLAY_NOTICE.outdated);
  });

  it('waits for the projection of the evaluated version before drawing the overlay', async () => {
    // The run evaluates version 4 (a leading line was inserted) while the canvas still holds the version-3 projection,
    // whose ranges are one line off: b3's old range is where b2's expression now sits.
    const retained = everyKindModel();
    const { controller, render } = await setUp(
      () => json(200, { results: [true], trace: [event('exit', rangeOf(retained, 'b3'))], metrics: {}, durationMs: 1 }),
      retained,
      4,
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    expect(container.querySelector('[data-trace]')).toBeNull();
    expect(container.querySelector('[data-overlay-notice]')?.textContent).toBe(OVERLAY_NOTICE.pending);

    act(() => render({ model: retained, error: 'blockModel failed' }));
    expect(container.querySelector('[data-trace]')).toBeNull();
    expect(container.querySelector('[data-overlay-notice]')?.textContent).toBe(OVERLAY_NOTICE.refreshFailed);

    act(() => render({ model: everyKindModel({ version: 4 }), error: undefined }));
    expect(block('b3')?.getAttribute('data-trace')).toBe('fired');
    expect(container.querySelector('[data-overlay-notice]')).toBeNull();

    act(() => render({ model: everyKindModel({ version: 5 }), error: undefined }));
    expect(container.querySelector('[data-trace]')).toBeNull();
    expect(container.querySelector('[data-overlay-notice]')?.textContent).toBe(OVERLAY_NOTICE.outdated);
  });

  it('draws no overlay from a truncated trace', async () => {
    const model = everyKindModel();
    const { controller } = await setUp(
      () =>
        json(200, {
          results: [true],
          trace: [event('enter', rangeOf(model, 'r1')), event('eval', rangeOf(model, 'b2'))],
          traceTruncated: true,
          metrics: {},
          durationMs: 1,
        }),
      model,
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    expect(container.querySelector('[data-run-result]')?.textContent).toBe('true');
    expect(container.querySelector('[data-trace]')).toBeNull();
    expect(container.querySelector('[data-overlay-notice]')?.textContent).toBe(OVERLAY_NOTICE.truncated);
  });

  it.each([
    ['an empty 200 body', () => json(200, {})],
    ['a 200 without durationMs', () => json(200, { results: [true], trace: [] })],
    ['a 200 with a malformed trace event', () => json(200, { results: [true], trace: [{ op: 'exit' }], durationMs: 1 })],
    ['a non-JSON 200', () => new Response('<html>proxy</html>', { status: 200 })],
    ['a 422 without errors', () => json(422, {})],
    ['a non-JSON 422', () => new Response('Unprocessable', { status: 422 })],
  ])('reports %s as a failed request, not a result or compile errors', async (_name, response) => {
    const { controller } = await setUp(response);
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    const outcome = controller.getSnapshot().outcome;
    expect(outcome?.kind).toBe('failed');
    expect(outcome?.kind === 'failed' ? outcome.code : undefined).toBe(UNEXPECTED_RESPONSE_CODE);
    expect(container.querySelector('[data-run-outcome="failed"]')).not.toBeNull();
    expect(container.querySelector('[data-run-result]')).toBeNull();
    expect(container.querySelectorAll('[data-problem-source="run"]')).toHaveLength(0);
    expect(container.querySelector('[data-run-panel]')?.textContent).not.toContain(COMPILE_FAILED_TEXT);
  });

  it('lists a 422 compile error in the Problems panel and shows no result', async () => {
    const { controller } = await setUp(() =>
      json(422, {
        errors: [
          {
            code: 'rego_unsafe_var_error',
            message: 'var x is unsafe',
            severity: 'error',
            location: { file: PATH, row: 4, col: 3, text: 'x' },
          },
        ],
      }),
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    const problems = container.querySelectorAll('[data-problem-source="run"]');
    expect(problems).toHaveLength(1);
    expect(problems[0]?.textContent).toContain('rego_unsafe_var_error');
    expect(problems[0]?.textContent).toContain(`${PATH}:4:3`);
    expect(problems[0]?.querySelector('.problem-source')?.textContent).toBe('(last run)');
    expect(container.querySelector('[data-run-result]')).toBeNull();
    expect(container.querySelector('[data-run-panel]')?.textContent).toContain(COMPILE_FAILED_TEXT);
    expect(container.querySelector('[data-trace]')).toBeNull();
  });

  it('shows an eval-time error with empty results and no trace summary, matching the host body', async () => {
    const { controller } = await setUp(() =>
      json(200, { results: [], error: { code: 'eval_conflict_error', message: 'complete rules must not produce multiple outputs' }, durationMs: 2 }),
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    expect(container.querySelector('[data-run-error]')?.textContent).toContain('eval_conflict_error');
    expect(container.querySelector('[data-run-result]')?.textContent).toBe(NO_RESULTS_TEXT);
    expect(container.querySelectorAll('[data-problem-source="run"]')).toHaveLength(0);
    expect(container.querySelector('[data-trace]')).toBeNull();
    expect(container.querySelector('[data-trace-summary]')).toBeNull();
    expect(container.querySelector('[data-overlay-notice]')).toBeNull();
  });

  it('withholds the overlay of a partial trace sent with an eval-time error', async () => {
    const model = everyKindModel();
    const { controller } = await setUp(
      () =>
        json(200, {
          results: [],
          error: { code: 'eval_conflict_error', message: 'complete rules must not produce multiple outputs' },
          trace: [event('enter', rangeOf(model, 'r1'))],
          durationMs: 2,
        }),
      model,
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    expect(container.querySelector('[data-trace-summary]')?.textContent).toContain('1 event');
    expect(container.querySelector('[data-trace]')).toBeNull();
    expect(container.querySelector('[data-overlay-notice]')?.textContent).toBe(OVERLAY_NOTICE.evalError);
  });

  it('reports a 408 timeout with the effective timeout the host applied, not the requested one', async () => {
    // The panel requests 5000 ms; a host with Designer:MaxEvalTimeoutMs=1000 clamps it and names 1000 ms.
    const { controller, evalBodies } = await setUp(() =>
      json(408, { code: 'eval_cancel_error', message: 'Evaluation was cancelled after 1000 ms.' }),
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    expect(evalBodies).toEqual([expect.objectContaining({ timeoutMs: 5000 })]);
    const text = container.querySelector('[data-run-outcome="timeout"]')?.textContent;
    expect(text).toBe(`${TIMED_OUT_TEXT}: Evaluation was cancelled after 1000 ms.`);
    expect(text).not.toContain('5000');
  });

  it('disables Run when the host answers 503 opanet_eval_disabled', async () => {
    const { controller, fetchFn } = await setUp(() =>
      json(503, { code: 'opanet_eval_disabled', message: 'Evaluation is disabled on this host (Designer:EvalEnabled=false).' }),
    );
    act(() => controller.setQuery('data.authz.allow'));
    await clickRun();

    expect(container.querySelector('[data-run-disabled]')?.textContent).toBe(EVAL_DISABLED_TEXT);
    expect(runButton().disabled).toBe(true);
    const calls = fetchFn.mock.calls.length;
    await clickRun();
    expect(fetchFn.mock.calls.length).toBe(calls);
  });
});

describe('buildTraceOverlay', () => {
  it('draws nothing on a stale rule, even for an event inside its range (E2E-P8-18)', () => {
    const model = everyKindModel({ staleScope: 'rules', staleRuleIds: ['r2'], stale: true });
    const overlay = buildTraceOverlay(
      model,
      [event('exit', rangeOf(model, 'b14')), event('exit', rangeOf(model, 'r7')), event('exit', rangeOf(model, 'b2'))],
      PATH,
      SOURCE,
    );

    for (const id of ['r2', 'b13', 'b14', 'r7']) {
      expect(overlay.has(id)).toBe(false);
    }

    expect(overlay.get('b2')).toBe('fired');
  });

  it('never shows a state on stale or code rules even when the overlay names them', () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    const model = everyKindModel({ staleScope: 'rules', staleRuleIds: ['r2'], stale: true });
    act(() =>
      root.render(
        <BlockCanvas
          model={model}
          overlay={new Map([['r2', 'fired'], ['b14', 'failed'], ['r7', 'fired'], ['b12', 'fired'], ['b2', 'fired']] as const)}
        />,
      ),
    );

    const traced = [...container.querySelectorAll('[data-trace]')].map((element) => element.getAttribute('data-block-id'));
    expect(traced).toEqual(['b2']);
    act(() => root.unmount());
  });

  it('draws nothing while the whole module is stale, for an empty trace, or for another file', () => {
    const model = everyKindModel();
    expect(buildTraceOverlay(everyKindModel({ staleScope: 'module', stale: true }), [event('exit', rangeOf(model, 'b2'))], PATH, SOURCE).size).toBe(0);
    expect(buildTraceOverlay(model, [], PATH, SOURCE).size).toBe(0);
    const other = buildTraceOverlay(model, [event('exit', rangeOf(model, 'b2'), 'policies/other.rego')], PATH, SOURCE);
    expect(other.get('b2')).toBe('not-reached');
  });

  it('decides a compare by its own events, not a successful sub-expression inside it', () => {
    const model = everyKindModel();
    const b4 = rangeOf(model, 'b4');
    const call = { start: { line: 5, character: 20 }, end: { line: 5, character: 45 } };
    const overlay = buildTraceOverlay(model, [event('eval', call), event('eval', b4), event('fail', b4)], PATH, SOURCE);
    expect(overlay.get('b4')).toBe('failed');
  });

  it('treats an expression evaluated without failing, or redone, as fired', () => {
    const model = everyKindModel();
    const overlay = buildTraceOverlay(
      model,
      [event('eval', rangeOf(model, 'b2')), event('eval', rangeOf(model, 'b14')), event('fail', rangeOf(model, 'b14')), event('eval', rangeOf(model, 'b14')), event('redo', rangeOf(model, 'b14'))],
      PATH,
      SOURCE,
    );
    expect(overlay.get('b2')).toBe('fired');
    expect(overlay.get('b14')).toBe('fired');
  });

  it('marks nothing from a truncated trace prefix', () => {
    const model = everyKindModel();
    const prefix = [event('enter', rangeOf(model, 'r1')), event('eval', rangeOf(model, 'b2'))];
    expect(buildTraceOverlay(model, prefix, PATH, SOURCE, true).size).toBe(0);
  });

  it('converts code-point columns to UTF-16 characters', () => {
    const text = 'package p\nx if "😀" == y';
    expect(locationToRange({ file: PATH, row: 2, col: 10, text: '==' }, text)).toEqual({
      start: { line: 1, character: 10 },
      end: { line: 1, character: 12 },
    });
  });
});
