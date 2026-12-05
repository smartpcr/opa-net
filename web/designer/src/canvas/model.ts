// Pure helpers over the `ModuleModel` projection (architecture.md 3.6): block lookup, the read-only contract of
// 3.6.3 rule 3, and the Monaco-cursor -> block mapping used by selection sync.

import type { BlockId, ConditionBlock, GroupBlock, ModuleModel, Position, Range, RuleBlock } from '../lsp/protocol';

export type AnyBlock = RuleBlock | ConditionBlock;

/** A block with the rule it belongs to and its ancestors' ids (outermost first, the rule included). */
export interface IndexedBlock {
  block: AnyBlock;
  rule: RuleBlock;
  ancestors: BlockId[];
  /** True for the rule itself, false for conditions. */
  isRule: boolean;
}

export function isGroup(block: ConditionBlock): block is GroupBlock {
  return block.kind === 'all' || block.kind === 'any' || block.kind === 'none';
}

/** The direct condition children of a block (a rule's body, a group's children, an iterate's body). */
export function childrenOf(block: AnyBlock, isRule: boolean): ConditionBlock[] {
  if (isRule) {
    const body = (block as RuleBlock).body;
    return body === null ? [] : [body];
  }

  const condition = block as ConditionBlock;
  if (isGroup(condition)) {
    return condition.children;
  }

  return condition.kind === 'iterate' && condition.body !== undefined ? [condition.body] : [];
}

/** Every rule and condition block by id. */
export function indexBlocks(model: ModuleModel | undefined): ReadonlyMap<BlockId, IndexedBlock> {
  const index = new Map<BlockId, IndexedBlock>();
  if (model === undefined) {
    return index;
  }

  const visit = (block: AnyBlock, rule: RuleBlock, ancestors: BlockId[], isRule: boolean) => {
    index.set(block.id, { block, rule, ancestors, isRule });
    const path = [...ancestors, block.id];
    childrenOf(block, isRule).forEach((child) => visit(child, rule, path, false));
  };

  model.rules.forEach((rule) => visit(rule, rule, [], true));
  return index;
}

export function isModuleStale(model: ModuleModel): boolean {
  return model.staleScope === 'module';
}

export function isRuleStale(model: ModuleModel, rule: RuleBlock): boolean {
  return isModuleStale(model) || model.staleRuleIds.includes(rule.id);
}

/**
 * Whether a rule may take part in drag/drop and selection sync: fresh, modelled and not read-only (3.6.3 rule 3).
 * Stale rules show their last good projection, whose ranges may not match the current text; `code` rules are not
 * modelled at all.
 */
export function isRuleInteractive(model: ModuleModel, rule: RuleBlock): boolean {
  return !isRuleStale(model, rule) && rule.kind !== 'code' && !rule.readOnly;
}

/** Whether an indexed block takes part in canvas interactions and selection sync. */
export function isBlockInteractive(model: ModuleModel, entry: IndexedBlock): boolean {
  return isRuleInteractive(model, entry.rule) && (entry.isRule || entry.block.kind !== 'code');
}

export function comparePositions(a: Position, b: Position): number {
  return a.line !== b.line ? a.line - b.line : a.character - b.character;
}

/** Whether `position` lies in `range`, end inclusive (a cursor right after the last character is still inside). */
export function rangeContains(range: Range, position: Position): boolean {
  return comparePositions(range.start, position) <= 0 && comparePositions(position, range.end) <= 0;
}

/**
 * Monaco cursor -> block id (S3 step 11): the innermost interactive block whose range contains `position`. Returns
 * `undefined` inside `code` rules (unmodelled) and wherever no fresh rule contains the cursor; inside a `code`
 * condition of a fresh rule it returns the nearest interactive ancestor. Stale rules are never consulted: their cached
 * ranges may not match the current text (3.6.3) and can overlap a fresh rule's current range.
 */
export function blockIdAt(model: ModuleModel | undefined, position: Position): BlockId | undefined {
  if (model === undefined) {
    return undefined;
  }

  const rule = model.rules.find(
    (candidate) => !isRuleStale(model, candidate) && rangeContains(candidate.range, position),
  );
  if (rule === undefined || !isRuleInteractive(model, rule)) {
    return undefined;
  }

  let found: BlockId = rule.id;
  let level: ConditionBlock[] = childrenOf(rule, true);
  for (;;) {
    const next = level.find((child) => rangeContains(child.range, position));
    if (next === undefined || next.kind === 'code') {
      return found;
    }

    found = next.id;
    level = childrenOf(next, false);
  }
}
