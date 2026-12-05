// Wires the run panel to the canvas and Problems panel (S6 steps 7-8): the trace overlay for the active document and
// the compile errors of the last run.

import { useMemo, useSyncExternalStore } from 'react';
import type { ModuleModel } from '../lsp/protocol';
import type { EvalDiagnostic } from './api';
import { type RunController, type RunState, sentText } from './runController';
import { buildTraceOverlay, type TraceOverlay } from './traceOverlay';

export interface RunView {
  state: RunState;
  /** Fired / failed / not-reached per fresh block of the active document; `undefined` when there is nothing to draw. */
  overlay: TraceOverlay | undefined;
  /** The active buffer changed since it was evaluated, so the overlay is withheld. */
  overlayOutdated: boolean;
  /** The `422` compile errors of the last run, for the Problems panel. */
  runErrors: readonly EvalDiagnostic[] | undefined;
}

/**
 * The overlay maps locations of the evaluated text onto the current `ModuleModel` ranges, so it is drawn only while
 * the active buffer is still exactly the text that was evaluated.
 */
export function useRunView(
  controller: RunController,
  activePath: string | undefined,
  activeBuffer: string | undefined,
  model: ModuleModel | undefined,
): RunView {
  const state = useSyncExternalStore(controller.subscribe, controller.getSnapshot);
  const evaluatedText = sentText(state, activePath);
  const overlayOutdated = evaluatedText !== undefined && activeBuffer !== evaluatedText;
  const overlay = useMemo(() => {
    const outcome = state.outcome;
    if (activePath === undefined || overlayOutdated || (outcome?.kind !== 'result' && outcome?.kind !== 'evalError')) {
      return undefined;
    }

    return buildTraceOverlay(model, outcome.trace, activePath, evaluatedText);
  }, [state.outcome, activePath, overlayOutdated, model, evaluatedText]);
  const runErrors = state.outcome?.kind === 'compileErrors' ? state.outcome.errors : undefined;
  return { state, overlay, overlayOutdated, runErrors };
}
