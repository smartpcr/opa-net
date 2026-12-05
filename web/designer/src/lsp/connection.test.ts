import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { LspConnection } from './connection';
import type { Message, RequestMessage } from './jsonrpc';
import { flush, MockSocket } from '../test/mockSocket';

function connect(): LspConnection {
  return new LspConnection({
    url: 'ws://localhost/lsp',
    initializeParams: () => ({ initializationOptions: { workspaceId: 'w', defaultRegoVersion: 2 } }),
    documents: () => [],
    socketFactory: (url) => new MockSocket(url),
    reconnectDelayMs: () => 0,
  });
}

describe('LspConnection', () => {
  let connection: LspConnection;

  beforeEach(() => {
    MockSocket.reset();
    connection = connect();
  });
  afterEach(() => connection.dispose());

  it('shares one session between a client channel and direct requests', async () => {
    const started = connection.start();
    const socket = MockSocket.latest();
    await socket.acceptInitialize({ capabilities: { completionProvider: {} } });
    await started;

    const channel = connection.createChannel();
    const received: Message[] = [];
    channel.onMessage((message) => received.push(message));

    // The channel's own handshake never reaches the server.
    channel.send({ jsonrpc: '2.0', id: 0, method: 'initialize', params: {} });
    channel.send({ jsonrpc: '2.0', method: 'initialized', params: {} });
    await flush();
    expect(received).toEqual([{ jsonrpc: '2.0', id: 0, result: { capabilities: { completionProvider: {} } } }]);
    expect(socket.sent.filter((m) => 'method' in m && m.method === 'initialize')).toHaveLength(1);

    // Both callers use id 1 locally; the wire ids differ and replies are routed back by them.
    channel.send({ jsonrpc: '2.0', id: 1, method: 'textDocument/hover', params: {} });
    const blockModel = connection.sendRequest('rego/blockModel', { uri: 'file:///a.rego' });
    const hover = socket.request('textDocument/hover');
    const model = socket.request('rego/blockModel');
    expect(hover.id).not.toBe(model.id);

    socket.receive({ jsonrpc: '2.0', id: model.id, result: { rules: [] } });
    socket.receive({ jsonrpc: '2.0', id: hover.id, result: { contents: 'x' } });
    await expect(blockModel).resolves.toEqual({ rules: [] });
    await flush();
    expect(received.at(-1)).toEqual({ jsonrpc: '2.0', id: 1, result: { contents: 'x' } });
  });

  it('rewrites a channel $/cancelRequest to the remapped id and drops it once the request is settled', async () => {
    const started = connection.start();
    const socket = MockSocket.latest();
    await socket.acceptInitialize();
    await started;

    // Occupy low wire ids so the channel's client id differs from its wire id.
    connection.sendRequest('rego/blockModel', {}).catch(() => undefined);
    const channel = connection.createChannel();
    channel.send({ jsonrpc: '2.0', id: 1, method: 'textDocument/completion', params: {} });
    const completion = socket.request('textDocument/completion');
    expect(completion.id).not.toBe(1);

    const cancels = () => socket.sent.filter((m) => 'method' in m && m.method === '$/cancelRequest');
    channel.send({ jsonrpc: '2.0', method: '$/cancelRequest', params: { id: 1 } });
    expect(cancels()).toEqual([{ jsonrpc: '2.0', method: '$/cancelRequest', params: { id: completion.id } }]);

    socket.receive({ jsonrpc: '2.0', id: completion.id, result: null });
    channel.send({ jsonrpc: '2.0', method: '$/cancelRequest', params: { id: 1 } });
    channel.send({ jsonrpc: '2.0', method: '$/cancelRequest', params: { id: 99 } });
    expect(cancels()).toHaveLength(1);
  });

  it('resolves whenDocumentSynced once the didChange carrying that version is on the wire', async () => {
    const started = connection.start();
    await MockSocket.latest().acceptInitialize();
    await started;

    const channel = connection.createChannel();
    const change = (version: number) =>
      channel.send({ jsonrpc: '2.0', method: 'textDocument/didChange', params: { textDocument: { uri: 'file:///a.rego', version }, contentChanges: [] } });
    change(5);
    await expect(connection.whenDocumentSynced('file:///a.rego', 5)).resolves.toBe(true);

    let synced: boolean | undefined;
    void connection.whenDocumentSynced('file:///a.rego', 6).then((value) => (synced = value));
    await flush();
    expect(synced).toBeUndefined();
    change(6);
    await flush();
    expect(synced).toBe(true);
    await expect(connection.whenDocumentSynced('file:///b.rego', 1, 0)).resolves.toBe(false);
  });

  it('fails in-flight requests on a dropped session and does not reconnect after a normal close', async () => {
    const started = connection.start();
    await MockSocket.latest().acceptInitialize();
    await started;

    const pending = connection.sendRequest('rego/blockModel', {});
    MockSocket.latest().serverClose(1011);
    await expect(pending).rejects.toThrow('code 1011');
    expect(connection.state).toBe('reconnecting');

    await new Promise((resolve) => setTimeout(resolve, 0));
    const second = MockSocket.latest();
    await second.acceptInitialize();
    expect(connection.state).toBe('ready');
    expect((second.sent[0] as RequestMessage).method).toBe('initialize');

    second.serverClose(1000);
    expect(connection.state).toBe('closed');
    expect(MockSocket.instances).toHaveLength(2);
  });

  it('keeps reconnecting through a long host outage and keeps the client channel alive', async () => {
    const started = connection.start();
    await MockSocket.latest().acceptInitialize();
    await started;

    const channel = connection.createChannel();
    let channelClosed = false;
    channel.onClose(() => {
      channelClosed = true;
    });

    // Well past the old 10-attempt budget: every attempt fails to open, as while the host rebuilds.
    MockSocket.latest().serverClose(1006);
    for (let attempt = 0; attempt < 25; attempt++) {
      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(connection.state).toBe('reconnecting');
      MockSocket.latest().serverClose(1006);
    }

    await new Promise((resolve) => setTimeout(resolve, 0));
    await MockSocket.latest().acceptInitialize();
    expect(connection.state).toBe('ready');
    expect(channelClosed).toBe(false);
    expect(MockSocket.instances).toHaveLength(27);
  });
});
