import { useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import type { Disposable } from '../lsp/jsonrpc';
import type { ModuleModel } from '../lsp/protocol';
import { type BlockModelConnection, type BlockModelSnapshot, BlockModelSource } from './blockModelSource';

const EMPTY: BlockModelSnapshot = { model: undefined, error: undefined };
const noSubscription = () => () => undefined;

export interface BlockModelState extends BlockModelSnapshot {
  /** Refetches the model now (the edit client's re-resolution before a retry). */
  reload(): Promise<ModuleModel | undefined>;
}

/** The live `ModuleModel` of `uri`, refreshed after each diagnostics publish (S3). Inactive without a connection. */
export function useBlockModel(connection: BlockModelConnection | undefined, uri: string | undefined): BlockModelState {
  const [source, setSource] = useState<BlockModelSource>();

  useEffect(() => {
    if (connection === undefined || uri === undefined) {
      setSource(undefined);
      return undefined;
    }

    const next = new BlockModelSource(connection, uri).start();
    setSource(next);
    return () => next.dispose();
  }, [connection, uri]);

  const snapshot = useSyncExternalStore(source?.subscribe ?? noSubscription, source?.getSnapshot ?? (() => EMPTY));
  return useMemo(
    () => ({ ...snapshot, reload: () => source?.reload() ?? Promise.reject(new Error('No block model source.')) }),
    [snapshot, source],
  );
}

/**
 * The canvas kill switch (`Designer:CanvasEnabled`, E2E-P7-14): the host advertises `experimental.canvasEnabled` in
 * the `initialize` result. Only an explicit `false` disables the canvas, so older servers keep it.
 */
export function isCanvasEnabled(initializeResult: unknown): boolean {
  const experimental = (initializeResult as { capabilities?: { experimental?: { canvasEnabled?: unknown } } } | null)
    ?.capabilities?.experimental;
  return experimental?.canvasEnabled !== false;
}

/** The part of `LspConnection` the kill switch reads. */
export interface InitializedConnection {
  readonly initializeResult: unknown;
  onStateChange(listener: (state: string) => void): Disposable;
}

/** Whether the canvas is enabled by the latest handshake; re-read after every reconnect (the host may have changed). */
export function useCanvasEnabled(connection: InitializedConnection | undefined): boolean {
  const [enabled, setEnabled] = useState(true);

  useEffect(() => {
    if (connection === undefined) {
      setEnabled(true);
      return undefined;
    }

    const update = () => setEnabled(isCanvasEnabled(connection.initializeResult));
    update();
    const subscription = connection.onStateChange((state) => {
      if (state === 'ready') {
        update();
      }
    });
    return () => subscription.dispose();
  }, [connection]);

  return enabled;
}
