// Shared by the Stage 8.2 specs that need the canvas wired to an editor: a mocked Monaco code editor over roles.rego,
// and the production wiring of App.tsx (EditorBridge -> useCanvasSelection -> BlockCanvas) around it. The mock records
// every range the canvas asks it to select or reveal, so a spec can check exactly what reached Monaco.
import { BlockCanvas } from '../../canvas/BlockCanvas';
import { useCanvasSelection } from '../../canvas/useCanvasSelection';
import type { CodeEditorLike, EditorBridge, MonacoPosition } from '../../editor/editorBridge';
import type { ModuleModel } from '../../lsp/protocol';
import { positionAt, ROLES_TEXT, ROLES_URI } from './roles-fixture';

/** A 1-based Monaco range, as `setSelection` and `revealRangeInCenterIfOutsideViewport` receive it. */
export interface MonacoRange {
  startLineNumber: number;
  startColumn: number;
  endLineNumber: number;
  endColumn: number;
}

/** What the canvas asked of the editor since the last `takeCalls()`. */
export interface EditorCalls {
  setSelection: MonacoRange[];
  reveal: MonacoRange[];
  focus: number;
}

/** The `monaco.editor.ITextModel` subset a code editor exposes: its URI and its text. */
class MockTextModel {
  readonly uri = { toString: () => ROLES_URI };

  getValue(): string {
    return ROLES_TEXT;
  }
}

/** A mocked Monaco code editor: user cursor moves (and canvas reveals through setSelection) fire cursor listeners. */
export class MockCodeEditor implements CodeEditorLike {
  readonly model = new MockTextModel();
  private calls: EditorCalls = { setSelection: [], reveal: [], focus: 0 };
  private position: MonacoPosition | null = null;
  private readonly listeners = new Set<(event: { position: MonacoPosition }) => void>();

  getModel = () => this.model;
  getPosition = () => this.position;
  onDidChangeCursorPosition = (listener: (event: { position: MonacoPosition }) => void) => {
    this.listeners.add(listener);
    return { dispose: () => this.listeners.delete(listener) };
  };

  setSelection = (selection: MonacoRange) => {
    this.calls.setSelection.push({ ...selection });
    this.moveTo({ lineNumber: selection.startLineNumber, column: selection.startColumn });
  };

  revealRangeInCenterIfOutsideViewport = (range: MonacoRange) => {
    this.calls.reveal.push({ ...range });
  };

  focus = () => {
    this.calls.focus += 1;
  };

  /** Returns the calls recorded since the previous take and starts a new record. */
  takeCalls(): EditorCalls {
    const calls = this.calls;
    this.calls = { setSelection: [], reveal: [], focus: 0 };
    return calls;
  }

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

/** The canvas half of App.tsx: selection state from the bridge, clicks and "Edit in text editor" back to it. */
export function Designer({ bridge, model }: { bridge: EditorBridge; model: ModuleModel }) {
  const selection = useCanvasSelection(bridge, ROLES_URI, model);
  return <BlockCanvas model={model} selectedId={selection.selectedId} onSelect={selection.select} onEditInText={selection.editInText} />;
}

/** The ids of the blocks the canvas shows as selected, by attribute and by styling. */
export function selectedIn(container: Element): { selected: (string | null)[]; selectedClass: (string | null)[] } {
  return {
    selected: [...container.querySelectorAll('[data-selected="true"]')].map((node) => node.getAttribute('data-block-id')),
    selectedClass: [...container.querySelectorAll('.block-selected')].map((node) => node.getAttribute('data-block-id')),
  };
}
