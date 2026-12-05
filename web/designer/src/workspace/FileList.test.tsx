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

const JSON_HEADERS = { 'Content-Type': 'application/json; charset=utf-8' };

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
        return respond(200, JSON.stringify([{ path: 'policies/authz.rego', etag: '"v1"' }]), JSON_HEADERS);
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

  it('shows a failed load with its error and loads the file on retry', async () => {
    let reads = 0;
    const fetchFn = vi.fn(async (url: string) => {
      if (url === '/api/v1/workspaces/w1/files') {
        return respond(200, JSON.stringify([{ path: 'a.rego', etag: '"v1"' }]), JSON_HEADERS);
      }

      if (url === '/api/v1/workspaces/w1/files/a.rego') {
        reads += 1;
        return reads === 1
          ? respond(503, JSON.stringify({ code: 'opanet_unavailable', message: 'host busy' }), {
              'Content-Type': 'application/json',
            })
          : respond(200, 'package a\n', { ETag: '"v1"' });
      }

      return respond(404, '');
    });
    const store = new WorkspaceStore(new WorkspaceApi(fetchFn));
    await act(async () => {
      root.render(<FileList store={store} />);
      await store.load('w1');
      await store.open('a.rego');
    });

    const item = () => container.querySelector('[data-path="a.rego"]');
    expect(item()?.getAttribute('data-status')).toBe('error');
    const message = item()?.querySelector('.file-error-message')?.textContent ?? '';
    expect(message).toContain('Could not load');
    expect(message.length).toBeGreaterThan('Could not load: '.length);
    expect(item()?.querySelector('.file-save')).toBeNull();

    await act(async () => {
      item()?.querySelector<HTMLButtonElement>('.file-retry')?.click();
      await flush();
    });

    expect(reads).toBe(2);
    expect(item()?.getAttribute('data-status')).toBe('clean');
    expect(item()?.querySelector('[role="alert"]')).toBeNull();
    expect(store.file('a.rego')).toMatchObject({ buffer: 'package a\n', etag: '"v1"', revision: 1 });

    // Re-opening a loaded file does not fetch it again.
    await act(async () => {
      await store.open('a.rego');
    });
    expect(reads).toBe(2);
  });

  it('reports an unavailable workspace API when the host answers with the SPA page', async () => {
    const fetchFn = vi.fn(async () =>
      respond(200, '<!doctype html><html></html>', { 'Content-Type': 'text/html; charset=utf-8' }),
    );
    const store = new WorkspaceStore(new WorkspaceApi(fetchFn));
    await act(async () => {
      await store.load('w1');
    });

    expect(store.getSnapshot().files).toEqual([]);
    expect(store.getSnapshot().loadError).toContain('Workspace API not available');
    await expect(new WorkspaceApi(fetchFn).listWorkspaces()).rejects.toMatchObject({
      status: 200,
      code: 'opanet_unexpected_response',
    });
  });
});
