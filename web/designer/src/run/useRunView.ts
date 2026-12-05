// Wires the run panel to the canvas and Problems panel (S6 steps 7-8): the trace overlay for the active document and
// the compile errors of the last run.

import { useMemo, useSyncExternalStore } from 'react';
import type { BlockModelSnapshot } from '../canvas/blockModelSource';
import type { EvalDiagnostic } from './api';
import { type RunController, type RunState, sentText } from './runController';
import { buildTraceOverlay, type TraceOverlay } from './traceOverlay';

/** Why the last run's trace is not drawn on the canvas. */
export const OVERLAY_NOTICE = {
  outdated: 'The text changed since this run; run again to refresh the canvas overlay.',
  pending: 'Waiting for the block model of the evaluated text before drawing the trace on the canvas.',
  refreshFailed: 'The block model could not be refreshed, so the trace is not drawn on the canvas.',
  truncated: 'The trace was truncated, so block outcomes are incomplete and are not drawn on the canvas.',
  evalError: 'Evaluation stopped with an error, so block outcomes are incomplete and are not drawn on the canvas.',
} as const;

/** The document the canvas shows: its workspace path, LSP URI and current editor buffer. */
export interface ActiveDocument {
  path: string;
  uri: string;
  buffer: string | undefined;
}

export interface RunView {
  state: RunState;
  /** Fired / failed / not-reached per fresh block of the active document; `undefined` when there is nothing to draw. */
  overlay: TraceOverlay | undefined;
  /** Set when the last run has a trace for the active document that is withheld from the canvas, and why. */
  overlayNotice: string | undefined;
  /** The `422` compile errors of the last run, for the Problems panel. */
  runErrors: readonly EvalDiagnostic[] | undefined;
}

/**
 * The overlay maps locations in the evaluated text onto `ModuleModel` ranges, so it is drawn only on a projection of
 * exactly the evaluated document: same URI, same document version, no failed refresh since, and an editor buffer that
 * still equals the evaluated text. Until the projection of that version arrives (diagnostics, then `rego/blockModel`),
 * an older retained model is never used: its ranges describe other text and would mark the wrong blocks.
 */
export function useRunView(controller: RunController, document: ActiveDocument | undefined, blockModel: BlockModelSnapshot): RunView {
  const state = useSyncExternalStore(controller.subscribe, controller.getSnapshot);
  const { overlay, overlayNotice } = useMemo(() => {
    const outcome = state.outcome;
    const evaluatedText = sentText(state, document?.path);
    if (document === undefined || evaluatedText === undefined || (outcome?.kind !== 'result' && outcome?.kind !== 'evalError')) {
      return { overlay: undefined, overlayNotice: undefined };
    }

    const withheld = (notice: string) => ({ overlay: undefined, overlayNotice: notice });
    if (outcome.kind === 'evalError') {
      // The host sends no trace with an eval error; only a partial trace has block outcomes to call incomplete.
      return outcome.trace.length > 0 ? withheld(OVERLAY_NOTICE.evalError) : { overlay: undefined, overlayNotice: undefined };
    }

    if (outcome.traceTruncated) {
      return withheld(OVERLAY_NOTICE.truncated);
    }

    if (outcome.trace.length === 0) {
      return { overlay: undefined, overlayNotice: undefined };
    }

    const evaluatedVersion = state.sentVersions?.[document.path];
    const { model, error } = blockModel;
    if (document.buffer !== evaluatedText || (evaluatedVersion !== undefined && model !== undefined && model.uri === document.uri && model.version > evaluatedVersion)) {
      return withheld(OVERLAY_NOTICE.outdated);
    }

    if (error !== undefined) {
      return withheld(OVERLAY_NOTICE.refreshFailed);
    }

    if (evaluatedVersion === undefined || model === undefined || model.uri !== document.uri || model.version !== evaluatedVersion) {
      return withheld(OVERLAY_NOTICE.pending);
    }

    return {
      overlay: buildTraceOverlay(model, outcome.trace, document.path, evaluatedText, outcome.traceTruncated),
      overlayNotice: undefined,
    };
  }, [state, document, blockModel]);
  const runErrors = state.outcome?.kind === 'compileErrors' ? state.outcome.errors : undefined;
  return { state, overlay, overlayNotice, runErrors };
}
