// The Monaco editor for the open Rego file. Monaco's text model is the client-side source of truth
// (architecture.md 2.10); the language client is attached to the shared session once the vscode API is up.

import { MonacoEditorReactComp } from '@typefox/monaco-editor-react';
import * as monaco from '@codingame/monaco-vscode-editor-api';
import type { EditorAppConfig } from 'monaco-languageclient/editorApp';
import type { MonacoVscodeApiConfig } from 'monaco-languageclient/vscodeApiWrapper';
import { configureDefaultWorkerFactory } from 'monaco-languageclient/workerFactory';
import { useEffect, useMemo, useRef, useState } from 'react';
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
  /** The buffer to show when the file is first opened; later edits live in the Monaco model. */
  text: string;
  onChange: (path: string, text: string) => void;
}

export function RegoEditor({ session, path, text, onChange }: RegoEditorProps) {
  const [reprocess, setReprocess] = useState(0);
  const pathRef = useRef(path);
  const onChangeRef = useRef(onChange);
  onChangeRef.current = onChange;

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

  return (
    <MonacoEditorReactComp
      className="rego-editor"
      style={{ height: '100%' }}
      vscodeApiConfig={vscodeApiConfig}
      editorAppConfig={editorAppConfig}
      triggerReprocessConfig={reprocess}
      onVscodeApiInitDone={() => {
        session.setModelSource(() => monaco.editor.getModels());
        void session.startLanguageClient();
      }}
      onTextChanged={(changes) => {
        if (changes.modified !== undefined) {
          onChangeRef.current(pathRef.current, changes.modified);
        }
      }}
      onError={(error) => console.error('Monaco editor error', error)}
    />
  );
}
