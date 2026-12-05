// E2E-P8-17 / -18 / -19 (422 row): the run wiring of App.tsx (WorkspaceStore -> RunController/EvalApi over a mocked
// fetch -> useRunView -> ProblemsPanel, RunPanel and BlockCanvas, with the document version read through the real
// EditorBridge) rendered in jsdom over the QA authz.rego fixture. The user types the query and input and clicks Run once
// per queued eval response; after each run the spec records the eval request it sent, the trace locations it served,
// and a DOM census of the run panel, the Problems panel and every canvas block for the Reqnroll steps to assert.
import { act, useMemo, useSyncExternalStore } from 'react';
import { createRoot } from 'react-dom/client';
import { it } from 'vitest';
import { BlockCanvas } from '../../canvas/BlockCanvas';
import type { BlockModelSnapshot } from '../../canvas/blockModelSource';
import { type CodeEditorLike, EditorBridge } from '../../editor/editorBridge';
import { ProblemsPanel } from '../../layout/ProblemsPanel';
import type { Range } from '../../lsp/protocol';
import { EVAL_URL, EvalApi, type EvalLocation, type TraceEvent } from '../../run/api';
import { RunController, runTargetOf } from '../../run/runController';
import { RunPanel } from '../../run/RunPanel';
import { useRunView } from '../../run/useRunView';
import { WorkspaceApi } from '../../workspace/api';
import { WorkspaceStore } from '../../workspace/store';
import { AUTHZ_PATH, AUTHZ_TEXT, AUTHZ_URI, AUTHZ_VERSION, authzModel, blocksOf, rangeContains, SAVED_TEXT, sliceOf } from './authz-run-fixture';
import { input, record } from './harness';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

type Run =
  | { status: 200; results: unknown[]; trace: { op: TraceEvent['op']; at: string }[] }
  | { status: 422; errors: { code: string; message: string; file: string; row: number; col: number; text: string }[] };

interface Input {
  staleRuleIds: string[];
  query: string;
  inputText: string;
  runs: Run[];
}

/** A mocked Monaco code editor showing authz.rego at AUTHZ_VERSION; only the version is read by the run wiring. */
class VersionedEditor implements CodeEditorLike {
  getModel() {
    return { uri: { toString: () => AUTHZ_URI }, getVersionId: () => AUTHZ_VERSION };
  }

  getPosition() {
    return null;
  }

  onDidChangeCursorPosition() {
    return { dispose: () => undefined };
  }

  setSelection(): void {}

  revealRangeInCenterIfOutsideViewport(): void {}

  focus(): void {}
}

/** App.tsx's run wiring, verbatim in shape: the active document, useRunView, and the three panels it feeds. */
function RunDesigner(props: { store: WorkspaceStore; controller: RunController; bridge: EditorBridge; blockModel: BlockModelSnapshot }) {
  const { store, controller, bridge, blockModel } = props;
  const workspace = useSyncExternalStore(store.subscribe, store.getSnapshot);
  const activePath = workspace.activePath;
  const active = activePath === undefined ? undefined : store.file(activePath);
  const runDocument = useMemo(
    () => (activePath === undefined ? undefined : { path: activePath, uri: AUTHZ_URI, buffer: active?.buffer }),
    [activePath, active?.buffer],
  );
  const { overlay, overlayNotice, runErrors } = useRunView(controller, runDocument, blockModel);
  const versionOf = (path: string) => (path === activePath ? bridge.documentVersion(AUTHZ_URI) : undefined);
  return (
    <>
      <ProblemsPanel connection={undefined} runErrors={runErrors} />
      <RunPanel controller={controller} onRun={() => void controller.run(runTargetOf(store.getSnapshot(), versionOf))} overlayNotice={overlayNotice} />
      <BlockCanvas model={blockModel.model} overlay={overlay} />
    </>
  );
}

/** Types into a React-controlled field the way a browser does: native value setter, then a bubbling `input` event. */
function type(field: HTMLInputElement | HTMLTextAreaElement, value: string) {
  const proto = field instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(field, value);
  field.dispatchEvent(new Event('input', { bubbles: true }));
}

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json; charset=utf-8' } });
}

/** An OPA location (1-based row/col; ASCII fixture, so code points equal UTF-16) carrying `range`'s source text. */
function locationOf(range: Range): EvalLocation {
  return { file: AUTHZ_PATH, row: range.start.line + 1, col: range.start.character + 1, text: sliceOf(range) };
}

async function settle(done: () => boolean) {
  for (let i = 0; i < 200 && !done(); i++) {
    await new Promise((resolve) => setTimeout(resolve, 0));
  }

  if (!done()) {
    throw new Error('The run did not complete.');
  }
}

it('run overlay', async () => {
  const data = input<Input>();
  const stale = data.staleRuleIds.length > 0;
  const model = authzModel({ staleScope: stale ? 'rules' : 'none', staleRuleIds: data.staleRuleIds, stale });
  const blocks = blocksOf(model);
  const rangeOfBlock = (id: string) => {
    const block = blocks.find((candidate) => candidate.id === id);
    if (block === undefined) {
      throw new Error(`No fixture block ${id}.`);
    }

    return block.range;
  };

  const responses = data.runs.map((run) =>
    run.status === 200
      ? {
          run,
          events: run.trace.map(({ op, at }) => ({ at, event: { op, queryId: 1, parentId: 0, node: 'expr', location: locationOf(rangeOfBlock(at)), locals: {} } as TraceEvent })),
        }
      : { run, events: [] },
  );
  const evalBodies: unknown[] = [];
  const unexpected: string[] = [];
  const fetchFn = async (url: string, init?: RequestInit): Promise<Response> => {
    if (url === EVAL_URL) {
      const next = responses[evalBodies.length];
      evalBodies.push(JSON.parse(String(init?.body)));
      if (next === undefined) {
        unexpected.push(`unqueued eval #${evalBodies.length}`);
        return json(500, {});
      }

      return next.run.status === 200
        ? json(200, { results: next.run.results, trace: next.events.map((e) => e.event), traceTruncated: false, metrics: {}, durationMs: 4 })
        : json(422, { errors: next.run.errors.map(({ code, message, file, row, col, text }) => ({ code, message, severity: 'error', location: { file, row, col, text } })) });
    }

    if (url === '/api/v1/workspaces/w/files') {
      return json(200, [{ path: AUTHZ_PATH, etag: '"v1"' }]);
    }

    if (url === `/api/v1/workspaces/w/files/${AUTHZ_PATH}`) {
      return new Response(SAVED_TEXT, { status: 200, headers: { ETag: '"v1"' } });
    }

    unexpected.push(url);
    return new Response('', { status: 404 });
  };

  const store = new WorkspaceStore(new WorkspaceApi(fetchFn));
  const controller = new RunController(new EvalApi(fetchFn));
  const bridge = new EditorBridge();
  bridge.attach(new VersionedEditor());
  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  try {
    await act(async () => {
      await store.load('w');
      await store.open(AUTHZ_PATH);
      store.edit(AUTHZ_PATH, AUTHZ_TEXT);
      root.render(<RunDesigner store={store} controller={controller} bridge={bridge} blockModel={{ model, error: undefined }} />);
    });

    const button = () => container.querySelector<HTMLButtonElement>('.run-button')!;
    const runEnabledBeforeQuery = !button().disabled;
    act(() => {
      type(container.querySelector<HTMLInputElement>('input[aria-label="Query"]')!, data.query);
      type(container.querySelector<HTMLTextAreaElement>('textarea[aria-label="Input (JSON)"]')!, data.inputText);
    });

    const runs = [];
    for (const [index, response] of responses.entries()) {
      const before = controller.getSnapshot().outcome;
      const enabled = !button().disabled;
      await act(async () => {
        button().click();
        await settle(() => !controller.getSnapshot().running && controller.getSnapshot().outcome !== before);
      });

      runs.push({
        enabledBeforeClick: enabled,
        request: evalBodies[index] ?? null,
        events: response.events.map(({ at, event }) => ({
          op: event.op,
          at,
          location: event.location,
          insideRules: model.rules.filter((rule) => rangeContains(rule.range, rangeOfBlock(at))).map((rule) => rule.id),
        })),
        outcome: container.querySelector('[data-run-outcome]')?.getAttribute('data-run-outcome') ?? null,
        results: [...container.querySelectorAll('[data-run-result]')].map((node) => node.textContent),
        runAlerts: [...container.querySelectorAll('[data-run-panel] [role="alert"]')].map((node) => node.textContent),
        overlayNotice: container.querySelector('[data-overlay-notice]')?.textContent ?? null,
        problemsEmpty: container.querySelector('.problems-empty')?.textContent ?? null,
        problems: [...container.querySelectorAll('.problems > li')].map((node) => ({
          source: node.getAttribute('data-problem-source'),
          severity: [...node.classList].find((name) => name.startsWith('problem-')) ?? null,
          origin: node.querySelector('.problem-source')?.textContent ?? null,
          location: node.querySelector('.problem-location')?.textContent ?? null,
          code: node.querySelector('.problem-code')?.textContent ?? null,
          message: node.querySelector('.problem-message')?.textContent ?? null,
        })),
        blocks: blocks.map((block) => {
          const nodes = [...container.querySelectorAll(`[data-block-id="${block.id}"]`)];
          const node = nodes[0];
          return {
            id: block.id,
            ruleId: block.ruleId,
            isRule: block.isRule,
            nodes: nodes.length,
            trace: node?.getAttribute('data-trace') ?? null,
            traceClasses: node === undefined ? [] : [...node.classList].filter((name) => name.startsWith('trace-')),
            readOnly: node?.getAttribute('aria-readonly') === 'true',
            staleBadge: node !== undefined && node.querySelector(':scope > header [data-stale-badge]') !== null,
          };
        }),
      });
    }

    record({
      fixture: { path: AUTHZ_PATH, savedText: SAVED_TEXT, bufferText: AUTHZ_TEXT, version: AUTHZ_VERSION },
      runEnabledBeforeQuery,
      evalRequests: evalBodies.length,
      unexpected,
      runs,
    });
  } finally {
    act(() => root.unmount());
    container.remove();
    bridge.dispose();
  }
});
