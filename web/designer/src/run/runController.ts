// Run panel state (S6): the query and input JSON being edited, and the outcome of the last `POST /api/v1/eval` together
// with the exact buffers it evaluated, which the trace overlay needs to map locations onto the current block ranges.

import type { WorkspaceState } from '../workspace/store';
import { DEFAULT_TIMEOUT_MS, EvalApi, type EvalModule, type EvalOutcome, type EvalRequest } from './api';

/**
 * What the user sees: every loaded `.rego` buffer goes in `modules` (S6 note), saved or not, so the host's overlay of
 * request modules on saved files evaluates exactly the editor text. Files never opened are read from the workspace.
 */
export function runTargetOf(workspace: WorkspaceState): RunTarget {
  return {
    workspaceId: workspace.workspaceId,
    modules: workspace.files
      .filter((file) => file.buffer !== undefined && file.path.endsWith('.rego'))
      .map((file) => ({ path: file.path, text: file.buffer! })),
  };
}

/** The text the last run evaluated for `path`, or `undefined` when that run did not send it. */
export function sentText(state: RunState, path: string | undefined): string | undefined {
  return path === undefined ? undefined : state.sentModules?.find((module) => module.path === path)?.text;
}

export interface RunState {
  query: string;
  /** The input editor's text; empty means "no input". */
  inputText: string;
  /** The input text does not parse as JSON; the run is not sent. */
  inputError?: string;
  running: boolean;
  outcome?: EvalOutcome;
  /** The modules the last completed run sent, so the overlay is only drawn while the buffer still matches. */
  sentModules?: readonly EvalModule[];
  /** Set once the host answered `503 opanet_eval_disabled`; the Run button stays disabled. */
  disabled: boolean;
}

export interface RunTarget {
  workspaceId: string | undefined;
  /** The unsaved (or loaded) buffers to evaluate instead of the saved files of the same paths. */
  modules: EvalModule[];
}

export class RunController {
  private state: RunState = { query: '', inputText: '', running: false, disabled: false };
  private readonly listeners = new Set<() => void>();
  private readonly api: EvalApi;
  private readonly timeoutMs: number;

  constructor(api: EvalApi = new EvalApi(), timeoutMs = DEFAULT_TIMEOUT_MS) {
    this.api = api;
    this.timeoutMs = timeoutMs;
  }

  readonly getSnapshot = (): RunState => this.state;

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  setQuery(query: string): void {
    this.set({ ...this.state, query });
  }

  setInput(inputText: string): void {
    this.set({ ...this.state, inputText, inputError: undefined });
  }

  canRun(): boolean {
    return !this.state.running && !this.state.disabled && this.state.query.trim().length > 0;
  }

  /** Sends the query, input and `target.modules` with `trace: "full"`; one run at a time. */
  async run(target: RunTarget): Promise<void> {
    if (!this.canRun()) {
      return;
    }

    let input: unknown;
    const inputText = this.state.inputText.trim();
    if (inputText.length > 0) {
      try {
        input = JSON.parse(inputText);
      } catch (error) {
        this.set({ ...this.state, inputError: `Input is not valid JSON: ${error instanceof Error ? error.message : String(error)}` });
        return;
      }
    }

    const modules = target.modules.map((module) => ({ ...module }));
    const request: EvalRequest = {
      modules,
      query: this.state.query.trim(),
      trace: 'full',
      timeoutMs: this.timeoutMs,
    };
    if (target.workspaceId !== undefined) {
      request.workspaceId = target.workspaceId;
    }

    if (inputText.length > 0) {
      request.input = input;
    }

    this.set({ ...this.state, running: true, inputError: undefined });
    const outcome = await this.api.evaluate(request);
    this.set({
      ...this.state,
      running: false,
      outcome,
      sentModules: modules,
      disabled: this.state.disabled || outcome.kind === 'disabled',
    });
  }

  private set(state: RunState): void {
    this.state = state;
    this.listeners.forEach((listener) => listener());
  }
}
