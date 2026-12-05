// Binds the canvas gestures to one `BlockEditClient` per open document: drops are planned against the model the canvas
// shows (`planDrop`), structurally invalid ones are explained without a request, and everything else goes through the
// client's version guard. Hover verdicts come from the same scope-rule table (`checkDrop`).

import { useCallback, useEffect, useMemo, useRef, useSyncExternalStore } from 'react';
import type { BridgeDocument } from '../editor/editorBridge';
import type { ModuleModel } from '../lsp/protocol';
import { BlockEditClient, type BlockEditState } from './blockEditClient';
import { type BlockEditDraft, checkDrop, type DragSource, type DropCheck, type DropTarget, planDrop } from './interactions';

export interface BlockEditConnection {
  sendRequest<R>(method: string, params?: unknown): Promise<R>;
  whenDocumentSynced?(uri: string, version: number): Promise<unknown>;
}

export interface BlockEdits {
  state: BlockEditState;
  submit(draft: BlockEditDraft, anchor: string): void;
  drop(source: DragSource, target: DropTarget): void;
  check(source: DragSource, target: DropTarget): DropCheck;
}

const IDLE: BlockEditState = { busy: false, feedback: undefined };
const noSubscription = () => () => undefined;

export function useBlockEdits(
  connection: BlockEditConnection | undefined,
  uri: string | undefined,
  document: (uri: string) => BridgeDocument | undefined,
  model: ModuleModel | undefined,
  reload: () => Promise<ModuleModel | undefined>,
): BlockEdits {
  const latest = useRef({ model, reload, document });
  useEffect(() => {
    latest.current = { model, reload, document };
  });

  const client = useMemo(
    () =>
      connection === undefined || uri === undefined
        ? undefined
        : new BlockEditClient({
            uri,
            connection,
            document: () => latest.current.document(uri),
            flush: (target, version) => connection.whenDocumentSynced?.(target, version) ?? Promise.resolve(),
            refetchModel: () => latest.current.reload(),
          }),
    [connection, uri],
  );

  const state = useSyncExternalStore(client?.subscribe ?? noSubscription, client?.getSnapshot ?? (() => IDLE));

  const submit = useCallback(
    (draft: BlockEditDraft, anchor: string) => {
      void client?.submit(draft, anchor);
    },
    [client],
  );

  const drop = useCallback(
    (source: DragSource, target: DropTarget) => {
      const plan = planDrop(source, target, latest.current.model);
      if (plan.kind === 'invalid') {
        client?.showFeedback({ anchor: plan.anchor, message: plan.reason });
      } else if (plan.kind === 'edit') {
        void client?.submit(plan.draft, plan.anchor);
      }
    },
    [client],
  );

  const check = useCallback((source: DragSource, target: DropTarget) => checkDrop(source, target, latest.current.model), []);

  return { state, submit, drop, check };
}
