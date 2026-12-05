// Starts monaco-languageclient on a channel of the shared `/lsp` connection instead of a socket of its own, so Monaco
// and the canvas use one JSON-RPC session (architecture.md 2.10). Reconnects are the connection's job: the channel
// never closes underneath the client, and its `initialize` is answered from the connection's handshake.

import { MonacoLanguageClient } from 'monaco-languageclient';
import type { LanguageClientConfig } from 'monaco-languageclient/lcwrapper';
import type { ClientChannel } from '../lsp/connection';
import type { Disposable, Message } from '../lsp/jsonrpc';
import { REGO_LANGUAGE_ID } from './session';

type MessageTransports = NonNullable<LanguageClientConfig['connection']['messageTransports']>;
type Listener<T> = (value: T) => unknown;

/** `ErrorAction.Continue` and `CloseAction.DoNotRestart` of vscode-languageclient. */
const CONTINUE = 1;
const DO_NOT_RESTART = 1;

function emitter<T>() {
  const listeners = new Set<Listener<T>>();
  return {
    event: (listener: Listener<T>): Disposable => {
      listeners.add(listener);
      return { dispose: () => listeners.delete(listener) };
    },
    fire: (value: T) => listeners.forEach((listener) => listener(value)),
  };
}

export function channelTransports(channel: ClientChannel): MessageTransports {
  const readerError = emitter<Error>();
  const readerClose = emitter<void>();
  const partial = emitter<{ messageToken: number; waitingTime: number }>();
  const writerError = emitter<[Error, Message | undefined, number | undefined]>();
  const writerClose = emitter<void>();
  channel.onClose(() => {
    readerClose.fire();
    writerClose.fire();
  });

  return {
    reader: {
      onError: readerError.event,
      onClose: readerClose.event,
      onPartialMessage: partial.event,
      listen: (callback) => channel.onMessage((message) => callback(message)),
      dispose: () => undefined,
    },
    writer: {
      onError: writerError.event,
      onClose: writerClose.event,
      write: (message) => {
        channel.send(message as Message);
        return Promise.resolve();
      },
      end: () => undefined,
      dispose: () => undefined,
    },
  } as MessageTransports;
}

export async function startMonacoLanguageClient(channel: ClientChannel): Promise<Disposable> {
  const client = new MonacoLanguageClient({
    id: REGO_LANGUAGE_ID,
    name: 'OpaNet Rego language client',
    clientOptions: {
      documentSelector: [{ language: REGO_LANGUAGE_ID }],
      errorHandler: {
        error: () => ({ action: CONTINUE }),
        closed: () => ({ action: DO_NOT_RESTART }),
      },
    },
    messageTransports: channelTransports(channel),
  });
  try {
    await client.start();
  } catch (error) {
    await client.dispose().catch(() => undefined);
    throw error;
  }

  return {
    dispose: () => {
      void client.dispose().finally(() => channel.dispose());
    },
  };
}
