// Trace overlay (S6 steps 7-8): maps each `TraceEvent.location` to a block id through the current `ModuleModel` ranges
// and derives fired / failed / not-reached per block. Only fresh, modelled blocks take part (architecture.md 3.6.3
// rule 3): stale rules show cached ranges that may not match the evaluated text, and `code` rules and conditions are
// not modelled, so neither ever carries an overlay state, and events inside them are never attributed elsewhere.

import { childrenOf, comparePositions, isGroup, isModuleStale, isRuleInteractive, isRuleStale, type AnyBlock } from '../canvas/model';
import type { BlockId, ConditionBlock, ModuleModel, Position, Range, RuleBlock } from '../lsp/protocol';
import type { EvalLocation, TraceEvent } from './api';

export type TraceState = 'fired' | 'failed' | 'not-reached';

export type TraceOverlay = ReadonlyMap<BlockId, TraceState>;

interface Counts {
  enter: number;
  exit: number;
  eval: number;
  redo: number;
  fail: number;
}

/** Workspace paths compare without a leading `./` or `/`, as the host canonicalizes module paths. */
export function samePath(a: string, b: string): boolean {
  const normalize = (path: string) => path.replace(/\\/g, '/').replace(/^(\.\/|\/)+/, '');
  return normalize(a) === normalize(b);
}

/**
 * Converts an OPA location (1-based row, 1-based column in code points) to an LSP range (0-based, UTF-16), using the
 * text that was evaluated to translate code points; the end follows the location's own `text`.
 */
export function locationToRange(location: EvalLocation, sourceText: string | undefined): Range {
  const line = Math.max(0, location.row - 1);
  const codePoints = Math.max(0, location.col - 1);
  let character = codePoints;
  const lineText = sourceText?.split('\n')[line];
  if (lineText !== undefined) {
    character = 0;
    let seen = 0;
    for (const symbol of lineText) {
      if (seen === codePoints) {
        break;
      }

      character += symbol.length;
      seen++;
    }

    character += codePoints - seen;
  }

  const textLines = location.text.split('\n');
  const end: Position =
    textLines.length === 1
      ? { line, character: character + location.text.length }
      : { line: line + textLines.length - 1, character: textLines[textLines.length - 1]!.length };
  return { start: { line, character }, end };
}

function rangeWithin(outer: Range, inner: Range): boolean {
  return comparePositions(outer.start, inner.start) <= 0 && comparePositions(inner.end, outer.end) <= 0;
}

function rangesEqual(a: Range, b: Range): boolean {
  return comparePositions(a.start, b.start) === 0 && comparePositions(a.end, b.end) === 0;
}

/**
 * The innermost fresh, modelled block whose range contains `range`, and whether its range is exactly `range`. Returns
 * `undefined` outside every fresh rule and inside `code` rules or `code` conditions.
 */
export function blockForRange(model: ModuleModel, range: Range): { id: BlockId; exact: boolean } | undefined {
  if (isModuleStale(model)) {
    return undefined;
  }

  const rule = model.rules.find((candidate) => !isRuleStale(model, candidate) && rangeWithin(candidate.range, range));
  if (rule === undefined || !isRuleInteractive(model, rule)) {
    return undefined;
  }

  let found: AnyBlock = rule;
  let level: ConditionBlock[] = childrenOf(rule, true);
  for (;;) {
    const next = level.find((child) => rangeWithin(child.range, range));
    if (next === undefined) {
      return { id: found.id, exact: rangesEqual(found.range, range) };
    }

    if (next.kind === 'code') {
      return undefined;
    }

    found = next;
    level = childrenOf(next, false);
  }
}

const COUNTED_OPS = new Set(['enter', 'exit', 'eval', 'redo', 'fail']);

function emptyCounts(): Counts {
  return { enter: 0, exit: 0, eval: 0, redo: 0, fail: 0 };
}

/**
 * Fired when the block produced a solution at least once: an `exit` (rule or body), a `redo` (OPA traces Redo only
 * after an expression succeeded) or more evaluations than failures. Failed when it was reached but never succeeded.
 */
function stateOf(counts: Counts): TraceState | undefined {
  if (counts.exit > 0 || counts.redo > 0 || counts.eval > counts.fail) {
    return 'fired';
  }

  return counts.enter + counts.eval + counts.fail > 0 ? 'failed' : undefined;
}

/**
 * Builds the overlay for the document at `path` from `trace`. `sourceText` is the text that was evaluated for that
 * document. An empty trace (tracing off) yields no overlay at all, rather than marking every block not reached. An
 * incomplete trace (`truncated`: capped by the host, or cut short by an evaluation error) also yields none: a prefix
 * cannot tell a pending block from a fired one, nor an unseen block from one that was never reached.
 */
export function buildTraceOverlay(
  model: ModuleModel | undefined,
  trace: readonly TraceEvent[],
  path: string,
  sourceText: string | undefined,
  truncated = false,
): TraceOverlay {
  const overlay = new Map<BlockId, TraceState>();
  if (model === undefined || truncated || trace.length === 0 || isModuleStale(model)) {
    return overlay;
  }

  // Exact-range events decide a block's state; events only contained in it (sub-expressions the compiler rewrote, a
  // rule's head) are the fallback, so a successful nested call cannot mark a failed comparison as fired.
  const exact = new Map<BlockId, Counts>();
  const contained = new Map<BlockId, Counts>();
  for (const event of trace) {
    if (!COUNTED_OPS.has(event.op) || event.location === undefined || !samePath(event.location.file, path)) {
      continue;
    }

    const match = blockForRange(model, locationToRange(event.location, sourceText));
    if (match === undefined) {
      continue;
    }

    const table = match.exact ? exact : contained;
    const counts = table.get(match.id) ?? emptyCounts();
    counts[event.op as keyof Counts]++;
    table.set(match.id, counts);
  }

  const visit = (block: AnyBlock, isRule: boolean): TraceState => {
    const children = childrenOf(block, isRule).filter((child) => child.kind !== 'code');
    const childStates = children.map((child) => visit(child, false));
    const own = stateOf(exact.get(block.id) ?? emptyCounts()) ?? stateOf(contained.get(block.id) ?? emptyCounts());
    const state = own ?? derive(block, isRule, childStates);
    overlay.set(block.id, state);
    return state;
  };

  model.rules
    .filter((rule: RuleBlock) => isRuleInteractive(model, rule))
    .forEach((rule) => visit(rule, true));
  return overlay;
}

/** The state of a block with no events of its own, from its children's states. */
function derive(block: AnyBlock, isRule: boolean, children: TraceState[]): TraceState {
  if (children.length === 0 || children.every((state) => state === 'not-reached')) {
    return 'not-reached';
  }

  if (isRule || !isGroup(block as ConditionBlock)) {
    return children[0]!;
  }

  const fired = children.filter((state) => state === 'fired').length;
  switch ((block as ConditionBlock).kind) {
    case 'any':
      return fired > 0 ? 'fired' : 'failed';
    case 'none':
      return fired === 0 ? 'fired' : 'failed';
    default:
      return fired === children.length ? 'fired' : 'failed';
  }
}
