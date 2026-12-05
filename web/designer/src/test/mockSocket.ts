import type { SocketLike } from '../lsp/connection';
import type { Message, RequestMessage } from '../lsp/jsonrpc';

/** A scripted WebSocket: records every frame the client sends and lets a test open, answer and close it. */
export class MockSocket implements SocketLike {
  static readonly instances: MockSocket[] = [];

  readonly url: string;
  readyState = 0;
  onopen: ((event: Event) => void) | null = null;
  onclose: ((event: CloseEvent) => void) | null = null;
  onmessage: ((event: MessageEvent) => void) | null = null;
  onerror: ((event: Event) => void) | null = null;
  readonly sent: Message[] = [];

  constructor(url: string) {
    this.url = url;
    MockSocket.instances.push(this);
  }

  static reset(): void {
    MockSocket.instances.length = 0;
  }

  static latest(): MockSocket {
    const socket = MockSocket.instances.at(-1);
    if (socket === undefined) {
      throw new Error('No socket was opened.');
    }

    return socket;
  }

  send(data: string): void {
    this.sent.push(JSON.parse(data) as Message);
  }

  close(code = 1000): void {
    this.serverClose(code);
  }

  open(): void {
    this.readyState = 1;
    this.onopen?.(new Event('open'));
  }

  serverClose(code: number): void {
    if (this.readyState === 3) {
      return;
    }

    this.readyState = 3;
    this.onclose?.({ code } as CloseEvent);
  }

  receive(message: Message): void {
    this.onmessage?.({ data: JSON.stringify(message) } as MessageEvent);
  }

  request(method: string): RequestMessage {
    const found = this.sent.find(
      (message): message is RequestMessage => 'id' in message && 'method' in message && message.method === method,
    );
    if (found === undefined) {
      throw new Error(`No ${method} request was sent.`);
    }

    return found;
  }

  /** Opens the socket and answers `initialize` with `result`. */
  async acceptInitialize(result: unknown = { capabilities: {} }): Promise<void> {
    this.open();
    this.receive({ jsonrpc: '2.0', id: this.request('initialize').id, result });
    await flush();
  }
}

/** Lets pending promise continuations run. */
export async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) {
    await Promise.resolve();
  }
}
