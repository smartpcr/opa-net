import type { ModuleModel, Operand, Range } from '../lsp/protocol';

export const FIXTURE_URI = 'file:///workspaces/w/policies/authz.rego';

/** A range on one line (0-based LSP positions). */
export function span(line: number, start: number, end: number): Range {
  return { start: { line, character: start }, end: { line, character: end } };
}

export function lines(startLine: number, endLine: number, endCharacter = 1): Range {
  return { start: { line: startLine, character: 0 }, end: { line: endLine, character: endCharacter } };
}

function operand(kind: Operand['kind'], text: string, range: Range, extra: Partial<Operand> = {}): Operand {
  return { kind, text, range, ...extra };
}

export const LEGACY_TEXT = 'labels[k] := v if {\n\tsome k, v in input.labels\n\tv = data.allowed[k]\n}';
export const CODE_CONDITION_TEXT = 'x = input.y with input as {"y": 1}';

/**
 * Every rule kind (incl. `code`), condition kind (`all`/`any`/`none`, `compare`, `call`, `iterate`, `assign`, `code`)
 * and operand kind (`ref`, `literal`, `call`, `template`, `empty`, `code`), with ranges laid out one block per line.
 */
export function everyKindModel(overrides: Partial<ModuleModel> = {}): ModuleModel {
  return {
    uri: FIXTURE_URI,
    version: 3,
    regoVersion: 2,
    package: 'authz',
    staleScope: 'none',
    staleRuleIds: [],
    stale: false,
    rules: [
      {
        id: 'r1',
        kind: 'boolean',
        name: 'allow',
        range: lines(2, 13),
        text: null,
        readOnly: false,
        body: {
          id: 'b1',
          kind: 'all',
          explicitBody: false,
          range: lines(3, 12, 40),
          children: [
            {
              id: 'b2',
              kind: 'compare',
              op: '==',
              left: operand('ref', 'input.user.role', span(3, 2, 17), { type: 'string' }),
              right: operand('literal', '"admin"', span(3, 21, 28), { type: 'string' }),
              range: span(3, 2, 28),
            },
            {
              id: 'b3',
              kind: 'any',
              explicitBody: false,
              range: lines(4, 6, 40),
              children: [
                {
                  id: 'b4',
                  kind: 'compare',
                  op: 'in',
                  left: operand('ref', 'input.action', span(5, 4, 16)),
                  right: operand('call', 'object.keys(data.actions)', span(5, 20, 45), { type: 'set[any]' }),
                  range: span(5, 4, 45),
                },
                {
                  id: 'b5',
                  kind: 'none',
                  explicitBody: true,
                  range: span(6, 4, 40),
                  children: [
                    {
                      id: 'b6',
                      kind: 'call',
                      name: 'startswith',
                      args: [
                        operand('template', '$"{input.path}/"', span(6, 21, 37)),
                        operand('literal', '"/admin"', span(6, 39, 47)),
                      ],
                      range: span(6, 10, 38),
                    },
                  ],
                },
              ],
            },
            {
              id: 'b7',
              kind: 'iterate',
              form: 'some',
              vars: ['g'],
              domain: operand('ref', 'input.user.groups', span(7, 12, 29)),
              range: span(7, 2, 29),
            },
            {
              id: 'b8',
              kind: 'iterate',
              form: 'every',
              vars: ['t'],
              domain: operand('ref', 'input.tags', span(8, 13, 23)),
              range: lines(8, 10, 3),
              body: {
                id: 'b9',
                kind: 'all',
                explicitBody: true,
                range: { start: { line: 8, character: 24 }, end: { line: 10, character: 3 } },
                children: [
                  {
                    id: 'b10',
                    kind: 'compare',
                    op: '!=',
                    left: operand('ref', 't', span(9, 4, 5)),
                    right: operand('empty', '__slot_1__', span(9, 9, 19), { expectedType: 'string' }),
                    range: span(9, 4, 19),
                  },
                ],
              },
            },
            {
              id: 'b11',
              kind: 'assign',
              name: 'y',
              value: operand('code', '[n | some n in input.ns]', span(11, 7, 31)),
              range: span(11, 2, 31),
            },
            { id: 'b12', kind: 'code', text: CODE_CONDITION_TEXT, range: span(12, 2, 36) },
          ],
        },
      },
      {
        id: 'r2',
        kind: 'value',
        name: 'max_age',
        range: lines(15, 16, 30),
        text: null,
        readOnly: false,
        body: {
          id: 'b13',
          kind: 'all',
          explicitBody: false,
          range: span(16, 2, 30),
          children: [
            {
              id: 'b14',
              kind: 'compare',
              op: '>',
              left: operand('ref', 'input.age', span(16, 2, 11), { type: 'number' }),
              right: operand('literal', '18', span(16, 14, 16), { type: 'number' }),
              range: span(16, 2, 16),
            },
          ],
        },
      },
      {
        id: 'r3',
        kind: 'set',
        name: 'deny',
        range: lines(18, 19, 30),
        text: null,
        readOnly: false,
        body: {
          id: 'b15',
          kind: 'all',
          explicitBody: false,
          range: span(19, 2, 30),
          children: [{ id: 'b16', kind: 'call', name: 'print', args: [operand('ref', 'input', span(19, 8, 13))], range: span(19, 2, 14) }],
        },
      },
      {
        id: 'r4',
        kind: 'object',
        name: 'labels',
        range: lines(21, 22, 30),
        text: null,
        readOnly: false,
        body: {
          id: 'b17',
          kind: 'all',
          explicitBody: false,
          range: span(22, 2, 30),
          children: [{ id: 'b18', kind: 'assign', name: 'k', value: operand('literal', '"team"', span(22, 7, 13)), range: span(22, 2, 13) }],
        },
      },
      {
        id: 'r5',
        kind: 'function',
        name: 'is_admin',
        range: lines(24, 25, 30),
        text: null,
        readOnly: false,
        body: {
          id: 'b19',
          kind: 'all',
          explicitBody: false,
          range: span(25, 2, 30),
          children: [
            {
              id: 'b20',
              kind: 'compare',
              op: '==',
              left: operand('ref', 'user.role', span(25, 2, 11)),
              right: operand('literal', '"admin"', span(25, 15, 22)),
              range: span(25, 2, 22),
            },
          ],
        },
      },
      { id: 'r6', kind: 'default', name: 'allow', range: span(27, 0, 21), text: null, readOnly: false, body: null },
      { id: 'r7', kind: 'code', name: 'labels', range: lines(29, 32), text: LEGACY_TEXT, readOnly: true, body: null },
    ],
    ...overrides,
  };
}
