// The read-only block canvas (Stage 8.2): renders a `ModuleModel` (architecture.md 3.6) as nested cards. Every rule and
// condition gets a DOM node carrying its `data-block-id`. Fresh, modelled blocks carry the drag-handle and drop-target
// markers the Stage 8.3 dnd adapter attaches to; stale rules, `code` rules and `code` conditions never do (3.6.3
// rule 3), and `staleScope = module` makes the whole canvas read-only behind a banner.

import type { MouseEvent, ReactNode } from 'react';
import type { BlockId, ConditionBlock, ModuleModel, Operand, RuleBlock } from '../lsp/protocol';
import type { TraceState } from '../run/traceOverlay';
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
  overlay: ReadonlyMap<BlockId, TraceState> | undefined;
}

const GROUP_LABEL = { all: 'All of', any: 'Any of', none: 'None of' } as const;

export function BlockCanvas({ model, error, selectedId, onSelect, onEditInText, overlay }: BlockCanvasProps) {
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
      className={`canvas${moduleStale ? ' canvas-read-only' : ''}`}
      data-canvas=""
      data-stale-scope={model.staleScope}
      data-version={model.version}
      data-refresh-failed={error === undefined ? undefined : ''}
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
      {model.rules.map((rule) => (
        <RuleCard
          key={rule.id}
          model={model}
          rule={rule}
          selectedId={selectedId}
          onSelect={onSelect ?? noop}
          onEditInText={onEditInText ?? noop}
          overlay={overlay}
        />
      ))}
    </div>
  );
}

function RuleCard({
  model,
  rule,
  selectedId,
  onSelect,
  onEditInText,
  overlay,
}: {
  model: ModuleModel;
  rule: RuleBlock;
  selectedId: BlockId | undefined;
  onSelect: (id: BlockId) => void;
  onEditInText: (id: BlockId) => void;
  overlay: ReadonlyMap<BlockId, TraceState> | undefined;
}) {
  const stale = isRuleStale(model, rule);
  const interactive = isRuleInteractive(model, rule);
  const context: Context = { interactive, selectedId, onSelect, onEditInText, overlay };
  const classes = ['block', 'rule', `rule-${rule.kind}`];
  if (stale) {
    classes.push('rule-stale');
  }

  return (
    <article
      {...blockAttributes(rule.id, rule.kind, context, classes)}
      data-rule=""
      data-stale={stale ? '' : undefined}
      aria-label={`${rule.kind} rule ${rule.name ?? ''}`.trim()}
    >
      <header className="rule-header">
        {interactive && <DragHandle />}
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

function Condition({ block, context }: { block: ConditionBlock; context: Context }): ReactNode {
  if (block.kind === 'code') {
    // A code condition is never a drag source or drop target, even inside a fresh rule.
    return (
      <div {...blockAttributes(block.id, block.kind, { ...context, interactive: false }, ['block', 'condition'])}>
        <CodeCard id={block.id} text={block.text} onEditInText={context.onEditInText} />
      </div>
    );
  }

  if (isGroup(block)) {
    return (
      <div
        {...blockAttributes(block.id, block.kind, context, ['block', 'group', `group-${block.kind}`])}
        data-drop-target={context.interactive ? '' : undefined}
      >
        <div className="block-header">
          {context.interactive && <DragHandle />}
          <span className="block-kind">{GROUP_LABEL[block.kind]}</span>
          {block.explicitBody && <span className="block-note">{'{ … }'}</span>}
        </div>
        <ol className="group-children">
          {block.children.map((child) => (
            <li key={child.id}>
              <Condition block={child} context={context} />
            </li>
          ))}
        </ol>
      </div>
    );
  }

  let content: ReactNode;
  switch (block.kind) {
    case 'compare':
      content = (
        <>
          <OperandView operand={block.left} /> <span className="operator">{block.op}</span>{' '}
          <OperandView operand={block.right} />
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
              <OperandView operand={arg} />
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
          <span className="keyword">in</span> <OperandView operand={block.domain} />
        </>
      );
      break;
    case 'assign':
      content = (
        <>
          <span className="var">{block.name}</span> <span className="operator">:=</span>{' '}
          <OperandView operand={block.value} />
        </>
      );
      break;
  }

  return (
    <div {...blockAttributes(block.id, block.kind, context, ['block', 'condition', `condition-${block.kind}`])}>
      <div className="block-header">
        {context.interactive && <DragHandle />}
        <span className="block-content">{content}</span>
      </div>
      {block.kind === 'iterate' && block.body !== undefined && <Condition block={block.body} context={context} />}
    </div>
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

function DragHandle() {
  return (
    <span className="drag-handle" data-drag-handle="" aria-hidden="true">
      ⠿
    </span>
  );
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
