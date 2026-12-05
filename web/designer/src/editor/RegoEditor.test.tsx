import { act, createElement, useEffect } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Disposable } from '../lsp/jsonrpc';
import { WorkspaceApi } from '../workspace/api';
import { WorkspaceStore } from '../workspace/store';
import type { EditorSession } from './session';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

/** A Monaco-like text model that fires content-change listeners on every edit. */
class FakeModel {
  private readonly listeners = new Set<() => void>();
  constructor(
    readonly uri: { toString(): string },
    private value: string,
  ) {}
  getValue = () => this.value;
  setValue = (text: string) => {
    this.value = text;
    this.listeners.forEach((listener) => listener());
  };
  type = (text: string) => this.setValue(this.value + text);
  onDidChangeContent = (listener: () => void): Disposable => {
    this.listeners.add(listener);
    return { dispose: () => this.listeners.delete(listener) };
  };
}

const fake = vi.hoisted(() => ({
  models: new Map<string, unknown>(),
  createListeners: new Set<(model: unknown) => void>(),
}));

vi.mock('@codingame/monaco-vscode-editor-api', () => ({
  Uri: { parse: (value: string) => ({ toString: () => value }) },
  editor: {
    getModels: () => [...fake.models.values()],
    getModel: (uri: { toString(): string }) => fake.models.get(uri.toString()) ?? null,
    onDidCreateModel: (listener: (model: unknown) => void) => {
      fake.createListeners.add(listener);
      return { dispose: () => fake.createListeners.delete(listener) };
    },
  },
}));

vi.mock('monaco-languageclient/workerFactory', () => ({ configureDefaultWorkerFactory: () => undefined }));

/** Like the TypeFox wrapper: initialises once, applies a new file's model on a queued 10 ms timer, and reports the
 * attached model's edits through onTextChanged. */
vi.mock('@typefox/monaco-editor-react', async () => {
  const { useRef } = await import('react');
  return {
    MonacoEditorReactComp: (props: {
      editorAppConfig: { codeResources: { modified: { uri: string; text: string } } };
      triggerReprocessConfig: number;
      onVscodeApiInitDone: () => void;
      onTextChanged?: (changes: { modified?: string }) => void;
    }) => {
      const { uri, text } = props.editorAppConfig.codeResources.modified;
      const propsRef = useRef(props);
      propsRef.current = props;
      const attached = useRef<{ dispose(): void } | undefined>(undefined);
      useEffect(() => props.onVscodeApiInitDone(), []);
      useEffect(() => {
        // The previous model stays attached (and keeps reporting edits) until the queued switch runs.
        const timer = setTimeout(() => {
          let model = fake.models.get(uri) as FakeModel | undefined;
          if (model === undefined) {
            model = new FakeModel({ toString: () => uri }, text);
            fake.models.set(uri, model);
            fake.createListeners.forEach((listener) => listener(model));
          }

          const current = model;
          attached.current?.dispose();
          attached.current = current.onDidChangeContent(() =>
            propsRef.current.onTextChanged?.({ modified: current.getValue() }),
          );
        }, 10);
        return () => clearTimeout(timer);
      }, [uri, props.triggerReprocessConfig]);
      return null;
    },
  };
});

const { RegoEditor } = await import('./RegoEditor');

describe('RegoEditor', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    vi.useFakeTimers();
    fake.models.clear();
    fake.createListeners.clear();
    container = document.createElement('div');
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    vi.useRealTimers();
  });

  it('attributes edits to the emitting model while a file switch is still queued', async () => {
    const texts: Record<string, string> = { 'a.rego': 'package a\n', 'b.rego': 'package b\n' };
    const fetchFn = vi.fn(async (url: string) => {
      if (url === '/api/v1/workspaces/w/files') {
        return new Response(JSON.stringify(Object.keys(texts).map((path) => ({ path, etag: '"1"' }))), {
          headers: { 'Content-Type': 'application/json' },
        });
      }

      const path = url.replace('/api/v1/workspaces/w/files/', '');
      return new Response(texts[path], { headers: { ETag: '"1"' } });
    });
    const store = new WorkspaceStore(new WorkspaceApi(fetchFn));
    await store.load('w');
    await store.open('a.rego');
    await store.open('b.rego');
    await store.open('a.rego');

    const session = {
      workspaceId: 'w',
      setModelSource: vi.fn(),
      startLanguageClient: vi.fn(async () => undefined),
      getLanguageClientError: () => undefined,
      onLanguageClientError: () => () => undefined,
    } as unknown as EditorSession;
    const onChange = vi.fn((path: string, text: string) => store.edit(path, text));
    const render = (path: string) => {
      const file = store.file(path);
      root.render(
        createElement(RegoEditor, {
          session,
          path,
          text: file?.buffer ?? '',
          revision: file?.revision ?? 0,
          onChange,
        }),
      );
    };

    act(() => render('a.rego'));
    await act(async () => vi.advanceTimersByTimeAsync(10));
    const modelA = fake.models.get('file:///workspaces/w/a.rego') as FakeModel;
    act(() => modelA.type('allow if input.admin\n'));

    // Select b.rego; the wrapper has not swapped models yet, so a.rego's model still emits an edit.
    act(() => render('b.rego'));
    act(() => modelA.type('deny if input.guest\n'));
    expect(fake.models.has('file:///workspaces/w/b.rego')).toBe(false);

    await act(async () => vi.advanceTimersByTimeAsync(10));
    const modelB = fake.models.get('file:///workspaces/w/b.rego') as FakeModel;
    act(() => modelB.type('allow if input.b\n'));

    expect(onChange.mock.calls.map(([path]) => path)).toEqual(['a.rego', 'a.rego', 'b.rego']);
    expect(store.file('a.rego')?.buffer).toBe('package a\nallow if input.admin\ndeny if input.guest\n');
    expect(store.file('b.rego')?.buffer).toBe('package b\nallow if input.b\n');
    expect(store.file('b.rego')?.buffer).not.toContain('package a');
  });
});
