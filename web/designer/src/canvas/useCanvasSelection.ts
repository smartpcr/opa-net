// Selection sync both ways (S3 step 11, architecture.md 3.6.3 rule 3): a Monaco cursor move selects the innermost
// fresh block under it, and clicking a fresh block reveals its range in Monaco. Stale rules, `code` rules and `code`
// conditions never take part: their ranges are untrusted or unmodelled.

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { Disposable } from '../lsp/jsonrpc';
import type { BlockId, ModuleModel, Position, Range } from '../lsp/protocol';
import { blockIdAt, indexBlocks, isBlockInteractive } from './model';

/** The editor side of the sync; `editor/editorBridge.ts`'s `EditorBridge` implements it over Monaco. */
export interface SelectionEditor {
  onCursorChange(listener: (event: { uri: string; position: Position }) => void): Disposable;
  reveal(uri: string, range: Range, focus?: boolean): boolean;
}

export interface CanvasSelection {
  selectedId: BlockId | undefined;
  /** Canvas click: select the block; reveal it in Monaco only when it is interactive. */
  select(id: BlockId): void;
  /** "Edit in text editor" on a `code` card: reveal and focus, without selecting a block. */
  editInText(range: Range): void;
}

export function useCanvasSelection(
  editor: SelectionEditor | undefined,
  uri: string | undefined,
  model: ModuleModel | undefined,
): CanvasSelection {
  const [selectedId, setSelectedId] = useState<BlockId>();
  const index = useMemo(() => indexBlocks(model), [model]);
  const modelRef = useRef(model);
  modelRef.current = model;
  // The latest Monaco cursor (in any document), kept so a model that arrives or refreshes after the cursor moved is
  // remapped to the block now under it.
  const cursorRef = useRef<{ uri: string; position: Position } | undefined>(undefined);
  // Whether the current selection came from a canvas click; such a selection is kept by id across refreshes rather
  // than being recomputed from the cursor.
  const fromClickRef = useRef(false);
  const uriRef = useRef(uri);

  useEffect(() => {
    if (editor === undefined) {
      return undefined;
    }

    const subscription = editor.onCursorChange((event) => {
      cursorRef.current = event;
      if (event.uri === uri) {
        fromClickRef.current = false;
        setSelectedId(blockIdAt(modelRef.current, event.position));
      }
    });
    return () => subscription.dispose();
  }, [editor, uri]);

  // Reconcile when the model arrives or refreshes, or the document changes: a click selection survives while its id
  // does (ids are stable across edits, 3.6.2); otherwise the selection follows the latest cursor.
  useEffect(() => {
    if (uriRef.current !== uri) {
      uriRef.current = uri;
      fromClickRef.current = false;
    }

    if (fromClickRef.current) {
      setSelectedId((current) => (current !== undefined && index.has(current) ? current : undefined));
      return;
    }

    const cursor = cursorRef.current;
    setSelectedId(cursor !== undefined && cursor.uri === uri ? blockIdAt(model, cursor.position) : undefined);
  }, [index, model, uri]);

  const select = useCallback(
    (id: BlockId) => {
      fromClickRef.current = true;
      setSelectedId(id);
      const entry = index.get(id);
      if (entry !== undefined && model !== undefined && uri !== undefined && isBlockInteractive(model, entry)) {
        editor?.reveal(uri, entry.block.range);
      }
    },
    [editor, index, model, uri],
  );

  const editInText = useCallback(
    (range: Range) => {
      if (uri !== undefined) {
        editor?.reveal(uri, range, true);
      }
    },
    [editor, uri],
  );

  return { selectedId, select, editInText };
}
