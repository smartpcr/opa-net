// The canvas gestures of Stage 8.3 mapped to `BlockEdit`s (tech-spec 7.2.1). The six drag-and-drop interactions of
// the brief are:
//   1. palette condition -> group          `insert` { parent, index?, payload: NewCondition }
//   2. schema field -> operand slot        `setOperand` { target, payload: { slot, operand: ref } }
//   3. schema field -> group               `insert` compare `<field> == <empty>` (S4)
//   4. block -> group (move / reorder)     `move` { target, parent, index }
//   5. rule -> operand slot                `setOperand` { target, payload: { slot, operand: ref <rule name> } }
//   6. inspector group kind                `setGroupKind` { target, payload: { kind, explicitBody } }
// plus the inspector ops (`setOperator`, `setOperand`, `wrapInGroup`) and palette rules (`insertRule`). Everything here
// is pure: it reads the `ModuleModel` the canvas shows and never touches dnd-kit, Monaco or the connection.

import {
  type BlockEditOp,
  type BlockId,
  type CompareOperator,
  type ConditionKind,
  containerOf,
  type GroupBlock,
  type GroupKind,
  isAllowedIn,
  type ModuleModel,
  type Operand,
  type OperandKind,
  type Position,
  type RuleKind,
} from '../lsp/protocol';
import { type AnyBlock, type IndexedBlock, indexBlocks, isBlockInteractive, isGroup, isModuleStale, rangeContains } from './model';

/** An operand in a `BlockEdit` payload (tech-spec 7.2); `empty` is written as a `__slot_<n>__` placeholder. */
export interface OperandInput {
  kind: Exclude<OperandKind, 'code'>;
  text?: string;
}

/** The operand slots `setOperand` addresses (tech-spec 7.2.1). */
export type OperandSlot = 'left' | 'right' | 'domain' | 'value' | `arg:${number}`;

/** `NewCondition` (tech-spec 7.2.2), discriminated by `kind`. */
export type NewCondition =
  | { kind: 'compare'; op: CompareOperator; left: OperandInput; right: OperandInput }
  | { kind: 'call'; name: string; args: OperandInput[] }
  | { kind: 'assign'; name: string; value: OperandInput }
  | { kind: 'iterate'; form: 'some' | 'every'; vars: string[]; domain: OperandInput; body?: NewCondition[] }
  | { kind: 'group'; groupKind: GroupKind; explicitBody: boolean; children?: NewCondition[] };

/** `NewRule` (tech-spec 7.2.3). */
export interface NewRule {
  kind: Exclude<RuleKind, 'code'>;
  name: string;
  args?: string[];
}

/** A `BlockEdit` without `uri` and `version`; the edit client adds those when it sends (architecture.md 4.4.2). */
export interface BlockEditDraft {
  op: BlockEditOp;
  target?: BlockId;
  parent?: BlockId;
  index?: number;
  payload: unknown;
}

/** What is being dragged. */
export type DragSource =
  | { kind: 'paletteCondition'; key: string; condition: NewCondition }
  | { kind: 'paletteRule'; key: string; rule: Omit<NewRule, 'name'> }
  | { kind: 'schemaField'; path: string }
  | { kind: 'block'; id: BlockId }
  | { kind: 'rule'; id: BlockId };

/** Where it is dropped. A group target with `index` means "before the child at `index`"; without, "append". */
export type DropTarget =
  | { kind: 'group'; groupId: BlockId; index?: number }
  | { kind: 'operand'; blockId: BlockId; slot: OperandSlot }
  | { kind: 'ruleList'; index?: number };

export type DragSourceKind = DragSource['kind'];

/** The drag sources each drop target kind takes; dnd-kit uses it to ignore unrelated targets during a drag. */
export const ACCEPTS: Readonly<Record<DropTarget['kind'], readonly DragSourceKind[]>> = {
  group: ['paletteCondition', 'schemaField', 'block'],
  operand: ['schemaField', 'rule'],
  ruleList: ['paletteRule'],
};

/** The outcome of a hover check (pre-validation) or a drop. */
export type DropCheck = { allowed: true } | { allowed: false; reason: string; scope?: boolean };

export type DropPlan =
  | { kind: 'edit'; draft: BlockEditDraft; anchor: string }
  | { kind: 'invalid'; reason: string; anchor: string }
  | { kind: 'none' };

/**
 * The key feedback (busy, rejection reason) is shown under. Drop targets, blocks and the inspector render the
 * feedback whose anchor they own.
 */
export function dropAnchor(target: DropTarget): string {
  switch (target.kind) {
    case 'group':
      return groupAnchor(target.groupId);
    case 'operand':
      return operandAnchor(target.blockId, target.slot);
    case 'ruleList':
      return RULE_LIST_ANCHOR;
  }
}

export const RULE_LIST_ANCHOR = 'rules';
export const groupAnchor = (id: BlockId) => `group:${id}`;
export const operandAnchor = (id: BlockId, slot: OperandSlot) => `operand:${id}:${slot}`;
export const blockAnchor = (id: BlockId) => `block:${id}`;

/** The rejection text of the server's scope rule (BlockEditPlanner, S5); used for hover pre-validation. */
export function scopeReason(kind: GroupKind): string {
  const word = kind === 'any' ? 'or' : kind === 'none' ? 'not' : 'and';
  return `Variables bound inside an '${word}' operand are not visible outside it; wrap the operand in { } first.`;
}

const EMPTY: OperandInput = { kind: 'empty' };

export interface PaletteCondition {
  key: string;
  label: string;
  condition: NewCondition;
}

export interface PaletteRule {
  key: string;
  label: string;
  rule: Omit<NewRule, 'name'>;
}

/** The palette's condition blocks; content the user has not chosen yet is an `empty` slot (tech-spec 7.2.2). */
export const PALETTE_CONDITIONS: readonly PaletteCondition[] = [
  { key: 'compare', label: '_ == _', condition: { kind: 'compare', op: '==', left: EMPTY, right: EMPTY } },
  { key: 'some', label: 'some x in _', condition: { kind: 'iterate', form: 'some', vars: ['x'], domain: EMPTY } },
  { key: 'every', label: 'every x in _ { … }', condition: { kind: 'iterate', form: 'every', vars: ['x'], domain: EMPTY } },
  { key: 'assign', label: 'x := _', condition: { kind: 'assign', name: 'x', value: EMPTY } },
  { key: 'all', label: 'All of (and)', condition: { kind: 'group', groupKind: 'all', explicitBody: false } },
  { key: 'any', label: 'Any of (or)', condition: { kind: 'group', groupKind: 'any', explicitBody: false } },
  { key: 'none', label: 'None of (not { … })', condition: { kind: 'group', groupKind: 'none', explicitBody: true } },
];

/** The palette's rule blocks (`insertRule`, tech-spec 7.2.3); the name is chosen when the rule is inserted. */
export const PALETTE_RULES: readonly PaletteRule[] = [
  { key: 'boolean', label: 'name if …', rule: { kind: 'boolean' } },
  { key: 'value', label: 'name := _ if …', rule: { kind: 'value' } },
  { key: 'set', label: 'name contains _ if …', rule: { kind: 'set' } },
  { key: 'object', label: 'name[_] := _ if …', rule: { kind: 'object' } },
  { key: 'function', label: 'name(x) := _ if …', rule: { kind: 'function', args: ['x'] } },
  { key: 'default', label: 'default name := false', rule: { kind: 'default' } },
];

/** The scope-rule kind (C-54) of a payload condition. */
export function conditionKindOf(condition: NewCondition): ConditionKind {
  return condition.kind === 'group' ? condition.groupKind : condition.kind;
}

/** A rule name not used in `model` yet: `new_rule`, `new_rule_2`, ... */
export function uniqueRuleName(model: ModuleModel | undefined, base = 'new_rule'): string {
  const taken = new Set(model?.rules.map((rule) => rule.name));
  if (!taken.has(base)) {
    return base;
  }

  for (let n = 2; ; n++) {
    if (!taken.has(`${base}_${n}`)) {
      return `${base}_${n}`;
    }
  }
}

/** The group an indexed block sits in, when it is a condition of a group (not a rule or iterate body). */
export function parentGroupOf(
  index: ReadonlyMap<BlockId, IndexedBlock>,
  entry: IndexedBlock,
): GroupBlock | undefined {
  const parentId = entry.ancestors[entry.ancestors.length - 1];
  const parent = parentId === undefined ? undefined : index.get(parentId);
  if (parent === undefined || parent.isRule) {
    return undefined;
  }

  const block = parent.block;
  return 'children' in block && isGroup(block) ? block : undefined;
}

/** Whether `group` is a rule's top-level body (scope container `ruleBody`). */
export function isRuleBody(entry: IndexedBlock): boolean {
  return !entry.isRule && entry.rule.body?.id === entry.block.id;
}

/**
 * Whether `group` may change kind: rule bodies and `every` bodies are always `all` (BlockEditPlanner.SetGroupKind).
 */
export function canSetGroupKind(index: ReadonlyMap<BlockId, IndexedBlock>, entry: IndexedBlock): boolean {
  if (entry.isRule || isRuleBody(entry)) {
    return false;
  }

  const block = entry.block;
  if (!('children' in block) || !isGroup(block)) {
    return false;
  }

  const parentId = entry.ancestors[entry.ancestors.length - 1];
  return parentId === undefined || index.get(parentId)?.block.kind !== 'iterate';
}

/**
 * Hover pre-validation (S5 step 4): whether `source` may be dropped on `target` in `model`, with the shared scope-rule
 * table (`SCOPE_RULES`, generated from C#). Scope violations carry `scope: true`; the drop is still sent because the
 * server's answer is authoritative, so the user sees the server's `reason`. Other failures are structural and the
 * drop is not sent.
 */
export function checkDrop(source: DragSource, target: DropTarget, model: ModuleModel | undefined): DropCheck {
  if (model === undefined || isModuleStale(model)) {
    return { allowed: false, reason: 'The canvas is read-only.' };
  }

  if (!ACCEPTS[target.kind].includes(source.kind)) {
    return { allowed: false, reason: WRONG_TARGET[source.kind] };
  }

  const index = indexBlocks(model);
  switch (target.kind) {
    case 'ruleList':
      return { allowed: true };
    case 'operand': {
      const owner = index.get(target.blockId);
      if (owner === undefined || owner.isRule || !isBlockInteractive(model, owner)) {
        return { allowed: false, reason: 'This slot cannot be edited.' };
      }

      if (source.kind === 'rule') {
        const rule = index.get(source.id);
        if (rule === undefined || !rule.isRule || !isBlockInteractive(model, rule)) {
          return { allowed: false, reason: 'This rule cannot be referenced from the canvas.' };
        }

        const block = rule.block as { kind: RuleKind; name: string | null };
        if (block.name === null || block.kind === 'function') {
          return { allowed: false, reason: 'Functions are called, not referenced; type the call in the slot instead.' };
        }

        if (owner.rule.id === source.id || owner.rule.name === block.name) {
          return { allowed: false, reason: 'A rule cannot refer to itself.' };
        }
      }

      return { allowed: true };
    }
    case 'group': {
      const group = index.get(target.groupId);
      if (group === undefined || group.isRule || !isGroup(group.block as never) || !isBlockInteractive(model, group)) {
        return { allowed: false, reason: 'This group cannot be edited.' };
      }

      let kind: ConditionKind;
      if (source.kind === 'block') {
        const moved = index.get(source.id);
        if (moved === undefined || moved.isRule || !isBlockInteractive(model, moved) || parentGroupOf(index, moved) === undefined) {
          return { allowed: false, reason: 'This block cannot be moved.' };
        }

        if (target.groupId === source.id || group.ancestors.includes(source.id)) {
          return { allowed: false, reason: 'A block cannot be moved into itself.' };
        }

        kind = moved.block.kind as ConditionKind;
      } else {
        kind = source.kind === 'paletteCondition' ? conditionKindOf(source.condition) : 'compare';
      }

      const groupBlock = group.block as GroupBlock;
      if (!isAllowedIn(kind, containerOf(groupBlock, isRuleBody(group)))) {
        return { allowed: false, reason: scopeReason(groupBlock.kind), scope: true };
      }

      return { allowed: true };
    }
  }
}

const WRONG_TARGET: Readonly<Record<DragSourceKind, string>> = {
  paletteCondition: 'Drop conditions into a group.',
  paletteRule: 'Drop rules into the rule list.',
  schemaField: 'Drop fields into a group or onto an operand slot.',
  block: 'Drop blocks into a group.',
  rule: 'Drop rules onto an operand slot.',
};

/** Maps a drop to its `BlockEdit` (tech-spec 7.2.1), or says why it is not sent. */
export function planDrop(source: DragSource, target: DropTarget, model: ModuleModel | undefined): DropPlan {
  const anchor = dropAnchor(target);
  const check = checkDrop(source, target, model);
  if (!check.allowed && check.scope !== true) {
    return { kind: 'invalid', reason: check.reason, anchor };
  }

  const index = indexBlocks(model);
  switch (target.kind) {
    case 'ruleList': {
      if (source.kind !== 'paletteRule') {
        return { kind: 'none' };
      }

      return { kind: 'edit', draft: insertRuleEdit(source.rule, model, target.index), anchor };
    }
    case 'operand': {
      const text = source.kind === 'schemaField' ? source.path : source.kind === 'rule' ? ruleName(index, source.id) : undefined;
      if (text === undefined) {
        return { kind: 'none' };
      }

      return { kind: 'edit', draft: setOperandEdit(target.blockId, target.slot, { kind: 'ref', text }), anchor };
    }
    case 'group': {
      const position = target.index === undefined ? {} : { index: target.index };
      if (source.kind === 'paletteCondition') {
        return { kind: 'edit', draft: { op: 'insert', parent: target.groupId, ...position, payload: source.condition }, anchor };
      }

      if (source.kind === 'schemaField') {
        const payload: NewCondition = { kind: 'compare', op: '==', left: { kind: 'ref', text: source.path }, right: EMPTY };
        return { kind: 'edit', draft: { op: 'insert', parent: target.groupId, ...position, payload }, anchor };
      }

      if (source.kind !== 'block') {
        return { kind: 'none' };
      }

      const destination = index.get(target.groupId)?.block as GroupBlock;
      const moved = index.get(source.id);
      const from = moved === undefined ? undefined : parentGroupOf(index, moved);
      const fromIndex = from?.children.findIndex((child) => child.id === source.id) ?? -1;
      // The planner counts `index` among the destination's children other than the moved block.
      const siblings = destination.children.filter((child) => child.id !== source.id).length;
      let at = target.index ?? siblings;
      if (from?.id === destination.id && fromIndex >= 0 && target.index !== undefined && fromIndex < target.index) {
        at -= 1;
      }

      at = Math.min(at, siblings);
      if (from?.id === destination.id && at === fromIndex) {
        return { kind: 'none' };
      }

      return { kind: 'edit', draft: { op: 'move', target: source.id, parent: target.groupId, index: at, payload: {} }, anchor };
    }
  }
}

function ruleName(index: ReadonlyMap<BlockId, IndexedBlock>, id: BlockId): string | undefined {
  const entry = index.get(id);
  return entry?.isRule === true ? ((entry.block as { name: string | null }).name ?? undefined) : undefined;
}

/** Interaction 6 and the inspector's group editor. */
export function setGroupKindEdit(groupId: BlockId, kind: GroupKind, explicitBody: boolean): BlockEditDraft {
  return { op: 'setGroupKind', target: groupId, payload: { kind, explicitBody } };
}

export function setOperatorEdit(compareId: BlockId, op: CompareOperator): BlockEditDraft {
  return { op: 'setOperator', target: compareId, payload: { op } };
}

export function setOperandEdit(blockId: BlockId, slot: OperandSlot, operand: OperandInput): BlockEditDraft {
  return { op: 'setOperand', target: blockId, payload: { slot, operand } };
}

export function wrapInGroupEdit(ids: readonly BlockId[], groupKind: GroupKind, explicitBody: boolean): BlockEditDraft {
  return { op: 'wrapInGroup', target: ids[0], payload: { ids: [...ids], groupKind, explicitBody } };
}

export function insertRuleEdit(rule: Omit<NewRule, 'name'>, model: ModuleModel | undefined, index?: number): BlockEditDraft {
  const payload: NewRule = { ...rule, name: uniqueRuleName(model) };
  return index === undefined ? { op: 'insertRule', payload } : { op: 'insertRule', index, payload };
}

/** Every block id a draft references (`target`, `parent`, `payload.ids`); all must still exist for a retry. */
export function referencedIds(draft: BlockEditDraft): BlockId[] {
  const ids = [draft.target, draft.parent].filter((id): id is BlockId => id !== undefined);
  const payloadIds = (draft.payload as { ids?: unknown } | null)?.ids;
  if (Array.isArray(payloadIds)) {
    ids.push(...payloadIds.filter((id): id is BlockId => typeof id === 'string'));
  }

  return ids;
}

/** The operand slots of a condition, in reading order. */
export function operandSlots(block: AnyBlock): Array<[OperandSlot, Operand]> {
  switch (block.kind) {
    case 'compare':
      return [
        ['left', block.left],
        ['right', block.right],
      ];
    case 'call':
      return block.args.map((arg, index): [OperandSlot, Operand] => [`arg:${index}`, arg]);
    case 'iterate':
      return [['domain', block.domain]];
    case 'assign':
      return [['value', block.value]];
    default:
      return [];
  }
}

/** The editable `empty` slot an "Empty slot" diagnostic at `position` points at (C-53 narrows its range to the slot). */
export function findEmptySlot(
  model: ModuleModel | undefined,
  position: Position,
): { blockId: BlockId; slot: OperandSlot } | undefined {
  if (model === undefined) {
    return undefined;
  }

  for (const entry of indexBlocks(model).values()) {
    if (entry.isRule || !isBlockInteractive(model, entry)) {
      continue;
    }

    for (const [slot, operand] of operandSlots(entry.block)) {
      if (operand.kind === 'empty' && rangeContains(operand.range, position)) {
        return { blockId: entry.block.id, slot };
      }
    }
  }

  return undefined;
}

export const EMPTY_SLOT_MESSAGE = 'Empty slot: choose a value';

/**
 * The operand kind a typed value most likely is: JSON literals (numbers, strings, booleans, null, arrays, objects)
 * are `literal`, `$"..."` is `template`, `name(...)` is `call`, and anything else is a `ref`. The inspector lets the
 * user override it.
 */
export function inferOperandKind(text: string): OperandInput['kind'] {
  const value = text.trim();
  if (value.length === 0) {
    return 'empty';
  }

  if (/^\$"/.test(value)) {
    return 'template';
  }

  if (/^(-?\d|"|`|\[|\{|true$|false$|null$)/.test(value)) {
    return 'literal';
  }

  if (/^[A-Za-z_][\w.]*\(.*\)$/s.test(value)) {
    return 'call';
  }

  return 'ref';
}
