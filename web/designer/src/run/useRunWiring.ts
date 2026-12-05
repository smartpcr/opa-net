// The designer's run wiring, shared by App.tsx and the run E2E spec: the active document the overlay is drawn for,
// its run view (overlay, notice, compile errors) and the Run action that sends every unsaved buffer with the active
// document's editor version.

import { useMemo, useSyncExternalStore } from 'react';
import type { BlockModelSnapshot } from '../canvas/blockModelSource';
import type { EditorBridge } from '../editor/editorBridge';
import type { WorkspaceStore } from '../workspace/store';
import { type RunController, runTargetOf } from './runController';
import { type RunView, useRunView } from './useRunView';

export interface RunWiring extends RunView {
  /** Evaluates the workspace's current buffers; feed it to `RunPanel.onRun`. */
  run: () => void;
}

/** `uri` is the LSP URI of the active file (undefined until a file and a language-server session exist). */
export function useRunWiring(
  store: WorkspaceStore,
  controller: RunController,
  bridge: EditorBridge,
  uri: string | undefined,
  blockModel: BlockModelSnapshot,
): RunWiring {
  const workspace = useSyncExternalStore(store.subscribe, store.getSnapshot);
  const activePath = workspace.activePath;
  const buffer = activePath === undefined ? undefined : store.file(activePath)?.buffer;
  const runDocument = useMemo(
    () => (activePath === undefined || uri === undefined ? undefined : { path: activePath, uri, buffer }),
    [activePath, uri, buffer],
  );
  const view = useRunView(controller, runDocument, blockModel);
  const versionOf = (path: string) => (path === activePath && uri !== undefined ? bridge.documentVersion(uri) : undefined);
  const run = () => void controller.run(runTargetOf(store.getSnapshot(), versionOf));
  return { ...view, run };
}
