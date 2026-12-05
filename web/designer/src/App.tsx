import { lazy, Suspense, useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { EditorSession } from './editor/session';
import { DesignerLayout, Panel } from './layout/DesignerLayout';
import { ProblemsPanel } from './layout/ProblemsPanel';
import { type ConnectionState, lspUrl } from './lsp/connection';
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
        />
      </Suspense>
    );

  return (
    <DesignerLayout
      leftRail={
        <>
          <Panel title="Palette" />
          <Panel title="Schema" />
          <Panel title="Files">
            <FileList store={store} />
          </Panel>
        </>
      }
      canvas={<Panel title="Canvas" />}
      editor={editor}
      inspector={<Panel title="Inspector" />}
      bottom={
        <>
          <Panel title="Problems">
            <ProblemsPanel connection={session?.connection} />
          </Panel>
          <Panel title="Run" />
        </>
      }
      status={
        <span className={`connection connection-${connectionState}`}>
          {workspace.workspaceId ?? '…'} · language server: {connectionState}
        </span>
      }
    />
  );
}
