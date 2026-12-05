import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { LspConnection } from '../lsp/connection';
import type { RequestMessage } from '../lsp/jsonrpc';
import { flush, MockSocket } from '../test/mockSocket';
import { SCHEMA_TREE_METHOD, SchemaTree, type SchemaTreeNode, useSchemaTree } from './SchemaTree';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const TREE: SchemaTreeNode[] = [
  {
    path: 'input',
    type: 'object',
    children: [{ path: 'input.user', type: 'object', children: [{ path: 'input.user.role', type: 'string', children: [] }] }],
  },
  { path: 'data', type: 'object', children: [] },
];

function Panel({ connection }: { connection: LspConnection }) {
  const { roots, error } = useSchemaTree(connection, 'w1');
  return <SchemaTree roots={roots} error={error} />;
}

describe('SchemaTree', () => {
  let container: HTMLDivElement;
  let root: Root;
  let connection: LspConnection;

  beforeEach(() => {
    MockSocket.reset();
    container = document.createElement('div');
    root = createRoot(container);
    connection = new LspConnection({
      url: 'ws://host/lsp',
      initializeParams: () => ({}),
      documents: () => [],
      socketFactory: (url) => new MockSocket(url),
      reconnectDelayMs: () => 0,
    });
  });
  afterEach(() => {
    act(() => root.unmount());
    connection.dispose();
  });

  const requests = () =>
    MockSocket.instances.flatMap((socket) =>
      socket.sent.filter((message): message is RequestMessage => 'id' in message && 'method' in message && message.method === SCHEMA_TREE_METHOD),
    );

  it('renders the input/data tree from rego/schemaTree and refetches after a reconnect', async () => {
    act(() => root.render(<Panel connection={connection} />));
    void connection.start();
    await act(async () => MockSocket.latest().acceptInitialize());

    expect(requests()).toHaveLength(1);
    expect(requests()[0]?.params).toEqual({ workspaceId: 'w1' });
    await act(async () => {
      MockSocket.latest().receive({ jsonrpc: '2.0', id: requests()[0]!.id, result: TREE });
      await flush();
    });

    const role = container.querySelector('[data-path="input.user.role"]');
    expect(role?.querySelector('.schema-name')?.textContent).toBe('role');
    expect(role?.querySelector('.schema-type')?.textContent).toBe('string');
    expect(container.querySelector('[data-path="data"]')).not.toBeNull();

    await act(async () => {
      MockSocket.latest().serverClose(1011);
      await new Promise((resolve) => setTimeout(resolve, 0));
      await MockSocket.latest().acceptInitialize();
    });
    expect(requests()).toHaveLength(2);
  });
});
