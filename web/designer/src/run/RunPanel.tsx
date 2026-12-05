// The run panel (S6): query field, input JSON editor, Run button and the outcome of the last evaluation. Compile errors
// (422) are listed in the Problems panel, not here; this panel only says that the run failed to compile.

import { useSyncExternalStore } from 'react';
import type { EvalDiagnostic, EvalOutcome, TraceEvent } from './api';
import type { RunController } from './runController';

export const EVAL_DISABLED_TEXT = 'Evaluation is disabled on this host';
export const TIMED_OUT_TEXT = 'Evaluation timed out';
export const COMPILE_FAILED_TEXT = 'The policy did not compile; see the Problems panel.';
export const NO_RESULTS_TEXT = 'No results (undefined).';

export interface RunPanelProps {
  controller: RunController;
  /** Starts a run with the current buffers; the panel itself does not know the workspace. */
  onRun: () => void;
  /** Why the canvas overlay of the last trace is withheld, if it is. */
  overlayNotice?: string;
}

export function RunPanel({ controller, onRun, overlayNotice }: RunPanelProps) {
  const state = useSyncExternalStore(controller.subscribe, controller.getSnapshot);
  return (
    <div className="run" data-run-panel="">
      <form
        className="run-form"
        onSubmit={(event) => {
          event.preventDefault();
          onRun();
        }}
      >
        <label className="run-field">
          <span>Query</span>
          <input
            type="text"
            aria-label="Query"
            className="run-query"
            placeholder="data.authz.allow"
            value={state.query}
            onChange={(event) => controller.setQuery(event.target.value)}
          />
        </label>
        <label className="run-field">
          <span>Input (JSON)</span>
          <textarea
            aria-label="Input (JSON)"
            className="run-input"
            spellCheck={false}
            rows={4}
            placeholder='{"user": {"admin": true}}'
            value={state.inputText}
            aria-invalid={state.inputError !== undefined}
            onChange={(event) => controller.setInput(event.target.value)}
          />
        </label>
        {state.inputError !== undefined && (
          <p className="run-input-error" role="alert" data-input-error="">
            {state.inputError}
          </p>
        )}
        <button type="submit" className="run-button" disabled={!controller.canRun()} aria-busy={state.running}>
          {state.running ? 'Running…' : 'Run'}
        </button>
      </form>
      {state.disabled && (
        <p className="run-disabled" role="status" data-run-disabled="">
          {EVAL_DISABLED_TEXT}
        </p>
      )}
      {state.outcome !== undefined && <Outcome outcome={state.outcome} overlayNotice={overlayNotice} />}
    </div>
  );
}

function Outcome({ outcome, overlayNotice }: { outcome: EvalOutcome; overlayNotice: string | undefined }) {
  switch (outcome.kind) {
    case 'result':
      return (
        <div className="run-outcome" data-run-outcome="result">
          <div className="run-results" aria-label="Results">
            {outcome.results.length === 0 ? (
              <p data-run-result="">{NO_RESULTS_TEXT}</p>
            ) : (
              outcome.results.map((result, index) => (
                <pre key={index} className="run-result" data-run-result="">
                  {JSON.stringify(result, null, 2)}
                </pre>
              ))
            )}
          </div>
          <TraceSummary trace={outcome.trace} truncated={outcome.traceTruncated} durationMs={outcome.durationMs} />
          {overlayNotice !== undefined && <p className="run-note" data-overlay-notice="">{overlayNotice}</p>}
        </div>
      );
    case 'evalError':
      return (
        <div className="run-outcome" data-run-outcome="evalError">
          <div className="run-error" role="alert" data-run-error="">
            <DiagnosticLine diagnostic={outcome.error} />
          </div>
          <p data-run-result="">{NO_RESULTS_TEXT}</p>
          {/* The host's eval-error body is `{ results: [], error, durationMs }` with no trace, so the summary only
              appears if a trace was actually sent. */}
          {outcome.trace.length > 0 && <TraceSummary trace={outcome.trace} truncated={false} durationMs={outcome.durationMs} />}
          {overlayNotice !== undefined && <p className="run-note" data-overlay-notice="">{overlayNotice}</p>}
        </div>
      );
    case 'compileErrors':
      return (
        <div className="run-outcome" data-run-outcome="compileErrors">
          <p className="run-error" role="alert">
            {COMPILE_FAILED_TEXT} ({outcome.errors.length} {outcome.errors.length === 1 ? 'error' : 'errors'})
          </p>
        </div>
      );
    case 'timeout':
      return (
        <div className="run-outcome" data-run-outcome="timeout">
          <p className="run-error" role="alert">
            {TIMED_OUT_TEXT}: {outcome.message}
          </p>
        </div>
      );
    case 'disabled':
      return <div className="run-outcome" data-run-outcome="disabled" />;
    case 'failed':
      return (
        <div className="run-outcome" data-run-outcome="failed">
          <p className="run-error" role="alert">
            Evaluation request failed{outcome.status > 0 ? ` (${outcome.status}${outcome.code === undefined ? '' : ` ${outcome.code}`})` : ''}:{' '}
            {outcome.message}
          </p>
        </div>
      );
  }
}

function TraceSummary({ trace, truncated, durationMs }: { trace: readonly TraceEvent[]; truncated: boolean; durationMs: number }) {
  return (
    <p className="run-trace-summary" data-trace-summary="">
      Trace: {trace.length} {trace.length === 1 ? 'event' : 'events'}
      {truncated ? ' (truncated)' : ''} · {Math.round(durationMs)} ms
    </p>
  );
}

export function DiagnosticLine({ diagnostic }: { diagnostic: EvalDiagnostic }) {
  const location = diagnostic.location;
  return (
    <>
      {location !== undefined && (
        <span className="problem-location">
          {location.file}:{location.row}:{location.col}
        </span>
      )}{' '}
      <code className="problem-code">{diagnostic.code}</code> <span className="problem-message">{diagnostic.message}</span>
    </>
  );
}
