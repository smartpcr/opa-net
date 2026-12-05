import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { DesignerLayout } from '../layout/DesignerLayout';
import { LspConnection } from '../lsp/connection';
import type { RequestMessage } from '../lsp/jsonrpc';
import { flush, MockSocket } from '../test/mockSocket';
import { everyKindModel, FIXTURE_URI } from '../test/moduleModels';
import { BLOCK_MODEL_METHOD, BlockModelSource } from './blockModelSource';
import { useCanvasEnabled } from './useBlockModel';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

function connect(): LspConnection {
  return new LspConnection({
    url: 'ws://host/lsp',
    initializeParams: () => ({}),
    documents: () => [],
    socketFactory: (url) => new MockSocket(url),
  });
}

function blockModelRequests(socket: MockSocket): RequestMessage[] {
  return socket.sent.filter((message): message is RequestMessage => 'method' in message && message.method === BLOCK_MODEL_METHOD && 'id' in message);
}

function diagnostics(socket: MockSocket, uri: string, version: number): void {
  socket.receive({ jsonrpc: '2.0', method: 'textDocument/publishDiagnostics', params: { uri, version, diagnostics: [] } });
}

describe('BlockModelSource (S3 canvas refresh)', () => {
  let connection: LspConnection;
  let socket: MockSocket;

  beforeEach(async () => {
    MockSocket.reset();
    connection = connect();
    void connection.start();
    socket = MockSocket.latest();
    await socket.acceptInitialize();
  });
  afterEach(() => connection.dispose());

  it('requests rego/blockModel after diagnostics for the document arrive, and only for that document', async () => {
    const source = new BlockModelSource(connection, FIXTURE_URI).start();
    expect(blockModelRequests(socket)).toHaveLength(1);
    expect(blockModelRequests(socket)[0]?.params).toEqual({ textDocument: { uri: FIXTURE_URI } });
    // Not open yet on the server: no error is surfaced before its first diagnostics.
    socket.receive({ jsonrpc: '2.0', id: blockModelRequests(socket)[0]!.id, error: { code: -32602, message: 'not open' } });
    await flush();
    expect(source.getSnapshot()).toEqual({ model: undefined, error: undefined });

    diagnostics(socket, 'file:///workspaces/w/other.rego', 4);
    await flush();
    expect(blockModelRequests(socket)).toHaveLength(1);

    diagnostics(socket, FIXTURE_URI, 3);
    await flush();
    expect(blockModelRequests(socket)).toHaveLength(2);
    socket.receive({ jsonrpc: '2.0', id: blockModelRequests(socket)[1]!.id, result: everyKindModel({ version: 3 }) });
    await flush();
    expect(source.getSnapshot().model?.version).toBe(3);

    // Two publishes while one request is in flight coalesce into one follow-up request.
    diagnostics(socket, FIXTURE_URI, 4);
    diagnostics(socket, FIXTURE_URI, 4);
    diagnostics(socket, FIXTURE_URI, 5);
    await flush();
    expect(blockModelRequests(socket)).toHaveLength(3);
    socket.receive({ jsonrpc: '2.0', id: blockModelRequests(socket)[2]!.id, result: everyKindModel({ version: 4 }) });
    await flush();
    expect(blockModelRequests(socket)).toHaveLength(4);
    socket.receive({ jsonrpc: '2.0', id: blockModelRequests(socket)[3]!.id, result: everyKindModel({ version: 5 }) });
    await flush();
    expect(source.getSnapshot().model?.version).toBe(5);

    // Diagnostics for an older version than the model shown do not trigger a refetch.
    diagnostics(socket, FIXTURE_URI, 4);
    await flush();
    expect(blockModelRequests(socket)).toHaveLength(4);
    source.dispose();
  });

  it('never steps back to an older projection', async () => {
    const source = new BlockModelSource(connection, FIXTURE_URI).start();
    socket.receive({ jsonrpc: '2.0', id: blockModelRequests(socket)[0]!.id, result: everyKindModel({ version: 6 }) });
    await flush();
    diagnostics(socket, FIXTURE_URI, 6);
    await flush();
    socket.receive({ jsonrpc: '2.0', id: blockModelRequests(socket)[1]!.id, result: everyKindModel({ version: 5 }) });
    await flush();
    expect(source.getSnapshot().model?.version).toBe(6);
    source.dispose();
  });
});

describe('canvas kill switch (E2E-P8-04)', () => {
  let container: HTMLDivElement;
  let root: Root;
  let connection: LspConnection;

  function Layout({ connection }: { connection: LspConnection }) {
    const canvasEnabled = useCanvasEnabled(connection);
    return (
      <DesignerLayout
        leftRail={null}
        canvas={canvasEnabled ? <div className="test-canvas" /> : undefined}
        editor={<div className="test-editor" />}
        inspector={null}
        bottom={null}
      />
    );
  }

  beforeEach(() => {
    MockSocket.reset();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    connection = connect();
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    connection.dispose();
  });

  async function renderWith(initializeResult: unknown): Promise<void> {
    act(() => root.render(<Layout connection={connection} />));
    void connection.start();
    await act(async () => MockSocket.latest().acceptInitialize(initializeResult));
  }

  it('renders no canvas region and lets the editor fill the centre when initialize reports canvasEnabled: false', async () => {
    await renderWith({ capabilities: { experimental: { canvasEnabled: false } } });

    expect(container.querySelector('[aria-label="Block canvas"]')).toBeNull();
    expect(container.querySelector('.test-canvas')).toBeNull();
    const centre = container.querySelector('.region-centre');
    expect(centre?.classList.contains('region-centre-text-only')).toBe(true);
    expect([...(centre?.children ?? [])].map((child) => child.className)).toEqual(['centre-pane centre-editor']);
    expect(centre?.querySelector('.test-editor')).not.toBeNull();
  });

  it('keeps the canvas when the server enables it', async () => {
    await renderWith({ capabilities: { experimental: { canvasEnabled: true } } });

    expect(container.querySelector('[aria-label="Block canvas"] .test-canvas')).not.toBeNull();
    expect(container.querySelector('.region-centre-text-only')).toBeNull();
  });
});
