// Client for `POST /api/v1/eval` (architecture.md 4.5, sequence S6; outcomes: tech-spec 7.1). Every response the host
// contracts is mapped to one `EvalOutcome`, so the run panel never inspects status codes itself.

import type { FetchLike } from '../workspace/api';

export const EVAL_URL = '/api/v1/eval';

/** The timeout the run panel requests (S6 step 1); the host clamps it to `Designer:MaxEvalTimeoutMs`. */
export const DEFAULT_TIMEOUT_MS = 5000;

export const EVAL_DISABLED_CODE = 'opanet_eval_disabled';

/** A location in OPA coordinates: 1-based `row`, 1-based `col` counted in code points, and the node's source text. */
export interface EvalLocation {
  file: string;
  row: number;
  col: number;
  text: string;
}

/** An OPA diagnostic as the host writes it (`code`, `message`, `severity`, optional `location`). */
export interface EvalDiagnostic {
  code: string;
  message: string;
  severity?: string;
  location?: EvalLocation;
}

export type TraceOpName = 'enter' | 'exit' | 'eval' | 'redo' | 'fail' | 'note' | 'unify' | 'index';

export interface TraceEvent {
  op: TraceOpName;
  queryId: number;
  parentId: number;
  node: string;
  location?: EvalLocation;
  locals?: Record<string, unknown>;
  message?: string;
}

export interface EvalMetrics {
  evalMs?: number;
  ruleEvaluations?: number;
  builtinCalls?: number;
  cacheHits?: number;
}

/** An unsaved buffer sent in `modules`; the host overlays it on the saved file of the same path. */
export interface EvalModule {
  path: string;
  text: string;
}

export interface EvalRequest {
  workspaceId?: string;
  modules: EvalModule[];
  query: string;
  /** Omitted when the input editor is empty, so the query sees no `input`. */
  input?: unknown;
  trace: 'off' | 'notes' | 'full';
  timeoutMs: number;
}

export type EvalOutcome =
  | {
      kind: 'result';
      results: unknown[];
      bindings?: Record<string, unknown>[];
      trace: TraceEvent[];
      traceTruncated: boolean;
      metrics: EvalMetrics;
      durationMs: number;
    }
  /** `200 { results: [], error }`: an evaluation-time policy error, shown next to the trace. */
  | { kind: 'evalError'; error: EvalDiagnostic; trace: TraceEvent[]; durationMs: number }
  /** `422 { errors }`: parse and compile errors, routed to the Problems panel. */
  | { kind: 'compileErrors'; errors: EvalDiagnostic[] }
  /** `408 eval_cancel_error`. */
  | { kind: 'timeout'; timeoutMs: number; message: string }
  /** `503 opanet_eval_disabled`: the `Designer:EvalEnabled` kill switch is off. */
  | { kind: 'disabled'; message: string }
  /** Any other status, or a network failure. */
  | { kind: 'failed'; status: number; code?: string; message: string };

export class EvalApi {
  private readonly fetchFn: FetchLike;

  constructor(fetchFn: FetchLike = (input, init) => fetch(input, init)) {
    this.fetchFn = fetchFn;
  }

  async evaluate(request: EvalRequest): Promise<EvalOutcome> {
    let response: Response;
    try {
      response = await this.fetchFn(EVAL_URL, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify(request),
      });
    } catch (error) {
      return { kind: 'failed', status: 0, message: error instanceof Error ? error.message : String(error) };
    }

    const body = await readJson(response);
    switch (response.status) {
      case 200:
        if (body === undefined) {
          return {
            kind: 'failed',
            status: response.status,
            code: 'opanet_unexpected_response',
            message: `Evaluation API not available: ${EVAL_URL} did not return JSON.`,
          };
        }

        if (body.error !== undefined && body.error !== null) {
          return {
            kind: 'evalError',
            error: body.error as EvalDiagnostic,
            trace: asArray<TraceEvent>(body.trace),
            durationMs: asNumber(body.durationMs),
          };
        }

        return {
          kind: 'result',
          results: asArray<unknown>(body.results),
          bindings: Array.isArray(body.bindings) ? (body.bindings as Record<string, unknown>[]) : undefined,
          trace: asArray<TraceEvent>(body.trace),
          traceTruncated: body.traceTruncated === true,
          metrics: (body.metrics as EvalMetrics | undefined) ?? {},
          durationMs: asNumber(body.durationMs),
        };
      case 422:
        return { kind: 'compileErrors', errors: asArray<EvalDiagnostic>(body?.errors) };
      case 408:
        return { kind: 'timeout', timeoutMs: request.timeoutMs, message: messageOf(body, response) };
      case 503:
        if (body?.code === EVAL_DISABLED_CODE) {
          return { kind: 'disabled', message: messageOf(body, response) };
        }

        break;
    }

    return {
      kind: 'failed',
      status: response.status,
      code: typeof body?.code === 'string' ? body.code : undefined,
      message: messageOf(body, response),
    };
  }
}

type JsonObject = Record<string, unknown>;

async function readJson(response: Response): Promise<JsonObject | undefined> {
  try {
    const value: unknown = await response.json();
    return typeof value === 'object' && value !== null && !Array.isArray(value) ? (value as JsonObject) : undefined;
  } catch {
    // The host serves index.html for unmapped routes; a non-JSON body is reported as `failed`.
    return undefined;
  }
}

function messageOf(body: JsonObject | undefined, response: Response): string {
  return typeof body?.message === 'string' ? body.message : `${response.status} ${response.statusText}`.trim();
}

function asArray<T>(value: unknown): T[] {
  return Array.isArray(value) ? (value as T[]) : [];
}

function asNumber(value: unknown): number {
  return typeof value === 'number' ? value : 0;
}
