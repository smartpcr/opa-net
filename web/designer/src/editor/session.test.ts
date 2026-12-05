import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { NotificationMessage } from '../lsp/jsonrpc';
import { flush, MockSocket } from '../test/mockSocket';
import { EditorSession, type TextModelLike } from './session';

function model(uri: string, text: string, version = 1): TextModelLike & { text: string; version: number } {
  return {
    uri: { toString: () => uri },
    text,
    version,
    getLanguageId: () => 'rego',
    getVersionId() {
      return this.version;
    },
    getValue() {
      return this.text;
    },
  };
}

describe('EditorSession', () => {
  let session: EditorSession | undefined;

  beforeEach(() => MockSocket.reset());
  afterEach(() => {
    session?.dispose();
    vi.useRealTimers();
  });

  it('sends initialize with the workspace id and defaultRegoVersion 2 as the first message', async () => {
    const languageClient = vi.fn(async () => ({ dispose: () => undefined }));
    session = new EditorSession({
      workspaceId: 'ws-42',
      url: 'ws://127.0.0.1:5000/lsp',
      socketFactory: (url) => new MockSocket(url),
      languageClient,
    });

    const started = session.start();
    const socket = MockSocket.latest();
    socket.open();

    expect(socket.url).toBe('ws://127.0.0.1:5000/lsp');
    const first = socket.sent[0];
    expect(first).toMatchObject({ jsonrpc: '2.0', method: 'initialize' });
    expect(first && 'params' in first ? first.params : undefined).toMatchObject({
      initializationOptions: { workspaceId: 'ws-42', defaultRegoVersion: 2 },
    });

    socket.receive({ jsonrpc: '2.0', id: socket.request('initialize').id, result: { capabilities: { hoverProvider: true } } });
    await expect(started).resolves.toEqual({ capabilities: { hoverProvider: true } });
    expect(socket.sent[1]).toMatchObject({ method: 'initialized' });

    await session.startLanguageClient();
    expect(languageClient).toHaveBeenCalledTimes(1);
  });

  it('reconnects after close code 1011 and replays didOpen for every open model with its current text', async () => {
    vi.useFakeTimers();
    const policy = model('file:///workspaces/w/policy.rego', 'package policy\n');
    const authz = model('file:///workspaces/w/authz.rego', 'package authz\n');
    session = new EditorSession({
      workspaceId: 'w',
      url: 'ws://localhost/lsp',
      socketFactory: (url) => new MockSocket(url),
      models: () => [policy, authz],
      languageClient: false,
    });

    const started = session.start();
    await MockSocket.latest().acceptInitialize();
    await started;
    const first = MockSocket.latest();
    expect(first.sent.filter((m) => 'method' in m && m.method === 'textDocument/didOpen')).toHaveLength(0);

    policy.text = 'package policy\n\nallow if input.admin\n';
    policy.version = 4;
    first.serverClose(1011);
    expect(session.connection.state).toBe('reconnecting');

    await vi.runAllTimersAsync();
    const second = MockSocket.latest();
    expect(second).not.toBe(first);
    await second.acceptInitialize();

    const opened = second.sent
      .filter((m): m is NotificationMessage => 'method' in m && m.method === 'textDocument/didOpen')
      .map((m) => m.params);
    expect(opened).toEqual([
      {
        textDocument: {
          uri: 'file:///workspaces/w/policy.rego',
          languageId: 'rego',
          version: 4,
          text: 'package policy\n\nallow if input.admin\n',
        },
      },
      { textDocument: { uri: 'file:///workspaces/w/authz.rego', languageId: 'rego', version: 1, text: 'package authz\n' } },
    ]);
    expect(second.sent.map((m) => ('method' in m ? m.method : 'response'))).toEqual([
      'initialize',
      'initialized',
      'textDocument/didOpen',
      'textDocument/didOpen',
    ]);
    expect(session.connection.state).toBe('ready');
    await flush();
  });
});
