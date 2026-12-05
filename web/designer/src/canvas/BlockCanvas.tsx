// The block canvas: renders a `ModuleModel` (architecture.md 3.6) as nested cards. Every rule and condition gets a DOM
// node carrying its `data-block-id`. Fresh, modelled blocks carry the drag-handle and drop-target markers and are
// wired to the dnd adapter (`./dnd/`, Stage 8.3): conditions are sortable items of their group, groups end in an append
// zone, operands are drop slots and rules are drag sources; stale rules, `code` rules and `code` conditions never are
// (3.6.3 rule 3), and `staleScope = module` makes the whole canvas read-only behind a banner.

import type { MouseEvent, ReactNode } from 'react';
import type { BlockId, ConditionBlock, ModuleModel, Operand, RuleBlock } from '../lsp/protocol';
import type { TraceState } from '../run/traceOverlay';
import type { BlockEditFeedback } from './blockEditClient';
import {
  DndIds,
  type DropVerdict,
  useCanvasDraggable,
  useCanvasDroppable,
  useCanvasSortable,
} from './dnd/CanvasDnd';
import { type DropTarget, dropAnchor, type OperandSlot, RULE_LIST_ANCHOR } from './interactions';
import { isGroup, isModuleStale, isRuleInteractive, isRuleStale } from './model';

export const STALE_BADGE = 'stale -- fix syntax errors';
export const MODULE_READ_ONLY_BANNER =
  'Read-only: the package or imports have syntax errors. Fix them in the text editor to edit blocks again.';
export const EDIT_IN_TEXT_EDITOR = 'Edit in text editor';
export const REFRESH_FAILED = 'Block model refresh failed; showing the last projection, which may be out of date:';

export interface BlockCanvasProps {
  model: ModuleModel | undefined;
  /**
   * The last `rego/blockModel` failure. Without a model it replaces the canvas; with a retained model it is shown as an
   * alert above it, so an out-of-date projection never looks healthy.
   */
  error?: string;
  selectedId?: BlockId;
  /** A block was clicked. Whether that also reveals it in Monaco is the selection controller's decision. */
  onSelect?: (id: BlockId) => void;
  /** "Edit in text editor" on the `code` card with this id. How Monaco reveals it is the selection controller's call. */
  onEditInText?: (id: BlockId) => void;
  /** An edit is awaiting its `rego/applyBlockEdit` reply: the canvas shows the busy cursor and refuses new drops. */
  busy?: boolean;
  /** The last edit's rejection or drop message, shown on the drop target it names (S5). */
  feedback?: BlockEditFeedback;
  /**
   * The run panel's trace overlay (S6 step 8). Applied only to fresh, modelled blocks: stale rules and `code` rules and
   * conditions never show a trace state, even if the map names them.
   */
  overlay?: ReadonlyMap<BlockId, TraceState>;
}

interface Context {
  /** Whether the enclosing rule is fresh and modelled. */
  interactive: boolean;
  selectedId: BlockId | undefined;
  onSelect: (id: BlockId) => void;
  onEditInText: (id: BlockId) => void;
  feedback: BlockEditFeedback | undefined;
  overlay: ReadonlyMap<BlockId, TraceState> | undefined;
  /** Nesting depth of drop targets; deeper ones win collisions. */
  depth: number;
}

const GROUP_LABEL = { all: 'All of', any: 'Any of', none: 'None of' } as const;

export function BlockCanvas({ model, error, selectedId, onSelect, onEditInText, busy = false, feedback, overlay }: BlockCanvasProps) {
  if (model === undefined) {
    return (
      <p className="placeholder canvas-empty">
        {error === undefined ? 'Waiting for the block model…' : `Block model unavailable: ${error}`}
      </p>
    );
  }

  const moduleStale = isModuleStale(model);
  return (
    <div
      className={`canvas${moduleStale ? ' canvas-read-only' : ''}${busy ? ' canvas-busy' : ''}`}
      data-canvas=""
      data-stale-scope={model.staleScope}
      data-version={model.version}
      data-refresh-failed={error === undefined ? undefined : ''}
      data-busy={busy ? '' : undefined}
      aria-busy={busy}
      aria-readonly={moduleStale}
    >
      {error !== undefined && (
        <div className="canvas-banner canvas-error" role="alert" data-refresh-error="">
          {REFRESH_FAILED} {error}
        </div>
      )}
      {moduleStale && (
        <div className="canvas-banner" role="status" data-read-only-banner="">
          {MODULE_READ_ONLY_BANNER}
        </div>
      )}
      <div className="canvas-package">
        package <code>{model.package ?? '?'}</code>
      </div>
      {model.rules.length === 0 && <p className="placeholder">No rules.</p>}
      {model.rules.map((rule, index) => (
        <RuleCard
          key={rule.id}
          model={model}
          rule={rule}
          index={index}
          selectedId={selectedId}
          onSelect={onSelect ?? noop}
          onEditInText={onEditInText ?? noop}
          feedback={feedback}
          overlay={overlay}
        />
      ))}
      {!moduleStale && <RulesEnd feedback={feedback} />}
    </div>
  );
}

/** The drop zone after the last rule: palette rules dropped here are appended (`insertRule` without `index`). */
function RulesEnd({ feedback }: { feedback: BlockEditFeedback | undefined }) {
  const { ref, verdict } = useCanvasDroppable(DndIds.rulesEnd, { kind: 'ruleList' }, 0);
  return (
    <div ref={ref} className="drop-zone rules-end" data-drop-zone="rules" {...verdictAttributes(verdict)}>
      Drop a rule here
      <Feedback anchor={RULE_LIST_ANCHOR} feedback={feedback} verdict={verdict} />
    </div>
  );
}

function RuleCard({
  model,
  rule,
  index,
  selectedId,
  onSelect,
  onEditInText,
  feedback,
  overlay,
}: {
  model: ModuleModel;
  rule: RuleBlock;
  index: number;
  selectedId: BlockId | undefined;
  onSelect: (id: BlockId) => void;
  onEditInText: (id: BlockId) => void;
  feedback: BlockEditFeedback | undefined;
  overlay: ReadonlyMap<BlockId, TraceState> | undefined;
}) {
  const stale = isRuleStale(model, rule);
  const interactive = isRuleInteractive(model, rule);
  const context: Context = { interactive, selectedId, onSelect, onEditInText, feedback, overlay, depth: 1 };
  const classes = ['block', 'rule', `rule-${rule.kind}`];
  if (stale) {
    classes.push('rule-stale');
  }

  // A rule is a drag source (a reference in an operand slot) and a position palette rules are inserted before.
  const drag = useCanvasDraggable(DndIds.rule(rule.id), { kind: 'rule', id: rule.id }, !interactive);
  const position = useCanvasDroppable(DndIds.rulePosition(rule.id), { kind: 'ruleList', index }, 0, isModuleStale(model));

  return (
    <article
      ref={position.ref}
      {...blockAttributes(rule.id, rule.kind, context, classes)}
      {...verdictAttributes(position.verdict)}
      data-rule=""
      data-stale={stale ? '' : undefined}
      aria-label={`${rule.kind} rule ${rule.name ?? ''}`.trim()}
    >
      <header className="rule-header" ref={drag.ref}>
        {interactive && <DragHandle handleRef={drag.handleRef} />}
        <span className="block-kind">{rule.kind}</span> <span className="rule-name">{rule.name ?? '(unnamed)'}</span>
        {stale && (
          <span className="stale-badge" data-stale-badge="">
            {STALE_BADGE}
          </span>
        )}
      </header>
      {rule.kind === 'code' ? (
        <CodeCard id={rule.id} text={rule.text ?? ''} onEditInText={onEditInText} />
      ) : (
        rule.body !== null && <Condition block={rule.body} context={context} />
      )}
    </article>
  );
}

/**
 * `handle` is the drag handle of a condition that is a sortable item of a group; rule and `every` bodies are not
 * movable, so theirs is only the marker.
 */
function Condition({ block, context, handle = <DragHandle /> }: { block: ConditionBlock; context: Context; handle?: ReactNode }): ReactNode {
  if (block.kind === 'code') {
    // A code condition is never a drag source or drop target, even inside a fresh rule.
    return (
      <div {...blockAttributes(block.id, block.kind, { ...context, interactive: false }, ['block', 'condition'])}>
        <CodeCard id={block.id} text={block.text} onEditInText={context.onEditInText} />
      </div>
    );
  }

  if (isGroup(block)) {
    const inner: Context = { ...context, depth: context.depth + 1 };
    const anchor = dropAnchor({ kind: 'group', groupId: block.id });
    return (
      <div
        {...blockAttributes(block.id, block.kind, context, ['block', 'group', `group-${block.kind}`])}
        data-drop-target={context.interactive ? '' : undefined}
      >
        <div className="block-header">
          {context.interactive && handle}
          <span className="block-kind">{GROUP_LABEL[block.kind]}</span>
          {block.explicitBody && <span className="block-note">{'{ … }'}</span>}
        </div>
        <ol className="group-children">
          {block.children.map((child, index) => (
            <GroupChild key={child.id} groupId={block.id} block={child} index={index} context={inner} />
          ))}
          {context.interactive && <GroupEnd groupId={block.id} depth={inner.depth} />}
        </ol>
        <Feedback anchor={anchor} feedback={context.feedback} />
      </div>
    );
  }

  let content: ReactNode;
  switch (block.kind) {
    case 'compare':
      content = (
        <>
          <OperandSlotView blockId={block.id} slot="left" operand={block.left} context={context} />{' '}
          <span className="operator">{block.op}</span>{' '}
          <OperandSlotView blockId={block.id} slot="right" operand={block.right} context={context} />
        </>
      );
      break;
    case 'call':
      content = (
        <>
          <span className="call-name">{block.name}</span>(
          {block.args.map((arg, index) => (
            <span key={index}>
              {index > 0 && ', '}
              <OperandSlotView blockId={block.id} slot={`arg:${index}`} operand={arg} context={context} />
            </span>
          ))}
          )
        </>
      );
      break;
    case 'iterate':
      content = (
        <>
          <span className="keyword">{block.form}</span> <span className="vars">{block.vars.join(', ')}</span>{' '}
          <span className="keyword">in</span>{' '}
          <OperandSlotView blockId={block.id} slot="domain" operand={block.domain} context={context} />
        </>
      );
      break;
    case 'assign':
      content = (
        <>
          <span className="var">{block.name}</span> <span className="operator">:=</span>{' '}
          <OperandSlotView blockId={block.id} slot="value" operand={block.value} context={context} />
        </>
      );
      break;
  }

  return (
    <div {...blockAttributes(block.id, block.kind, context, ['block', 'condition', `condition-${block.kind}`])}>
      <div className="block-header">
        {context.interactive && handle}
        <span className="block-content">{content}</span>
      </div>
      {block.kind === 'iterate' && block.body !== undefined && (
        <Condition block={block.body} context={{ ...context, depth: context.depth + 1 }} />
      )}
    </div>
  );
}

/** A condition inside a group: a sortable item that is moved by its handle and takes drops "before" it. */
function GroupChild({ groupId, block, index, context }: { groupId: BlockId; block: ConditionBlock; index: number; context: Context }) {
  const sortable = useCanvasSortable(
    DndIds.block(block.id),
    index,
    groupId,
    { kind: 'block', id: block.id },
    { kind: 'group', groupId, index },
    context.depth,
    !context.interactive || block.kind === 'code',
  );
  return (
    <li ref={sortable.ref} data-dragging={sortable.isDragging ? '' : undefined} {...verdictAttributes(sortable.verdict)}>
      <Condition block={block} context={context} handle={<DragHandle handleRef={sortable.handleRef} />} />
      <Verdict verdict={sortable.verdict} />
    </li>
  );
}

/** The append zone at the end of a group (`insert` / `move` without a position). */
function GroupEnd({ groupId, depth }: { groupId: BlockId; depth: number }) {
  const { ref, verdict } = useCanvasDroppable(DndIds.groupEnd(groupId), { kind: 'group', groupId }, depth);
  return (
    <li ref={ref} className="drop-zone group-end" data-drop-zone="group" {...verdictAttributes(verdict)}>
      <Verdict verdict={verdict} />
    </li>
  );
}

function OperandSlotView({
  blockId,
  slot,
  operand,
  context,
}: {
  blockId: BlockId;
  slot: OperandSlot;
  operand: Operand;
  context: Context;
}) {
  const target: DropTarget = { kind: 'operand', blockId, slot };
  const { ref, verdict } = useCanvasDroppable(DndIds.operand(blockId, slot), target, context.depth, !context.interactive);
  return (
    <span ref={ref} className="operand-slot" data-operand-slot={slot} {...verdictAttributes(verdict)}>
      <OperandView operand={operand} />
      <Feedback anchor={dropAnchor(target)} feedback={context.feedback} verdict={verdict} />
    </span>
  );
}

export function OperandView({ operand }: { operand: Operand }) {
  const type = operand.type ?? operand.expectedType;
  return (
    <span
      className={`operand operand-${operand.kind}`}
      data-operand-kind={operand.kind}
      title={type === undefined ? operand.kind : `${operand.kind}: ${type}`}
    >
      {operand.kind === 'empty' ? `empty slot${operand.expectedType === undefined ? '' : `: ${operand.expectedType}`}` : operand.text}
    </span>
  );
}

function CodeCard({ id, text, onEditInText }: { id: BlockId; text: string; onEditInText: (id: BlockId) => void }) {
  return (
    <div className="code-card" data-code-card="">
      <pre className="code-text">{text}</pre>
      <button
        type="button"
        className="code-edit"
        onClick={(event) => {
          event.stopPropagation();
          onEditInText(id);
        }}
      >
        {EDIT_IN_TEXT_EDITOR}
      </button>
    </div>
  );
}

function DragHandle({ handleRef }: { handleRef?: (element: Element | null) => void }) {
  return (
    <span ref={handleRef} className="drag-handle" data-drag-handle="" aria-hidden="true">
      ⠿
    </span>
  );
}

function verdictAttributes(verdict: DropVerdict) {
  return verdict === undefined
    ? {}
    : { 'data-drop-verdict': verdict.allowed ? 'allowed' : 'blocked', title: verdict.allowed ? undefined : verdict.reason };
}

/** While a source hovers a target the scope-rule table forbids, the reason is shown on the target (S5 step 4). */
function Verdict({ verdict }: { verdict: DropVerdict }) {
  return verdict !== undefined && !verdict.allowed ? (
    <span className="drop-verdict" data-drop-reason="">
      {verdict.reason}
    </span>
  ) : null;
}

/** The hover verdict, or else the last edit's message when it names `anchor` (a rejection `reason`, S5 step 6). */
function Feedback({ anchor, feedback, verdict }: { anchor: string; feedback: BlockEditFeedback | undefined; verdict?: DropVerdict }) {
  if (verdict !== undefined && !verdict.allowed) {
    return <Verdict verdict={verdict} />;
  }

  return feedback?.anchor === anchor ? (
    <span className="edit-feedback" role="alert" data-edit-feedback={feedback.code ?? ''}>
      {feedback.message}
    </span>
  ) : null;
}

function blockAttributes(id: BlockId, kind: string, context: Context, classes: string[]) {
  const selected = context.selectedId === id;
  // Only fresh, modelled blocks carry a trace state (3.6.3 rule 3); `code` conditions arrive here non-interactive.
  const trace = context.interactive ? context.overlay?.get(id) : undefined;
  return {
    className: [
      ...classes,
      selected ? 'block-selected' : '',
      context.interactive ? '' : 'block-read-only',
      trace === undefined ? '' : `trace-${trace}`,
    ]
      .filter((name) => name.length > 0)
      .join(' '),
    'data-block-id': id,
    'data-block-kind': kind,
    'data-selected': selected ? 'true' : undefined,
    'data-trace': trace,
    'aria-readonly': !context.interactive,
    onClick: (event: MouseEvent) => {
      event.stopPropagation();
      context.onSelect(id);
    },
  };
}

function noop(): void {}
