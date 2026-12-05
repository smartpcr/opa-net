// The palette (left rail): condition blocks dragged into a group (`insert`) and rule blocks dragged into the rule list
// or clicked to append (`insertRule`). New content starts with `empty` slots the user fills in (tech-spec 7.2.2).

import { DndIds, useCanvasDraggable } from './dnd/CanvasDnd';
import { PALETTE_CONDITIONS, PALETTE_RULES, type PaletteCondition, type PaletteRule } from './interactions';

export interface PaletteProps {
  /** Whether the canvas can take edits (a fresh model of an open document). */
  enabled: boolean;
  /** A palette rule was clicked: append it. */
  onInsertRule?: (rule: PaletteRule['rule']) => void;
}

export function Palette({ enabled, onInsertRule }: PaletteProps) {
  return (
    <div className="palette" aria-label="Palette" data-palette="">
      <h3 className="palette-heading">Conditions</h3>
      <ul className="palette-items">
        {PALETTE_CONDITIONS.map((entry) => (
          <PaletteConditionItem key={entry.key} entry={entry} enabled={enabled} />
        ))}
      </ul>
      <h3 className="palette-heading">Rules</h3>
      <ul className="palette-items">
        {PALETTE_RULES.map((entry) => (
          <PaletteRuleItem key={entry.key} entry={entry} enabled={enabled} onInsertRule={onInsertRule} />
        ))}
      </ul>
    </div>
  );
}

function PaletteConditionItem({ entry, enabled }: { entry: PaletteCondition; enabled: boolean }) {
  const { ref } = useCanvasDraggable(
    DndIds.palette(entry.key),
    { kind: 'paletteCondition', key: entry.key, condition: entry.condition },
    !enabled,
  );
  return (
    <li ref={ref} className="palette-item" data-palette-item={entry.key} aria-disabled={!enabled}>
      <code>{entry.label}</code>
    </li>
  );
}

function PaletteRuleItem({
  entry,
  enabled,
  onInsertRule,
}: {
  entry: PaletteRule;
  enabled: boolean;
  onInsertRule: PaletteProps['onInsertRule'];
}) {
  const { ref } = useCanvasDraggable(DndIds.palette(`rule-${entry.key}`), { kind: 'paletteRule', key: entry.key, rule: entry.rule }, !enabled);
  return (
    <li ref={ref} className="palette-item" data-palette-rule={entry.key} aria-disabled={!enabled}>
      <button type="button" disabled={!enabled} onClick={() => onInsertRule?.(entry.rule)} title="Append this rule">
        <code>{entry.label}</code>
      </button>
    </li>
  );
}
