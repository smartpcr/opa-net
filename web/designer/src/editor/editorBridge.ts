// The canvas's view of the Monaco editor (architecture.md 2.10): cursor positions out, "reveal this range" in. It holds
// only the structural subset of `monaco.editor.ICodeEditor` it uses, so `canvas/` reaches Monaco through this module
// and never imports it (C-29). Positions on this side are LSP positions (0-based); Monaco's are 1-based.

import type { Disposable } from '../lsp/jsonrpc';
import type { Position, Range } from '../lsp/protocol';

/** A 1-based Monaco position. */
export interface MonacoPosition {
  lineNumber: number;
  column: number;
}

/** The part of `monaco.editor.ICodeEditor` the bridge needs. */
export interface CodeEditorLike {
  getModel(): { readonly uri: { toString(): string }; getVersionId?(): number } | null;
  getPosition(): MonacoPosition | null;
  onDidChangeCursorPosition(listener: (event: { position: MonacoPosition }) => void): Disposable;
  setSelection(selection: {
    startLineNumber: number;
    startColumn: number;
    endLineNumber: number;
    endColumn: number;
  }): void;
  revealRangeInCenterIfOutsideViewport(range: {
    startLineNumber: number;
    startColumn: number;
    endLineNumber: number;
    endColumn: number;
  }): void;
  focus(): void;
}

/** A cursor move in the editor: the document URI and the LSP position. */
export interface CursorEvent {
  uri: string;
  position: Position;
}

export function toLspPosition(position: MonacoPosition): Position {
  return { line: position.lineNumber - 1, character: position.column - 1 };
}

export function toMonacoRange(range: Range) {
  return {
    startLineNumber: range.start.line + 1,
    startColumn: range.start.character + 1,
    endLineNumber: range.end.line + 1,
    endColumn: range.end.character + 1,
  };
}

export class EditorBridge implements Disposable {
  private editor: CodeEditorLike | undefined;
  private subscription: Disposable | undefined;
  private revealing = false;
  private readonly listeners = new Set<(event: CursorEvent) => void>();

  /** Attaches the live editor; replaces any previous one. Returns a disposable that detaches it. */
  attach(editor: CodeEditorLike): Disposable {
    this.detach();
    this.editor = editor;
    this.subscription = editor.onDidChangeCursorPosition((event) => {
      // A reveal requested by the canvas moves the cursor too; it must not re-select another (inner) block.
      if (!this.revealing) {
        this.emit(event.position);
      }
    });
    return { dispose: () => (this.editor === editor ? this.detach() : undefined) };
  }

  /** Subscribes to user cursor moves. */
  onCursorChange(listener: (event: CursorEvent) => void): Disposable {
    this.listeners.add(listener);
    return { dispose: () => this.listeners.delete(listener) };
  }

  /** The current cursor, if an editor is attached and showing `uri`. */
  cursor(uri: string): Position | undefined {
    const editor = this.editor;
    const position = editor?.getPosition();
    if (editor === undefined || position == null || editor.getModel()?.uri.toString() !== uri) {
      return undefined;
    }

    return toLspPosition(position);
  }

  /** The editor's document version (the LSP version a `ModuleModel` reports) of `uri`, if the editor shows it. */
  documentVersion(uri: string): number | undefined {
    const model = this.editor?.getModel();
    return model == null || model.uri.toString() !== uri ? undefined : model.getVersionId?.();
  }

  /**
   * Selects and scrolls to `range` in the editor when it shows `uri`. Returns whether the range was revealed.
   * The cursor move this causes is not reported to `onCursorChange` listeners.
   */
  reveal(uri: string, range: Range, focus = false): boolean {
    const editor = this.editor;
    if (editor === undefined || editor.getModel()?.uri.toString() !== uri) {
      return false;
    }

    const monacoRange = toMonacoRange(range);
    this.revealing = true;
    try {
      editor.setSelection(monacoRange);
      editor.revealRangeInCenterIfOutsideViewport(monacoRange);
    } finally {
      this.revealing = false;
    }

    if (focus) {
      editor.focus();
    }

    return true;
  }

  dispose(): void {
    this.detach();
    this.listeners.clear();
  }

  private detach(): void {
    this.subscription?.dispose();
    this.subscription = undefined;
    this.editor = undefined;
  }

  private emit(position: MonacoPosition): void {
    const uri = this.editor?.getModel()?.uri.toString();
    if (uri === undefined) {
      return;
    }

    const event = { uri, position: toLspPosition(position) };
    this.listeners.forEach((listener) => listener(event));
  }
}
