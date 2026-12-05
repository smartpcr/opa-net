// The read-only inspector (Stage 8.2): the selected block's kind, operator and operands with their types. Editing
// (`setOperator`, `setOperand`, `setGroupKind`) arrives in Stage 8.3.

import type { ReactNode } from 'react';
import { EDIT_IN_TEXT_EDITOR, OperandView } from '../canvas/BlockCanvas';
import { type IndexedBlock, isBlockInteractive, isRuleStale } from '../canvas/model';
import type { ModuleModel, Operand, Range, RuleBlock } from '../lsp/protocol';

export interface InspectorProps {
  model: ModuleModel | undefined;
  entry: IndexedBlock | undefined;
  onEditInText?: (range: Range) => void;
}

export function Inspector({ model, entry, onEditInText }: InspectorProps) {
  if (model === undefined || entry === undefined) {
    return <p className="placeholder">Select a block.</p>;
  }

  const { block } = entry;
  const readOnly = !isBlockInteractive(model, entry);
  const rows: Array<[string, ReactNode]> = [['Kind', block.kind]];
  let code: { text: string; range: Range } | undefined;

  if (entry.isRule) {
    const rule = block as RuleBlock;
    rows.push(['Name', rule.name ?? '(unnamed)']);
    if (isRuleStale(model, rule)) {
      rows.push(['State', 'stale -- fix syntax errors']);
    }

    if (rule.kind === 'code') {
      code = { text: rule.text ?? '', range: rule.range };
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
        code = { text: condition.text, range: condition.range };
        break;
    }
  }

  return (
    <div className="inspector" data-inspected-block={block.id} aria-readonly="true">
      <dl className="inspector-properties">
        {rows.map(([label, value]) => (
          <div key={label} className="inspector-row">
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      {code !== undefined && (
        <>
          <pre className="code-text inspector-code">{code.text}</pre>
          <button type="button" className="code-edit" onClick={() => onEditInText?.(code.range)}>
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
