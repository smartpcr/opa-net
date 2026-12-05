// E2E-P8-01 initialize options: the editor adapter's first frame on the real default socket factory.
import { afterEach, expect, it, vi } from 'vitest';
import { EditorSession } from '../../editor/session';
import { FakeWebSocket, input, record } from './harness';

interface Input {
  workspaceId: string;
  url: string;
}

afterEach(() => {
  vi.unstubAllGlobals();
  FakeWebSocket.opened.length = 0;
});

it('initialize options', async () => {
  const { workspaceId, url } = input<Input>();
  vi.stubGlobal('WebSocket', FakeWebSocket);

  const session = new EditorSession({ workspaceId, url, languageClient: false });
  try {
    const started = session.start();
    expect(FakeWebSocket.opened).toHaveLength(1);
    const socket = FakeWebSocket.opened[0]!;
    socket.serverOpen();
    await vi.waitFor(() => expect(socket.sent.length).toBeGreaterThan(0));
    const framesBeforeReply = [...socket.sent];

    socket.answer('initialize', { capabilities: { hoverProvider: true } });
    const result = await started;
    await vi.waitFor(() => expect(session.connection.state).toBe('ready'));

    record({
      urls: FakeWebSocket.opened.map((s) => s.url),
      sentBeforeOpen: socket.sentBeforeOpen,
      framesBeforeReply,
      frames: socket.sent,
      state: session.connection.state,
      result,
    });
  } finally {
    session.dispose();
  }
});
