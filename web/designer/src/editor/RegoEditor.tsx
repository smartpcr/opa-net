// The Monaco editor for the open Rego file. Monaco's text model is the client-side source of truth
// (architecture.md 2.10); the language client is attached to the shared session once the vscode API is up.

import { MonacoEditorReactComp } from '@typefox/monaco-editor-react';
import * as monaco from '@codingame/monaco-vscode-editor-api';
import type { EditorAppConfig } from 'monaco-languageclient/editorApp';
import type { MonacoVscodeApiConfig } from 'monaco-languageclient/vscodeApiWrapper';
import { configureDefaultWorkerFactory } from 'monaco-languageclient/workerFactory';
import { useEffect, useMemo, useRef, useState } from 'react';
import type { Disposable } from '../lsp/jsonrpc';
import type { EditorBridge } from './editorBridge';
import { LanguageClientStatus } from './LanguageClientStatus';
import { ModelTextSync, routeModelChanges } from './modelSync';
import { documentUri, type EditorSession, REGO_LANGUAGE_ID } from './session';

const vscodeApiConfig: MonacoVscodeApiConfig = {
  $type: 'classic',
  viewsConfig: { $type: 'EditorService' },
  userConfiguration: { json: JSON.stringify({ 'editor.wordBasedSuggestions': 'off' }) },
  monacoWorkerFactory: configureDefaultWorkerFactory,
};

const regoMonarch: monaco.languages.IMonarchLanguage = {
  keywords: [
    'package', 'import', 'default', 'if', 'contains', 'else', 'some', 'every', 'in', 'not', 'and', 'or', 'with', 'as',
    'true', 'false', 'null',
  ],
  tokenizer: {
    root: [
      [/#.*$/, 'comment'],
      [/\$?"/, { token: 'string.quote', next: '@string' }],
      [/`[^`]*`/, 'string'],
      [/-?\d+(\.\d+)?([eE][+-]?\d+)?/, 'number'],
      [/[a-zA-Z_][\w]*/, { cases: { '@keywords': 'keyword', '@default': 'identifier' } }],
      [/:=|==|!=|<=|>=|[<>=|&+\-*/%]/, 'operator'],
    ],
    string: [
      [/[^\\"]+/, 'string'],
      [/\\./, 'string.escape'],
      [/"/, { token: 'string.quote', next: '@pop' }],
    ],
  },
};

export interface RegoEditorProps {
  session: EditorSession;
  path: string;
  /** The store buffer; pushed into the Monaco model only when `revision` changes (host text replaced the buffer). */
  text: string;
  /** Bumped by the workspace store whenever the host's text replaces the buffer. */
  revision: number;
  onChange: (path: string, text: string) => void;
  /** Receives the code editor once it is up, for canvas selection sync. */
  bridge?: EditorBridge;
}

export function RegoEditor({ session, path, text, revision, onChange, bridge }: RegoEditorProps) {
  const [reprocess, setReprocess] = useState(0);
  const pathRef = useRef(path);
  const onChangeRef = useRef(onChange);
  onChangeRef.current = onChange;
  const modelSync = useRef(new ModelTextSync());
  const [apiReady, setApiReady] = useState(false);
  const [codeEditor, setCodeEditor] = useState<monaco.editor.ICodeEditor>();

  const editorAppConfig = useMemo<EditorAppConfig>(
    () => ({
      codeResources: {
        modified: { uri: documentUri(session.workspaceId, path), text, enforceLanguageId: REGO_LANGUAGE_ID },
      },
      languageDef: {
        languageExtensionConfig: { id: REGO_LANGUAGE_ID, extensions: ['.rego'], aliases: ['Rego'] },
        monarchLanguage: regoMonarch,
      },
      editorOptions: { automaticLayout: true, minimap: { enabled: false } },
    }),
    // Re-created only when the file changes; later `text` updates come from Monaco itself.
    [session.workspaceId, path],
  );

  useEffect(() => {
    if (pathRef.current !== path) {
      pathRef.current = path;
      setReprocess((count) => count + 1);
    }
  }, [path]);

  useEffect(() => {
    if (apiReady && pathRef.current === path) {
      const model = monaco.editor.getModel(monaco.Uri.parse(documentUri(session.workspaceId, path)));
      modelSync.current.sync(path, revision, text, model);
    }
  }, [apiReady, session.workspaceId, path, revision, text]);

  // Edits are attributed by the emitting model's URI, never by the selected path (see routeModelChanges).
  useEffect(() => {
    if (!apiReady) {
      return undefined;
    }

    const routing = routeModelChanges(
      session.workspaceId,
      { existing: monaco.editor.getModels(), onDidCreate: (listener) => monaco.editor.onDidCreateModel(listener) },
      (changedPath, changedText) => onChangeRef.current(changedPath, changedText),
    );
    return () => routing.dispose();
  }, [apiReady, session.workspaceId]);

  useEffect(() => {
    const attached: Disposable | undefined = codeEditor === undefined ? undefined : bridge?.attach(codeEditor);
    return () => attached?.dispose();
  }, [bridge, codeEditor]);

  return (
    <div className="rego-editor-host">
      <LanguageClientStatus session={session} />
      <MonacoEditorReactComp
        className="rego-editor"
        style={{ flex: 1, minHeight: 0 }}
        vscodeApiConfig={vscodeApiConfig}
        editorAppConfig={editorAppConfig}
        triggerReprocessConfig={reprocess}
        onVscodeApiInitDone={() => {
          session.setModelSource(() => monaco.editor.getModels());
          setApiReady(true);
          // A failure is surfaced by LanguageClientStatus, which also offers the retry.
          session.startLanguageClient().catch(() => undefined);
        }}
        onEditorStartDone={(editorApp) => setCodeEditor(editorApp?.getEditor())}
        onError={(error) => console.error('Monaco editor error', error)}
      />
    </div>
  );
}
