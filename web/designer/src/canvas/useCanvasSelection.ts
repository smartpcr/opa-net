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

  useEffect(() => {
    if (editor === undefined || uri === undefined) {
      return undefined;
    }

    const subscription = editor.onCursorChange((event) => {
      if (event.uri === uri) {
        setSelectedId(blockIdAt(modelRef.current, event.position));
      }
    });
    return () => subscription.dispose();
  }, [editor, uri]);

  // A refreshed model keeps the selection while its id survives (ids are stable across edits, 3.6.2).
  useEffect(() => {
    setSelectedId((current) => (current !== undefined && !index.has(current) ? undefined : current));
  }, [index]);

  useEffect(() => setSelectedId(undefined), [uri]);

  const select = useCallback(
    (id: BlockId) => {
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
