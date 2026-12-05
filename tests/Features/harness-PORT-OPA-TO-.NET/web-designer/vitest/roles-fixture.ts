// QA-owned fixture for the Stage 8.2 read-only canvas E2E specs: the `roles.rego` source and a `ModuleModel` over it
// holding every rule kind, every condition kind and every operand kind. Every range is located in ROLES_TEXT by its
// snippet (never hand-counted), so a Monaco cursor placed on a snippet lies inside exactly the blocks that cover it.

import type { ConditionBlock, ModuleModel, Operand, OperandKind, Position, Range, RuleBlock } from '../../lsp/protocol';

export const ROLES_URI = 'file:///workspaces/w/policies/roles.rego';

export const ROLES_TEXT = [
  'package roles',
  '',
  'allow if {',
  '  input.user.role == "admin"',
  '  input.action in object.keys(data.actions)',
  '  not startswith($"{input.path}/", "/admin")',
  '  some g in input.user.groups',
  '  every t in input.tags {',
  '    t != __slot_1__',
  '  }',
  '  y := [n | some n in input.ns]',
  '  x = input.y with input as {"y": 1}',
  '}',
  '',
  'audit contains msg if {',
  '  msg := "audit"',
  '}',
  '',
  'max_age := 18 if input.age > 18',
  '',
  'owners[name] := "x" if {',
  '  name := input.owner',
  '}',
  '',
  'is_admin(user) if user.role == "admin"',
  '',
  'default allow := false',
  '',
  'labels[k] := v if {',
  '  some k, v in input.labels',
  '  v = data.allowed[k]',
  '}',
  '',
].join('\n');

/** The 0-based LSP position of a character offset in ROLES_TEXT. */
export function positionAt(offset: number): Position {
  const before = ROLES_TEXT.slice(0, offset);
  const line = before.split('\n').length - 1;
  return { line, character: offset - (before.lastIndexOf('\n') + 1) };
}

/** The offset of `snippet`, searched from the first occurrence of `anchor` (or the start); throws when absent. */
export function offsetOf(snippet: string, anchor?: string): number {
  const from = anchor === undefined ? 0 : ROLES_TEXT.indexOf(anchor);
  const offset = from < 0 ? -1 : ROLES_TEXT.indexOf(snippet, from);
  if (offset < 0) {
    throw new Error(`"${snippet}" (after "${anchor ?? ''}") is not in roles.rego.`);
  }

  return offset;
}

function at(snippet: string, anchor?: string): Range {
  const start = offsetOf(snippet, anchor);
  return { start: positionAt(start), end: positionAt(start + snippet.length) };
}

/** From `start` (after `anchor`) through the end of the first `end` that follows it. */
function between(start: string, end: string, anchor?: string): Range {
  const from = offsetOf(start, anchor);
  const to = ROLES_TEXT.indexOf(end, from + start.length);
  if (to < 0) {
    throw new Error(`"${end}" does not follow "${start}" in roles.rego.`);
  }

  return { start: positionAt(from), end: positionAt(to + end.length) };
}

function operand(kind: OperandKind, text: string, anchor: string, extra: Partial<Operand> = {}): Operand {
  return { kind, text, range: at(text, anchor), ...extra };
}

export const LEGACY_HEAD = 'labels[k] := v if {';
/** The `code` rule's exact source slice. */
export const LEGACY_TEXT = ROLES_TEXT.slice(offsetOf(LEGACY_HEAD), ROLES_TEXT.indexOf('}', offsetOf(LEGACY_HEAD)) + 1);
export const CODE_CONDITION_TEXT = 'x = input.y with input as {"y": 1}';

function allow(): RuleBlock {
  const head = 'allow if {';
  return {
    id: 'r-allow',
    kind: 'boolean',
    name: 'allow',
    range: between(head, '\n}'),
    text: null,
    readOnly: false,
    body: {
      id: 'b-allow-all',
      kind: 'all',
      explicitBody: true,
      range: between('input.user.role', CODE_CONDITION_TEXT, head),
      children: [
        {
          id: 'b-allow-role',
          kind: 'compare',
          op: '==',
          left: operand('ref', 'input.user.role', head, { type: 'string' }),
          right: operand('literal', '"admin"', head, { type: 'string' }),
          range: at('input.user.role == "admin"', head),
        },
        {
          id: 'b-allow-any',
          kind: 'any',
          explicitBody: false,
          range: at('input.action in object.keys(data.actions)', head),
          children: [
            {
              id: 'b-allow-action',
              kind: 'compare',
              op: 'in',
              left: operand('ref', 'input.action', head),
              right: operand('call', 'object.keys(data.actions)', head, { type: 'set[any]' }),
              range: at('input.action in object.keys(data.actions)', head),
            },
          ],
        },
        {
          id: 'b-allow-none',
          kind: 'none',
          explicitBody: false,
          range: at('not startswith($"{input.path}/", "/admin")', head),
          children: [
            {
              id: 'b-allow-path',
              kind: 'call',
              name: 'startswith',
              args: [operand('template', '$"{input.path}/"', head), operand('literal', '"/admin"', head)],
              range: at('startswith($"{input.path}/", "/admin")', head),
            },
          ],
        },
        {
          id: 'b-allow-some',
          kind: 'iterate',
          form: 'some',
          vars: ['g'],
          domain: operand('ref', 'input.user.groups', head),
          range: at('some g in input.user.groups', head),
        },
        {
          id: 'b-allow-every',
          kind: 'iterate',
          form: 'every',
          vars: ['t'],
          domain: operand('ref', 'input.tags', head),
          range: between('every t in input.tags {', '  }', head),
          body: {
            id: 'b-allow-every-all',
            kind: 'all',
            explicitBody: true,
            range: between('{', '  }', 'every t in input.tags'),
            children: [
              {
                id: 'b-allow-tag',
                kind: 'compare',
                op: '!=',
                left: operand('ref', 't', 't != __slot_1__'),
                right: operand('empty', '__slot_1__', head, { expectedType: 'string' }),
                range: at('t != __slot_1__', head),
              },
            ],
          },
        },
        {
          id: 'b-allow-y',
          kind: 'assign',
          name: 'y',
          value: operand('code', '[n | some n in input.ns]', head),
          range: at('y := [n | some n in input.ns]', head),
        },
        { id: 'b-allow-with', kind: 'code', text: CODE_CONDITION_TEXT, range: at(CODE_CONDITION_TEXT, head) },
      ],
    },
  };
}

function singleConditionRule(
  id: string,
  kind: RuleBlock['kind'],
  name: string,
  range: Range,
  condition: ConditionBlock,
): RuleBlock {
  return {
    id,
    kind,
    name,
    range,
    text: null,
    readOnly: false,
    body: { id: `${id.replace(/^r-/, 'b-')}-all`, kind: 'all', explicitBody: false, range: condition.range, children: [condition] },
  };
}

/** The `roles.rego` projection; `overrides` set the staleness under test. */
export function rolesModel(overrides: Partial<ModuleModel> = {}): ModuleModel {
  const audit = 'audit contains msg if {';
  const maxAge = 'max_age := 18 if input.age > 18';
  const owners = 'owners[name] := "x" if {';
  const isAdmin = 'is_admin(user) if user.role == "admin"';
  return {
    uri: ROLES_URI,
    version: 7,
    regoVersion: 2,
    package: 'roles',
    staleScope: 'none',
    staleRuleIds: [],
    stale: false,
    rules: [
      allow(),
      singleConditionRule('r-audit', 'set', 'audit', between(audit, '\n}'), {
        id: 'b-audit-msg',
        kind: 'assign',
        name: 'msg',
        value: operand('literal', '"audit"', audit, { type: 'string' }),
        range: at('msg := "audit"', audit),
      }),
      singleConditionRule('r-max-age', 'value', 'max_age', at(maxAge), {
        id: 'b-max-age-cmp',
        kind: 'compare',
        op: '>',
        left: operand('ref', 'input.age', maxAge, { type: 'number' }),
        right: operand('literal', '18', 'input.age > ', { type: 'number' }),
        range: at('input.age > 18', maxAge),
      }),
      singleConditionRule('r-owners', 'object', 'owners', between(owners, '\n}'), {
        id: 'b-owners-name',
        kind: 'assign',
        name: 'name',
        value: operand('ref', 'input.owner', owners),
        range: at('name := input.owner', owners),
      }),
      singleConditionRule('r-is-admin', 'function', 'is_admin', at(isAdmin), {
        id: 'b-is-admin-cmp',
        kind: 'compare',
        op: '==',
        left: operand('ref', 'user.role', isAdmin),
        right: operand('literal', '"admin"', isAdmin),
        range: at('user.role == "admin"', isAdmin),
      }),
      { id: 'r-default', kind: 'default', name: 'allow', range: at('default allow := false'), text: null, readOnly: false, body: null },
      { id: 'r-labels', kind: 'code', name: 'labels', range: at(LEGACY_TEXT), text: LEGACY_TEXT, readOnly: true, body: null },
    ],
    ...overrides,
  };
}

export interface WalkedBlock {
  id: string;
  kind: string;
  ruleId: string;
  isRule: boolean;
  /** `text` of a `code` rule or `code` condition. */
  text: string | null;
  range: Range;
}

/** Every rule and condition, outermost first; independent of the designer's own index so the specs check it. */
export function walk(model: ModuleModel): { blocks: WalkedBlock[]; operandKinds: string[] } {
  const blocks: WalkedBlock[] = [];
  const operandKinds = new Set<string>();
  const visit = (block: ConditionBlock, ruleId: string) => {
    blocks.push({ id: block.id, kind: block.kind, ruleId, isRule: false, text: block.kind === 'code' ? block.text : null, range: block.range });
    switch (block.kind) {
      case 'all':
      case 'any':
      case 'none':
        block.children.forEach((child) => visit(child, ruleId));
        break;
      case 'compare':
        operandKinds.add(block.left.kind).add(block.right.kind);
        break;
      case 'call':
        block.args.forEach((arg) => operandKinds.add(arg.kind));
        break;
      case 'iterate':
        operandKinds.add(block.domain.kind);
        if (block.body !== undefined) {
          visit(block.body, ruleId);
        }
        break;
      case 'assign':
        operandKinds.add(block.value.kind);
        break;
      case 'code':
        break;
    }
  };

  for (const rule of model.rules) {
    blocks.push({ id: rule.id, kind: rule.kind, ruleId: rule.id, isRule: true, text: rule.kind === 'code' ? rule.text : null, range: rule.range });
    if (rule.body !== null) {
      visit(rule.body, rule.id);
    }
  }

  return { blocks, operandKinds: [...operandKinds] };
}

export function contains(range: Range, position: Position): boolean {
  const cmp = (a: Position, b: Position) => (a.line !== b.line ? a.line - b.line : a.character - b.character);
  return cmp(range.start, position) <= 0 && cmp(position, range.end) <= 0;
}
