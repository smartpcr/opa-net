// Shared plumbing for the Stage 8.1 E2E Vitest specs. The step definitions copy this folder into
// web/designer/src/__forge_e2e__/ (so the specs resolve the real designer modules and node_modules), pass the
// scenario's Gherkin data through FORGE_E2E_INPUT and assert the JSON this spec writes to FORGE_E2E_OBSERVATIONS.

import { readFileSync, writeFileSync } from 'node:fs';

export function input<T>(): T {
  const path = process.env.FORGE_E2E_INPUT;
  if (path === undefined || path === '') {
    throw new Error('FORGE_E2E_INPUT is not set; run this spec through the Reqnroll step definitions.');
  }

  return JSON.parse(readFileSync(path, 'utf8')) as T;
}

export function record(observation: unknown): void {
  const path = process.env.FORGE_E2E_OBSERVATIONS;
  if (path === undefined || path === '') {
    throw new Error('FORGE_E2E_OBSERVATIONS is not set; run this spec through the Reqnroll step definitions.');
  }

  writeFileSync(path, JSON.stringify(observation, null, 2), 'utf8');
}

// eslint-disable-next-line @typescript-eslint/no-explicit-any
export type Frame = Record<string, any>;

/** Stands in for the browser `WebSocket` global, so the connection's default socket factory is what runs. */
export class FakeWebSocket {
  static readonly CONNECTING = 0;
  static readonly OPEN = 1;
  static readonly CLOSING = 2;
  static readonly CLOSED = 3;
  static readonly opened: FakeWebSocket[] = [];

  readonly url: string;
  readyState = FakeWebSocket.CONNECTING;
  onopen: ((event: Event) => void) | null = null;
  onclose: ((event: CloseEvent) => void) | null = null;
  onmessage: ((event: MessageEvent) => void) | null = null;
  onerror: ((event: Event) => void) | null = null;
  readonly sent: Frame[] = [];
  readonly sentBeforeOpen: Frame[] = [];

  constructor(url: string) {
    this.url = url;
    FakeWebSocket.opened.push(this);
  }

  send(data: string): void {
    const frame = JSON.parse(data) as Frame;
    if (this.readyState !== FakeWebSocket.OPEN) {
      this.sentBeforeOpen.push(frame);
      return;
    }

    this.sent.push(frame);
  }

  close(code = 1000): void {
    this.serverClose(code);
  }

  serverOpen(): void {
    this.readyState = FakeWebSocket.OPEN;
    this.onopen?.(new Event('open'));
  }

  serverClose(code: number): void {
    if (this.readyState === FakeWebSocket.CLOSED) {
      return;
    }

    this.readyState = FakeWebSocket.CLOSED;
    this.onclose?.({ code, reason: '', wasClean: code === 1000 } as CloseEvent);
  }

  serverSend(message: Frame): void {
    this.onmessage?.({ data: JSON.stringify(message) } as MessageEvent);
  }

  /** Answers the first request of `method` the client sent on this socket. */
  answer(method: string, result: unknown): void {
    const request = this.sent.find((frame) => frame.method === method && 'id' in frame);
    if (request === undefined) {
      throw new Error(`No ${method} request was sent on ${this.url}.`);
    }

    this.serverSend({ jsonrpc: '2.0', id: request.id, result });
  }
}

/** A Monaco text-model stand-in: every edit bumps the version id, as `ITextModel.pushEditOperations` does. */
export class FakeMonacoModel {
  readonly uri: { toString(): string };
  private value: string;
  private versionId = 1;
  private readonly undoStack: string[] = [];

  constructor(uri: string, text: string) {
    this.uri = { toString: () => uri };
    this.value = text;
  }

  getLanguageId(): string {
    return 'rego';
  }

  getVersionId(): number {
    return this.versionId;
  }

  getValue(): string {
    return this.value;
  }

  isDisposed(): boolean {
    return false;
  }

  /** Replaces the whole text as one undo stop. */
  pushEditOperations(text: string): void {
    this.undoStack.push(this.value);
    this.value = text;
    this.versionId += 1;
  }

  undo(): void {
    const previous = this.undoStack.pop();
    if (previous !== undefined) {
      this.value = previous;
      this.versionId += 1;
    }
  }
}
