// QA-owned fixture for the Stage 8.4 run panel / trace overlay E2E spec: the `authz.rego` text the user has edited
// (unsaved), and a `ModuleModel` over it. Every range is located in AUTHZ_TEXT by its snippet (never hand-counted), so
// an OPA trace location built from a block's range carries exactly that block's source text. Block ids:
//   r1 allow (boolean)  > b2 (all) > b3, b4, b5 (compare)
//   r6 audit (set)      > b7 (all) > b8 (assign)
//   r9 labels (code)

import type { ModuleModel, Operand, OperandKind, Position, Range, RuleBlock } from '../../lsp/protocol';

export const AUTHZ_PATH = 'policies/authz.rego';
export const AUTHZ_URI = 'file:///workspaces/w/policies/authz.rego';
export const AUTHZ_VERSION = 7;

/** The text last saved on the host; the user's buffer (AUTHZ_TEXT) differs, so a run must send the buffer. */
export const SAVED_TEXT = 'package authz\n';

export const AUTHZ_TEXT = [
  'package authz',
  '',
  'allow if {',
  '  input.method == "GET"',
  '  input.user.role == "admin"',
  '  input.user.active == true',
  '}',
  '',
  'audit contains msg if {',
  '  msg := input.user.name',
  '}',
  '',
  'labels[k] := v if {',
  '  some k, v in input.labels',
  '}',
  '',
].join('\n');

export function positionAt(offset: number): Position {
  const before = AUTHZ_TEXT.slice(0, offset);
  const line = before.split('\n').length - 1;
  return { line, character: offset - (before.lastIndexOf('\n') + 1) };
}

function offsetOf(snippet: string, anchor?: string): number {
  const from = anchor === undefined ? 0 : AUTHZ_TEXT.indexOf(anchor);
  const offset = from < 0 ? -1 : AUTHZ_TEXT.indexOf(snippet, from);
  if (offset < 0) {
    throw new Error(`"${snippet}" (after "${anchor ?? ''}") is not in authz.rego.`);
  }

  return offset;
}

function at(snippet: string, anchor?: string): Range {
  const start = offsetOf(snippet, anchor);
  return { start: positionAt(start), end: positionAt(start + snippet.length) };
}

/** From `start` through the end of the first `end` that follows it. */
function between(start: string, end: string): Range {
  const from = offsetOf(start);
  const to = AUTHZ_TEXT.indexOf(end, from + start.length);
  if (to < 0) {
    throw new Error(`"${end}" does not follow "${start}" in authz.rego.`);
  }

  return { start: positionAt(from), end: positionAt(to + end.length) };
}

function operand(kind: OperandKind, text: string, anchor: string): Operand {
  return { kind, text, range: at(text, anchor) };
}

/** The source slice a range covers. */
export function sliceOf(range: Range): string {
  const lines = AUTHZ_TEXT.split('\n');
  const offset = (p: Position) => lines.slice(0, p.line).reduce((sum, line) => sum + line.length + 1, 0) + p.character;
  return AUTHZ_TEXT.slice(offset(range.start), offset(range.end));
}

const LABELS_TEXT = sliceOf(between('labels[k] := v if {', '\n}'));

export function authzModel(overrides: Partial<ModuleModel> = {}): ModuleModel {
  const allow = 'allow if {';
  const audit = 'audit contains msg if {';
  const compare = (id: string, left: string, op: string, right: string, rightKind: OperandKind) => ({
    id,
    kind: 'compare' as const,
    op,
    left: operand('ref', left, allow),
    right: operand(rightKind, right, `${left} ${op} `),
    range: at(`${left} ${op} ${right}`, allow),
  });
  const rules: RuleBlock[] = [
    {
      id: 'r1',
      kind: 'boolean',
      name: 'allow',
      range: between(allow, '\n}'),
      text: null,
      readOnly: false,
      body: {
        id: 'b2',
        kind: 'all',
        explicitBody: true,
        range: between('input.method', 'input.user.active == true'),
        children: [
          compare('b3', 'input.method', '==', '"GET"', 'literal'),
          compare('b4', 'input.user.role', '==', '"admin"', 'literal'),
          compare('b5', 'input.user.active', '==', 'true', 'literal'),
        ],
      },
    } as RuleBlock,
    {
      id: 'r6',
      kind: 'set',
      name: 'audit',
      range: between(audit, '\n}'),
      text: null,
      readOnly: false,
      body: {
        id: 'b7',
        kind: 'all',
        explicitBody: true,
        range: at('msg := input.user.name', audit),
        children: [{ id: 'b8', kind: 'assign', name: 'msg', value: operand('ref', 'input.user.name', audit), range: at('msg := input.user.name', audit) }],
      },
    } as RuleBlock,
    { id: 'r9', kind: 'code', name: 'labels', range: between('labels[k] := v if {', '\n}'), text: LABELS_TEXT, readOnly: true, body: null },
  ];
  return {
    uri: AUTHZ_URI,
    version: AUTHZ_VERSION,
    regoVersion: 2,
    package: 'authz',
    staleScope: 'none',
    staleRuleIds: [],
    stale: false,
    rules,
    ...overrides,
  };
}

export interface FixtureBlock {
  id: string;
  ruleId: string;
  isRule: boolean;
  range: Range;
}

/** Every rule and condition block, outermost first. */
export function blocksOf(model: ModuleModel): FixtureBlock[] {
  const blocks: FixtureBlock[] = [];
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  const visit = (block: any, ruleId: string) => {
    blocks.push({ id: block.id, ruleId, isRule: false, range: block.range });
    for (const child of block.children ?? []) {
      visit(child, ruleId);
    }

    if (block.body !== undefined && block.body !== null) {
      visit(block.body, ruleId);
    }
  };
  for (const rule of model.rules) {
    blocks.push({ id: rule.id, ruleId: rule.id, isRule: true, range: rule.range });
    if (rule.body !== null) {
      visit(rule.body, rule.id);
    }
  }

  return blocks;
}

export function rangeContains(outer: Range, inner: Range): boolean {
  const cmp = (a: Position, b: Position) => (a.line !== b.line ? a.line - b.line : a.character - b.character);
  return cmp(outer.start, inner.start) <= 0 && cmp(inner.end, outer.end) <= 0;
}
