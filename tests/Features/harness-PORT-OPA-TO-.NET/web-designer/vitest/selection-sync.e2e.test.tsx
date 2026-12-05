// E2E-P8-08 selection sync excludes code: the production wiring of App.tsx (EditorBridge -> useCanvasSelection ->
// BlockCanvas) over a mocked Monaco code editor and text model holding roles.rego. Each cursor move from the scenario
// lands inside its snippet; the spec records which canvas blocks are selected after it.
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { it } from 'vitest';
import { BlockCanvas } from '../../canvas/BlockCanvas';
import { useCanvasSelection } from '../../canvas/useCanvasSelection';
import { type CodeEditorLike, EditorBridge, type MonacoPosition } from '../../editor/editorBridge';
import type { ModuleModel } from '../../lsp/protocol';
import { input, record } from './harness';
import { contains, offsetOf, positionAt, ROLES_TEXT, ROLES_URI, rolesModel } from './roles-fixture';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

interface Input {
  moves: { text: string }[];
}

/** The `monaco.editor.ITextModel` subset a code editor exposes: its URI and its text. */
class MockTextModel {
  readonly uri = { toString: () => ROLES_URI };

  getValue(): string {
    return ROLES_TEXT;
  }
}

/** A mocked Monaco code editor: user cursor moves (and canvas reveals through setSelection) fire cursor listeners. */
class MockCodeEditor implements CodeEditorLike {
  readonly model = new MockTextModel();
  readonly calls = { setSelection: 0, reveal: 0, focus: 0 };
  private position: MonacoPosition | null = null;
  private readonly listeners = new Set<(event: { position: MonacoPosition }) => void>();

  getModel = () => this.model;
  getPosition = () => this.position;
  onDidChangeCursorPosition = (listener: (event: { position: MonacoPosition }) => void) => {
    this.listeners.add(listener);
    return { dispose: () => this.listeners.delete(listener) };
  };

  setSelection = (selection: { startLineNumber: number; startColumn: number }) => {
    this.calls.setSelection += 1;
    this.moveTo({ lineNumber: selection.startLineNumber, column: selection.startColumn });
  };

  revealRangeInCenterIfOutsideViewport = () => {
    this.calls.reveal += 1;
  };

  focus = () => {
    this.calls.focus += 1;
  };

  /** The user puts the caret at a character offset of the model's text. */
  typeCaretAt(offset: number): MonacoPosition {
    const lsp = positionAt(offset);
    const position = { lineNumber: lsp.line + 1, column: lsp.character + 1 };
    this.moveTo(position);
    return position;
  }

  private moveTo(position: MonacoPosition): void {
    this.position = position;
    this.listeners.forEach((listener) => listener({ position }));
  }
}

function Designer({ bridge, model }: { bridge: EditorBridge; model: ModuleModel }) {
  const selection = useCanvasSelection(bridge, ROLES_URI, model);
  return <BlockCanvas model={model} selectedId={selection.selectedId} onSelect={selection.select} onEditInText={selection.editInText} />;
}

it('selection sync', () => {
  const data = input<Input>();
  const model = rolesModel();
  const editor = new MockCodeEditor();
  const bridge = new EditorBridge();
  bridge.attach(editor);

  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  try {
    act(() => root.render(<Designer bridge={bridge} model={model} />));
    const selected = () => [...container.querySelectorAll('[data-selected="true"]')].map((node) => node.getAttribute('data-block-id'));
    const initiallySelected = selected();

    const moves = data.moves.map(({ text }) => {
      // Inside the snippet, not on its first character, so no neighbouring range's end-inclusive edge can claim it.
      const offset = offsetOf(text) + Math.floor(text.length / 2);
      let monaco: MonacoPosition | undefined;
      act(() => {
        monaco = editor.typeCaretAt(offset);
      });
      const lsp = positionAt(offset);
      return {
        text,
        monaco,
        lsp,
        containingRules: model.rules.filter((rule) => contains(rule.range, lsp)).map((rule) => rule.id),
        selected: selected(),
        selectedClass: [...container.querySelectorAll('.block-selected')].map((node) => node.getAttribute('data-block-id')),
      };
    });

    record({ initiallySelected, moves, editorCalls: editor.calls });
  } finally {
    act(() => root.unmount());
    container.remove();
    bridge.dispose();
  }
});
