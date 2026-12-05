// E2E-P8-03 save conflict surfaced: the rendered file list over the default (global) fetch, PUT answered with 412.
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, expect, it, vi } from 'vitest';
import { FileList } from '../../workspace/FileList';
import { WorkspaceStore } from '../../workspace/store';
import { input, record } from './harness';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

interface Input {
  workspaceId: string;
  path: string;
  etag: string;
  text: string;
  putStatus: number;
  putCode: string;
  edited: string;
}

interface Call {
  url: string;
  method: string;
  headers: Record<string, string>;
  body: string | null;
}

afterEach(() => vi.unstubAllGlobals());

it('save conflict surfaced', async () => {
  const data = input<Input>();
  const listUrl = `/api/v1/workspaces/${data.workspaceId}/files`;
  const fileUrl = `${listUrl}/${data.path}`;
  const calls: Call[] = [];

  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET';
    calls.push({
      url,
      method,
      headers: { ...((init?.headers as Record<string, string> | undefined) ?? {}) },
      body: typeof init?.body === 'string' ? init.body : null,
    });
    if (url === listUrl && method === 'GET') {
      return new Response(JSON.stringify([{ path: data.path, etag: data.etag }]), {
        status: 200,
        headers: { 'Content-Type': 'application/json; charset=utf-8' },
      });
    }

    if (url === fileUrl && method === 'GET') {
      return new Response(data.text, { status: 200, headers: { ETag: data.etag, 'Content-Type': 'text/plain' } });
    }

    if (url === fileUrl && method === 'PUT') {
      return new Response(JSON.stringify({ code: data.putCode, message: 'etag mismatch' }), {
        status: data.putStatus,
        headers: { 'Content-Type': 'application/json' },
      });
    }

    return new Response('', { status: 404 });
  });

  const container = document.createElement('div');
  document.body.appendChild(container);
  const root = createRoot(container);
  try {
    // The default WorkspaceApi, so the production `fetch` wiring is what runs.
    const store = new WorkspaceStore();
    await act(async () => {
      root.render(<FileList store={store} />);
      await store.load(data.workspaceId);
      await store.open(data.path);
    });

    const item = () => container.querySelector(`[data-path="${data.path}"]`);
    const statusAfterOpen = item()?.getAttribute('data-status') ?? null;

    // The editor routes every Monaco model change to the store (modelSync.routeModelChanges).
    act(() => store.edit(data.path, data.edited));
    const statusBeforeSave = item()?.getAttribute('data-status') ?? null;

    const save = item()?.querySelector<HTMLButtonElement>('.file-save') ?? null;
    expect(save, 'save button').not.toBeNull();
    const callsBeforeSave = calls.length;
    await act(async () => {
      save!.click();
    });
    await vi.waitFor(() => expect(item()?.getAttribute('data-status')).not.toBe('saving'));

    const file = store.file(data.path);
    record({
      statusAfterOpen,
      statusBeforeSave,
      callsBeforeSave,
      calls,
      item: {
        status: item()?.getAttribute('data-status') ?? null,
        text: item()?.textContent ?? '',
        alerts: item()?.querySelectorAll('[role="alert"]').length ?? 0,
      },
      file: file === undefined ? null : { buffer: file.buffer ?? null, savedText: file.savedText ?? null, etag: file.etag ?? null, status: file.status },
    });
  } finally {
    act(() => root.unmount());
    container.remove();
  }
});
