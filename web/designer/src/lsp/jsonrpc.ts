// JSON-RPC 2.0 message shapes exchanged with the host's `/lsp` endpoint (one message per WebSocket text frame,
// StreamJsonRpc `WebSocketMessageHandler`; architecture.md 4.4).

export type RequestId = number | string;

export interface RequestMessage {
  jsonrpc: '2.0';
  id: RequestId;
  method: string;
  params?: unknown;
}

export interface NotificationMessage {
  jsonrpc: '2.0';
  method: string;
  params?: unknown;
}

export interface ResponseError {
  code: number;
  message: string;
  data?: unknown;
}

export interface ResponseMessage {
  jsonrpc: '2.0';
  id: RequestId | null;
  result?: unknown;
  error?: ResponseError;
}

export type Message = RequestMessage | NotificationMessage | ResponseMessage;

export const ErrorCodes = {
  MethodNotFound: -32601,
  /** LSP `ContentModified`: the request named a document version the server no longer has (architecture.md 4.4.2). */
  ContentModified: -32801,
  /** LSP `RequestFailed`: the request was in flight when the connection dropped. */
  RequestFailed: -32803,
} as const;

export function isRequest(message: Message): message is RequestMessage {
  return 'method' in message && 'id' in message && message.id !== undefined && message.id !== null;
}

export function isNotification(message: Message): message is NotificationMessage {
  return 'method' in message && !('id' in message && message.id !== undefined && message.id !== null);
}

export function isResponse(message: Message): message is ResponseMessage {
  return !('method' in message) && 'id' in message;
}

/** A JSON-RPC error response surfaced to callers of `LspConnection.sendRequest`. */
export class RpcError extends Error {
  readonly code: number;
  readonly data: unknown;

  constructor(error: ResponseError) {
    super(error.message);
    this.name = 'RpcError';
    this.code = error.code;
    this.data = error.data;
  }
}

export interface Disposable {
  dispose(): void;
}
