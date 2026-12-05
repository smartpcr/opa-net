import { lazy, Suspense, useCallback, useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { BlockCanvas } from './canvas/BlockCanvas';
import { CanvasDndProvider } from './canvas/dnd/CanvasDnd';
import { EMPTY_SLOT_MESSAGE, findEmptySlot, insertRuleEdit, type OperandSlot, RULE_LIST_ANCHOR } from './canvas/interactions';
import { indexBlocks, isModuleStale } from './canvas/model';
import { Palette } from './canvas/Palette';
import { useBlockEdits } from './canvas/useBlockEdits';
import { useBlockModel, useCanvasEnabled } from './canvas/useBlockModel';
import { useCanvasSelection } from './canvas/useCanvasSelection';
import { EditorBridge } from './editor/editorBridge';
import { documentUri, EditorSession } from './editor/session';
import { Inspector } from './inspector/Inspector';
import { DesignerLayout, Panel } from './layout/DesignerLayout';
import { type Diagnostic, ProblemsPanel } from './layout/ProblemsPanel';
import type { BlockId } from './lsp/protocol';
import { type ConnectionState, lspUrl } from './lsp/connection';
import { RunController, runTargetOf } from './run/runController';
import { RunPanel } from './run/RunPanel';
import { useRunView } from './run/useRunView';
import { SchemaTree, useSchemaTree } from './schema/SchemaTree';
import { WorkspaceApi } from './workspace/api';
import { FileList } from './workspace/FileList';
import { WorkspaceStore } from './workspace/store';

// Monaco is large; it loads after the shell renders.
const RegoEditor = lazy(async () => ({ default: (await import('./editor/RegoEditor')).RegoEditor }));

const DEFAULT_WORKSPACE = 'default';

/** `/workspaces/{id}` selects a workspace; otherwise the host's first workspace is opened. */
async function resolveWorkspaceId(api: WorkspaceApi): Promise<string> {
  const match = /^\/workspaces\/([^/]+)/.exec(window.location.pathname);
  if (match?.[1] !== undefined) {
    return decodeURIComponent(match[1]);
  }

  try {
    return (await api.listWorkspaces())[0]?.id ?? DEFAULT_WORKSPACE;
  } catch {
    return DEFAULT_WORKSPACE;
  }
}

export function App() {
  const api = useMemo(() => new WorkspaceApi(), []);
  const store = useMemo(() => new WorkspaceStore(api), [api]);
  const workspace = useSyncExternalStore(store.subscribe, store.getSnapshot);
  const [session, setSession] = useState<EditorSession>();
  const [connectionState, setConnectionState] = useState<ConnectionState>('idle');

  useEffect(() => {
    let cancelled = false;
    void resolveWorkspaceId(api).then((id) => {
      if (!cancelled) {
        void store.load(id);
      }
    });
    return () => {
      cancelled = true;
    };
  }, [api, store]);

  useEffect(() => {
    if (workspace.workspaceId === undefined) {
      return undefined;
    }

    const next = new EditorSession({ workspaceId: workspace.workspaceId, url: lspUrl(window.location) });
    const subscription = next.connection.onStateChange(setConnectionState);
    setSession(next);
    next.start().catch((error: unknown) => console.error('LSP connection failed', error));
    return () => {
      subscription.dispose();
      next.dispose();
    };
  }, [workspace.workspaceId]);

  const activePath = workspace.activePath;
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key === 's' && activePath !== undefined) {
        event.preventDefault();
        void store.save(activePath);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [store, activePath]);

  const active = activePath === undefined ? undefined : store.file(activePath);
  const bridge = useMemo(() => new EditorBridge(), []);
  useEffect(() => () => bridge.dispose(), [bridge]);
  const connection = session?.connection;
  const canvasEnabled = useCanvasEnabled(connection);
  const schema = useSchemaTree(connection, session?.workspaceId);
  const uri = session === undefined || activePath === undefined ? undefined : documentUri(session.workspaceId, activePath);
  const blockModel = useBlockModel(canvasEnabled ? connection : undefined, uri);
  const selection = useCanvasSelection(bridge, uri, blockModel.model);
  const blockIndex = useMemo(() => indexBlocks(blockModel.model), [blockModel.model]);
  const editorDocument = useCallback((target: string) => bridge.document(target), [bridge]);
  const edits = useBlockEdits(canvasEnabled ? connection : undefined, uri, editorDocument, blockModel.model, blockModel.reload);
  const editable = blockModel.model !== undefined && !isModuleStale(blockModel.model);
  const [focusSlot, setFocusSlot] = useState<{ blockId: BlockId; slot: OperandSlot; nonce: number }>();
  const onProblem = useCallback(
    (problemUri: string, diagnostic: Diagnostic) => {
      if (problemUri !== uri || diagnostic.message !== EMPTY_SLOT_MESSAGE) {
        return;
      }

      const slot = findEmptySlot(blockModel.model, diagnostic.range.start);
      if (slot !== undefined) {
        selection.select(slot.blockId);
        setFocusSlot((current) => ({ ...slot, nonce: (current?.nonce ?? 0) + 1 }));
      }
    },
    [uri, blockModel.model, selection],
  );

  const runController = useMemo(() => new RunController(), []);
  const runDocument = useMemo(
    () => (activePath === undefined || uri === undefined ? undefined : { path: activePath, uri, buffer: active?.buffer }),
    [activePath, uri, active?.buffer],
  );
  const { overlay, overlayNotice, runErrors } = useRunView(runController, runDocument, blockModel);
  const versionOf = (path: string) => (path === activePath && uri !== undefined ? bridge.documentVersion(uri) : undefined);

  const editor =
    session === undefined || active === undefined || active.buffer === undefined ? (
      <p className="placeholder">Open a file from the file list.</p>
    ) : (
      <Suspense fallback={<p className="placeholder">Loading editor…</p>}>
        <RegoEditor
          session={session}
          path={active.path}
          text={active.buffer}
          revision={active.revision}
          onChange={(path, text) => store.edit(path, text)}
          bridge={bridge}
        />
      </Suspense>
    );

  const layout = (
    <DesignerLayout
      leftRail={
        <>
          <Panel title="Palette">
            {canvasEnabled && (
              <Palette
                enabled={editable}
                onInsertRule={(rule) => edits.submit(insertRuleEdit(rule, blockModel.model), RULE_LIST_ANCHOR)}
              />
            )}
          </Panel>
          <Panel title="Schema">
            <SchemaTree roots={schema.roots} error={schema.error} />
          </Panel>
          <Panel title="Files">
            <FileList store={store} />
          </Panel>
        </>
      }
      canvas={
        canvasEnabled ? (
          <Panel title="Canvas">
            {uri === undefined ? (
              <p className="placeholder">Open a file to see its blocks.</p>
            ) : (
              <BlockCanvas
                model={blockModel.model}
                error={blockModel.error}
                selectedId={selection.selectedId}
                onSelect={selection.select}
                onEditInText={selection.editInText}
                busy={edits.state.busy}
                feedback={edits.state.feedback}
                overlay={overlay}
              />
            )}
          </Panel>
        ) : undefined
      }
      editor={editor}
      inspector={
        <Panel title="Inspector">
          {canvasEnabled && (
            <Inspector
              model={blockModel.model}
              entry={selection.selectedId === undefined ? undefined : blockIndex.get(selection.selectedId)}
              onEditInText={selection.editInText}
              onEdit={edits.submit}
              busy={edits.state.busy}
              feedback={edits.state.feedback}
              focusSlot={focusSlot}
            />
          )}
        </Panel>
      }
      bottom={
        <>
          <Panel title="Problems">
            <ProblemsPanel connection={session?.connection} runErrors={runErrors} onSelect={onProblem} />
          </Panel>
          <Panel title="Run">
            <RunPanel
              controller={runController}
              onRun={() => void runController.run(runTargetOf(store.getSnapshot(), versionOf))}
              overlayNotice={overlayNotice}
            />
          </Panel>
        </>
      }
      status={
        <span className={`connection connection-${connectionState}`}>
          {workspace.workspaceId ?? '…'} · language server: {connectionState}
        </span>
      }
    />
  );

  return (
    <CanvasDndProvider onDrop={edits.drop} check={edits.check}>
      {layout}
    </CanvasDndProvider>
  );
}
