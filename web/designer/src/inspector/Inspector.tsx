// The inspector: the selected block's kind, operator and operands with their types. With `onEdit` (Stage 8.3) it also
// edits the block through `rego/applyBlockEdit`: `setOperator`, `setOperand`, `setGroupKind` and `wrapInGroup`.

import { type FormEvent, type ReactNode, useEffect, useRef } from 'react';
import { EDIT_IN_TEXT_EDITOR, OperandView } from '../canvas/BlockCanvas';
import type { BlockEditFeedback } from '../canvas/blockEditClient';
import {
  blockAnchor,
  type BlockEditDraft,
  canSetGroupKind,
  inferOperandKind,
  type OperandInput,
  type OperandSlot,
  operandAnchor,
  operandSlots,
  parentGroupOf,
  setGroupKindEdit,
  setOperandEdit,
  setOperatorEdit,
  wrapInGroupEdit,
} from '../canvas/interactions';
import { type IndexedBlock, indexBlocks, isBlockInteractive, isRuleStale } from '../canvas/model';
import type { BlockId, CompareOperator, GroupKind, ModuleModel, Operand, RuleBlock } from '../lsp/protocol';

export interface InspectorProps {
  model: ModuleModel | undefined;
  entry: IndexedBlock | undefined;
  onEditInText?: (id: BlockId) => void;
  /** Sends an edit of the inspected block; without it the inspector is read-only. */
  onEdit?: (draft: BlockEditDraft, anchor: string) => void;
  /** An edit is in flight: the editors are disabled. */
  busy?: boolean;
  feedback?: BlockEditFeedback;
  /** Focuses this slot's input (an "Empty slot" diagnostic was clicked); `nonce` re-focuses the same slot. */
  focusSlot?: { blockId: BlockId; slot: OperandSlot; nonce: number };
}

export function Inspector({ model, entry, onEditInText, onEdit, busy = false, feedback, focusSlot }: InspectorProps) {
  if (model === undefined || entry === undefined) {
    return <p className="placeholder">Select a block.</p>;
  }

  const { block } = entry;
  const readOnly = !isBlockInteractive(model, entry);
  const rows: Array<[string, ReactNode]> = [['Kind', block.kind]];
  let code: { text: string } | undefined;

  if (entry.isRule) {
    const rule = block as RuleBlock;
    rows.push(['Name', rule.name ?? '(unnamed)']);
    if (isRuleStale(model, rule)) {
      rows.push(['State', 'stale -- fix syntax errors']);
    }

    if (rule.kind === 'code') {
      code = { text: rule.text ?? '' };
    }
  } else {
    const condition = entry.block as Exclude<IndexedBlock['block'], RuleBlock>;
    switch (condition.kind) {
      case 'all':
      case 'any':
      case 'none':
        rows.push(['Explicit body', condition.explicitBody ? 'yes' : 'no'], ['Children', condition.children.length]);
        break;
      case 'compare':
        rows.push(['Operator', <code key="op">{condition.op}</code>]);
        rows.push(...operandRows('Left', condition.left), ...operandRows('Right', condition.right));
        break;
      case 'call':
        rows.push(['Function', <code key="fn">{condition.name}</code>]);
        condition.args.forEach((arg, index) => rows.push(...operandRows(`Argument ${index + 1}`, arg)));
        break;
      case 'iterate':
        rows.push(['Form', condition.form], ['Variables', condition.vars.join(', ')]);
        rows.push(...operandRows('Domain', condition.domain));
        break;
      case 'assign':
        rows.push(['Variable', <code key="var">{condition.name}</code>]);
        rows.push(...operandRows('Value', condition.value));
        break;
      case 'code':
        code = { text: condition.text };
        break;
    }
  }

  const editable = onEdit !== undefined && !readOnly && !entry.isRule;
  return (
    <div className="inspector" data-inspected-block={block.id} aria-readonly={!editable}>
      <dl className="inspector-properties">
        {rows.map(([label, value]) => (
          <div key={label} className="inspector-row">
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      {editable && (
        <BlockEditor key={entry.block.id} model={model} entry={entry} onEdit={onEdit} busy={busy} feedback={feedback} focusSlot={focusSlot} />
      )}
      {code !== undefined && (
        <>
          <pre className="code-text inspector-code">{code.text}</pre>
          <button type="button" className="code-edit" onClick={() => onEditInText?.(block.id)}>
            {EDIT_IN_TEXT_EDITOR}
          </button>
        </>
      )}
      {readOnly && code === undefined && <p className="placeholder">Read-only: this block cannot be edited on the canvas.</p>}
    </div>
  );
}

function operandRows(label: string, operand: Operand): Array<[string, ReactNode]> {
  const rows: Array<[string, ReactNode]> = [
    [label, <OperandView key={label} operand={operand} />],
    [`${label} kind`, operand.kind],
  ];
  if (operand.type !== undefined) {
    rows.push([`${label} type`, operand.type]);
  }

  if (operand.expectedType !== undefined) {
    rows.push([`${label} expected type`, operand.expectedType]);
  }

  return rows;
}

const OPERATORS: readonly CompareOperator[] = ['==', '!=', '<', '<=', '>', '>=', 'in'];
const GROUP_KINDS: ReadonlyArray<[GroupKind, string]> = [
  ['all', 'All of (and)'],
  ['any', 'Any of (or)'],
  ['none', 'None of (not)'],
];
const OPERAND_KINDS: ReadonlyArray<OperandInput['kind'] | 'auto'> = ['auto', 'ref', 'literal', 'call', 'template', 'empty'];

function BlockEditor({
  model,
  entry,
  onEdit,
  busy,
  feedback,
  focusSlot,
}: {
  model: ModuleModel;
  entry: IndexedBlock;
  onEdit: (draft: BlockEditDraft, anchor: string) => void;
  busy: boolean;
  feedback: BlockEditFeedback | undefined;
  focusSlot: InspectorProps['focusSlot'];
}) {
  const block = entry.block as Exclude<IndexedBlock['block'], RuleBlock>;
  const index = indexBlocks(model);
  const anchor = blockAnchor(block.id);
  const container = useRef<HTMLFieldSetElement>(null);

  useEffect(() => {
    if (focusSlot?.blockId === block.id) {
      container.current?.querySelector<HTMLInputElement>(`[data-slot-input="${focusSlot.slot}"]`)?.focus();
    }
  }, [focusSlot, block.id]);

  const parent = parentGroupOf(index, entry);
  const position = parent?.children.findIndex((child) => child.id === block.id) ?? -1;
  const next = parent?.children[position + 1];
  const ownsFeedback = feedback !== undefined && (feedback.anchor === anchor || feedback.anchor.startsWith(`operand:${block.id}:`));

  return (
    <fieldset ref={container} className="inspector-editor" disabled={busy} aria-busy={busy} data-inspector-editor="">
      <legend>Edit</legend>
      {block.kind === 'compare' && (
        <label className="inspector-field">
          Operator{' '}
          <select
            data-edit="operator"
            value={block.op}
            onChange={(event) => onEdit(setOperatorEdit(block.id, event.target.value as CompareOperator), anchor)}
          >
            {OPERATORS.map((op) => (
              <option key={op} value={op}>
                {op}
              </option>
            ))}
          </select>
        </label>
      )}
      {operandSlots(block).map(([slot, operand]) =>
        operand.kind === 'code' ? null : (
          <OperandEditor key={`${block.id}:${slot}:${operand.kind}:${operand.text}`} blockId={block.id} slot={slot} operand={operand} onEdit={onEdit} />
        ),
      )}
      {'children' in block && canSetGroupKind(index, entry) && (
        <GroupKindEditor id={block.id} kind={block.kind} explicitBody={block.explicitBody} anchor={anchor} onEdit={onEdit} />
      )}
      {parent !== undefined && (
        <div className="inspector-actions">
          <button type="button" data-edit="wrap-none" onClick={() => onEdit(wrapInGroupEdit([block.id], 'none', true), anchor)}>
            Wrap in not {'{ … }'}
          </button>
          {next !== undefined && next.kind !== 'code' && (
            <button
              type="button"
              data-edit="wrap-any"
              onClick={() => onEdit(wrapInGroupEdit([block.id, next.id], 'any', false), anchor)}
            >
              Or with next
            </button>
          )}
        </div>
      )}
      {ownsFeedback && (
        <p className="edit-feedback" role="alert" data-edit-feedback={feedback.code ?? ''}>
          {feedback.message}
        </p>
      )}
    </fieldset>
  );
}

function OperandEditor({
  blockId,
  slot,
  operand,
  onEdit,
}: {
  blockId: BlockId;
  slot: OperandSlot;
  operand: Operand;
  onEdit: (draft: BlockEditDraft, anchor: string) => void;
}) {
  const text = useRef<HTMLInputElement>(null);
  const kind = useRef<HTMLSelectElement>(null);
  const submit = (event: FormEvent) => {
    event.preventDefault();
    const value = text.current?.value ?? '';
    const chosen = (kind.current?.value ?? 'auto') as OperandInput['kind'] | 'auto';
    const operandKind = chosen === 'auto' ? inferOperandKind(value) : chosen;
    const input: OperandInput = operandKind === 'empty' ? { kind: 'empty' } : { kind: operandKind, text: value.trim() };
    onEdit(setOperandEdit(blockId, slot, input), operandAnchor(blockId, slot));
  };

  return (
    <div className="inspector-field" data-slot={slot}>
      <label>
        {slot}{' '}
        <input
          ref={text}
          data-slot-input={slot}
          defaultValue={operand.kind === 'empty' ? '' : operand.text}
          placeholder={operand.kind === 'empty' ? `empty slot${operand.expectedType === undefined ? '' : `: ${operand.expectedType}`}` : undefined}
          onKeyDown={(event) => event.key === 'Enter' && submit(event)}
        />
      </label>{' '}
      <select ref={kind} aria-label={`${slot} kind`} data-slot-kind={slot} defaultValue="auto">
        {OPERAND_KINDS.map((option) => (
          <option key={option} value={option}>
            {option}
          </option>
        ))}
      </select>{' '}
      <button type="button" data-slot-apply={slot} onClick={submit}>
        Set
      </button>
    </div>
  );
}

function GroupKindEditor({
  id,
  kind,
  explicitBody,
  anchor,
  onEdit,
}: {
  id: BlockId;
  kind: GroupKind;
  explicitBody: boolean;
  anchor: string;
  onEdit: (draft: BlockEditDraft, anchor: string) => void;
}) {
  return (
    <div className="inspector-field">
      <label>
        Group kind{' '}
        <select
          data-edit="group-kind"
          value={kind}
          // `not` needs `{ }` around several children; the server defaults the same way (BlockEditPlanner).
          onChange={(event) => {
            const next = event.target.value as GroupKind;
            onEdit(setGroupKindEdit(id, next, next === 'none' ? true : explicitBody), anchor);
          }}
        >
          {GROUP_KINDS.map(([value, label]) => (
            <option key={value} value={value}>
              {label}
            </option>
          ))}
        </select>
      </label>{' '}
      <label>
        <input
          type="checkbox"
          data-edit="explicit-body"
          checked={explicitBody}
          onChange={(event) => onEdit(setGroupKindEdit(id, kind, event.target.checked), anchor)}
        />{' '}
        Explicit {'{ … }'} body
      </label>
    </div>
  );
}
