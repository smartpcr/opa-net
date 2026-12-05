import { describe, expect, it, vi } from 'vitest';
import { WorkspaceApi } from '../workspace/api';
import { WorkspaceStore } from '../workspace/store';
import { type EditableModel, ModelTextSync } from './modelSync';

const PATH = 'policies/authz.rego';
const FILE_URL = `/api/v1/workspaces/w1/files/${PATH}`;

/** A Monaco-like model wired to the store the way RegoEditor wires it: every model change reaches `store.edit`. */
function editorModel(store: WorkspaceStore, initial: string): EditableModel & { type(text: string): void } {
  let value = initial;
  return {
    getValue: () => value,
    setValue(text: string) {
      value = text;
      store.edit(PATH, text);
    },
    type(text: string) {
      this.setValue(value + text);
    },
  };
}

describe('ModelTextSync', () => {
  it('applies "Take theirs" to the live model so a later edit saves on top of the host text', async () => {
    let hostText = 'package authz\n';
    let hostEtag = '"v1"';
    const puts: { body: unknown; ifMatch: unknown }[] = [];
    const fetchFn = vi.fn(async (url: string, init?: RequestInit) => {
      if (url === '/api/v1/workspaces/w1/files') {
        return new Response(JSON.stringify([{ path: PATH, etag: hostEtag }]), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        });
      }

      if (url === FILE_URL && (init?.method ?? 'GET') === 'GET') {
        return new Response(hostText, { status: 200, headers: { ETag: hostEtag } });
      }

      if (url === FILE_URL && init?.method === 'PUT') {
        const ifMatch = (init.headers as Record<string, string>)['If-Match'];
        puts.push({ body: init.body, ifMatch });
        if (ifMatch !== hostEtag) {
          return new Response('{"code":"opanet_etag_mismatch"}', { status: 412 });
        }

        hostText = String(init.body);
        hostEtag = '"v3"';
        return new Response(null, { status: 204, headers: { ETag: hostEtag } });
      }

      return new Response('', { status: 404 });
    });
    const store = new WorkspaceStore(new WorkspaceApi(fetchFn));
    const sync = new ModelTextSync();
    const render = () => {
      const file = store.file(PATH);
      return file?.buffer === undefined ? false : sync.sync(PATH, file.revision, file.buffer, model);
    };

    await store.load('w1');
    await store.open(PATH);
    const model = editorModel(store, store.file(PATH)?.buffer ?? '');
    expect(render()).toBe(false);

    model.type('\nallow if input.local\n');
    hostText = 'package authz\n\ndeny if input.remote\n';
    hostEtag = '"v2"';
    await store.save(PATH);
    expect(store.file(PATH)?.status).toBe('conflict');
    expect(render()).toBe(false);
    expect(model.getValue()).toContain('input.local');

    await store.reload(PATH);
    expect(store.file(PATH)).toMatchObject({ status: 'clean', buffer: hostText, etag: '"v2"' });
    expect(render()).toBe(true);
    expect(model.getValue()).toBe(hostText);
    expect(store.file(PATH)?.status).toBe('clean');

    model.type('\nallow if input.admin\n');
    await store.save(PATH);
    expect(puts.at(-1)).toEqual({
      body: 'package authz\n\ndeny if input.remote\n\nallow if input.admin\n',
      ifMatch: '"v2"',
    });
    expect(store.file(PATH)).toMatchObject({ status: 'clean', etag: '"v3"' });
    expect(hostText).not.toContain('input.local');
  });
});
