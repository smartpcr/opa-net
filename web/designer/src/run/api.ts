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
  /**
   * `408 eval_cancel_error`. No timeout value is carried: the host clamps the requested `timeoutMs` to
   * `Designer:MaxEvalTimeoutMs`, so only its `message` names the timeout that actually applied.
   */
  | { kind: 'timeout'; message: string }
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
    return parseOutcome(response, body);
  }
}

export const UNEXPECTED_RESPONSE_CODE = 'opanet_unexpected_response';
export const EVAL_CANCEL_CODE = 'eval_cancel_error';

/**
 * Maps a response to its contracted outcome. A body that does not have the contracted shape for its status is
 * reported as `failed` with {@link UNEXPECTED_RESPONSE_CODE}, never as a success-shaped default: an empty `200 {}`
 * must not read as "the policy is undefined", nor a malformed `422` as "no compile errors".
 */
function parseOutcome(response: Response, body: JsonObject | undefined): EvalOutcome {
  const malformed = (what: string): EvalOutcome => ({
    kind: 'failed',
    status: response.status,
    code: UNEXPECTED_RESPONSE_CODE,
    message: `Unexpected ${response.status} response from ${EVAL_URL}: ${what}.`,
  });

  switch (response.status) {
    case 200: {
      if (body === undefined) {
        return malformed('the body is not a JSON object');
      }

      if (!Array.isArray(body.results)) {
        return malformed('`results` is missing or not an array');
      }

      if (typeof body.durationMs !== 'number') {
        return malformed('`durationMs` is missing or not a number');
      }

      const trace = body.trace === undefined ? [] : body.trace;
      if (!Array.isArray(trace) || !trace.every(isTraceEvent)) {
        return malformed('`trace` is not an array of trace events');
      }

      if (body.error !== undefined && body.error !== null) {
        if (!isDiagnostic(body.error) || body.results.length > 0) {
          return malformed('`error` is not a diagnostic with empty `results`');
        }

        return { kind: 'evalError', error: body.error, trace, durationMs: body.durationMs };
      }

      if (body.traceTruncated !== undefined && typeof body.traceTruncated !== 'boolean') {
        return malformed('`traceTruncated` is not a boolean');
      }

      if (body.bindings !== undefined && (!Array.isArray(body.bindings) || !body.bindings.every(isObject))) {
        return malformed('`bindings` is not an array of objects');
      }

      if (body.metrics !== undefined && !isObject(body.metrics)) {
        return malformed('`metrics` is not an object');
      }

      return {
        kind: 'result',
        results: body.results,
        bindings: body.bindings as Record<string, unknown>[] | undefined,
        trace,
        traceTruncated: body.traceTruncated === true,
        metrics: (body.metrics as EvalMetrics | undefined) ?? {},
        durationMs: body.durationMs,
      };
    }
    case 422:
      if (body === undefined || !Array.isArray(body.errors) || body.errors.length === 0 || !body.errors.every(isDiagnostic)) {
        return malformed('`errors` is not a non-empty array of diagnostics');
      }

      return { kind: 'compileErrors', errors: body.errors };
    case 408:
      if (body?.code !== EVAL_CANCEL_CODE) {
        return malformed(`expected code ${EVAL_CANCEL_CODE}`);
      }

      return { kind: 'timeout', message: messageOf(body, response) };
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

const TRACE_OPS: ReadonlySet<string> = new Set<TraceOpName>(['enter', 'exit', 'eval', 'redo', 'fail', 'note', 'unify', 'index']);

function isObject(value: unknown): value is JsonObject {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isLocation(value: unknown): value is EvalLocation {
  return (
    isObject(value) &&
    typeof value.file === 'string' &&
    Number.isInteger(value.row) &&
    Number.isInteger(value.col) &&
    typeof value.text === 'string'
  );
}

function isDiagnostic(value: unknown): value is EvalDiagnostic {
  return (
    isObject(value) &&
    typeof value.code === 'string' &&
    typeof value.message === 'string' &&
    (value.location === undefined || isLocation(value.location))
  );
}

function isTraceEvent(value: unknown): value is TraceEvent {
  return (
    isObject(value) &&
    typeof value.op === 'string' &&
    TRACE_OPS.has(value.op) &&
    Number.isInteger(value.queryId) &&
    Number.isInteger(value.parentId) &&
    typeof value.node === 'string' &&
    isObject(value.locals) &&
    (value.message === undefined || typeof value.message === 'string') &&
    (value.location === undefined || isLocation(value.location))
  );
}

type JsonObject = Record<string, unknown>;

async function readJson(response: Response): Promise<JsonObject | undefined> {
  try {
    const value: unknown = await response.json();
    return isObject(value) ? value : undefined;
  } catch {
    // The host serves index.html for unmapped routes; a non-JSON body is reported as `failed`.
    return undefined;
  }
}

function messageOf(body: JsonObject | undefined, response: Response): string {
  return typeof body?.message === 'string' ? body.message : `${response.status} ${response.statusText}`.trim();
}
