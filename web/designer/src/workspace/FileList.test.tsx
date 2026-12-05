import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flush } from '../test/mockSocket';
import { WorkspaceApi } from './api';
import { FileList } from './FileList';
import { WorkspaceStore } from './store';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

function respond(status: number, body: string, headers: Record<string, string> = {}): Response {
  return new Response(status === 204 ? null : body, { status, headers });
}

describe('FileList save', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('shows a conflict and keeps the buffer when PUT returns 412', async () => {
    const fetchFn = vi.fn(async (url: string, init?: RequestInit) => {
      if (url === '/api/v1/workspaces/w1/files') {
        return respond(200, JSON.stringify([{ path: 'policies/authz.rego', etag: '"v1"' }]));
      }

      if (url === '/api/v1/workspaces/w1/files/policies/authz.rego' && (init?.method ?? 'GET') === 'GET') {
        return respond(200, 'package authz\n', { ETag: '"v1"' });
      }

      if (url === '/api/v1/workspaces/w1/files/policies/authz.rego' && init?.method === 'PUT') {
        return respond(412, JSON.stringify({ code: 'opanet_etag_mismatch' }));
      }

      return respond(404, '');
    });
    const store = new WorkspaceStore(new WorkspaceApi(fetchFn));
    await act(async () => {
      root.render(<FileList store={store} />);
      await store.load('w1');
      await store.open('policies/authz.rego');
    });

    const edited = 'package authz\n\nallow if input.user.admin\n';
    act(() => store.edit('policies/authz.rego', edited));
    const item = () => container.querySelector('[data-path="policies/authz.rego"]');
    expect(item()?.getAttribute('data-status')).toBe('dirty');

    await act(async () => {
      container.querySelector<HTMLButtonElement>('.file-save')?.click();
      await flush();
    });

    const put = fetchFn.mock.calls.find(([, init]) => init?.method === 'PUT');
    expect(put?.[1]?.headers).toMatchObject({ 'If-Match': '"v1"' });
    expect(put?.[1]?.body).toBe(edited);
    expect(item()?.getAttribute('data-status')).toBe('conflict');
    expect(item()?.textContent).toContain('conflict');
    expect(container.querySelector('[role="alert"]')).not.toBeNull();
    expect(store.file('policies/authz.rego')).toMatchObject({ buffer: edited, savedText: 'package authz\n', etag: '"v1"' });
  });
});
