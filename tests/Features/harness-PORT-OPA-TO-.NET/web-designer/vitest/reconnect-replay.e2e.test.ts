// E2E-P8-02 reconnect replays documents: close code 1011 on the live socket, then the replay on the next one.
import { afterEach, expect, it, vi } from 'vitest';
import { documentUri, EditorSession } from '../../editor/session';
import { FakeMonacoModel, FakeWebSocket, input, record } from './harness';

interface Input {
  workspaceId: string;
  url: string;
  closeCode: number;
  models: { path: string; text: string }[];
  edits: { path: string; text: string }[];
}

afterEach(() => {
  vi.unstubAllGlobals();
  FakeWebSocket.opened.length = 0;
});

it('reconnect replays documents', async () => {
  const data = input<Input>();
  vi.stubGlobal('WebSocket', FakeWebSocket);

  const models = data.models.map((m) => ({ path: m.path, model: new FakeMonacoModel(documentUri(data.workspaceId, m.path), m.text) }));
  const session = new EditorSession({ workspaceId: data.workspaceId, url: data.url, languageClient: false });
  // RegoEditor registers the live Monaco models as the replay source once the editor is up.
  session.setModelSource(() => models.map((m) => m.model));
  try {
    const started = session.start();
    const first = FakeWebSocket.opened[0]!;
    first.serverOpen();
    await vi.waitFor(() => expect(first.sent.some((f) => f.method === 'initialize')).toBe(true));
    first.answer('initialize', { capabilities: {} });
    await started;

    for (const edit of data.edits) {
      const target = models.find((m) => m.path === edit.path);
      expect(target, `model ${edit.path}`).toBeDefined();
      target!.model.pushEditOperations(edit.text);
    }

    first.serverClose(data.closeCode);
    const stateAfterClose = session.connection.state;

    await vi.waitFor(() => expect(FakeWebSocket.opened.length).toBeGreaterThanOrEqual(2), { timeout: 10_000 });
    const second = FakeWebSocket.opened[1]!;
    second.serverOpen();
    await vi.waitFor(() => expect(second.sent.some((f) => f.method === 'initialize')).toBe(true));
    second.answer('initialize', { capabilities: {} });
    await vi.waitFor(() => expect(session.connection.state).toBe('ready'));

    record({
      stateAfterClose,
      finalState: session.connection.state,
      models: models.map((m) => ({ path: m.path, uri: m.model.uri.toString(), version: m.model.getVersionId(), text: m.model.getValue() })),
      sockets: FakeWebSocket.opened.map((s) => ({ url: s.url, frames: s.sent })),
    });
  } finally {
    session.dispose();
  }
});
