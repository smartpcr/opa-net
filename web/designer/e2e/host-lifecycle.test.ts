// @vitest-environment node
// Failure paths of the browser suite's host lifecycle (global-setup.ts / global-teardown.ts): a stalled host must not
// hang setup, and a host that will not exit must fail teardown instead of passing as cleaned up. Runs under `npm test`,
// so it opens no sockets and starts no processes: `fetch` and the process signaller are test doubles. The real
// loopback/process twins live in host-lifecycle.spec.ts (the non-gating browser lane).

import { afterEach, describe, expect, it, vi } from 'vitest';
import { assertServesDesigner } from './global-setup';
import { type Signaller, stopProcess, waitForExit } from './global-teardown';

const URL_UNDER_TEST = 'http://127.0.0.1:1';

/** A `fetch` double: `respond` builds the response; like the platform fetch, an abort errors a pending body read. */
function stubFetch(respond: (signal: AbortSignal) => Promise<Response>): void {
  vi.stubGlobal('fetch', (_: unknown, init?: RequestInit) => respond(init!.signal!));
}

function rejectOnAbort(signal: AbortSignal): Promise<never> {
  return new Promise((_, reject) => signal.addEventListener('abort', () => reject(signal.reason), { once: true }));
}

describe('assertServesDesigner', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('fails within the deadline when the host sends headers and then stalls the body', async () => {
    stubFetch(async (signal) => {
      const body = new ReadableStream<Uint8Array>({
        start(controller) {
          controller.enqueue(new TextEncoder().encode('<!doctype html><div id="root">'));
          signal.addEventListener('abort', () => controller.error(signal.reason), { once: true });
        },
      });
      return new Response(body, { status: 200, headers: { 'content-type': 'text/html' } });
    });

    const started = Date.now();
    await expect(assertServesDesigner(URL_UNDER_TEST, 100)).rejects.toThrow('did not return a complete response within 100 ms');
    expect(Date.now() - started).toBeLessThan(5_000);
  });

  it('fails within the deadline when the host never answers', async () => {
    stubFetch((signal) => rejectOnAbort(signal));

    await expect(assertServesDesigner(URL_UNDER_TEST, 100)).rejects.toThrow('within 100 ms');
  });

  it('accepts the designer page and rejects any other page', async () => {
    let page = '<!doctype html><div id="root"></div>';
    stubFetch(async () => new Response(page, { status: 200, headers: { 'content-type': 'text/html; charset=utf-8' } }));

    await expect(assertServesDesigner(URL_UNDER_TEST, 5_000)).resolves.toBeUndefined();
    page = '<!doctype html><p>not the designer</p>';
    await expect(assertServesDesigner(URL_UNDER_TEST, 5_000)).rejects.toThrow('did not return the designer');
  });

  it('propagates a transport failure that is not the deadline', async () => {
    stubFetch(() => Promise.reject(new TypeError('fetch failed')));

    await expect(assertServesDesigner(URL_UNDER_TEST, 5_000)).rejects.toThrow('fetch failed');
  });
});

describe('stopProcess', () => {
  const error = (code: string) => Object.assign(new Error(code), { code });

  it('fails explicitly when the process is still running after SIGTERM and SIGKILL', async () => {
    const sent: (NodeJS.Signals | number | undefined)[] = [];
    const alive: Signaller = (_, signal) => {
      sent.push(signal);
      return true;
    };

    await expect(stopProcess(4242, 200, alive)).rejects.toThrow('(pid 4242) is still running 200 ms after SIGKILL');
    expect(sent).toContain('SIGTERM');
    expect(sent).toContain('SIGKILL');
  });

  it('returns once the process exits after SIGTERM, without sending SIGKILL', async () => {
    const sent: (NodeJS.Signals | number | undefined)[] = [];
    let probes = 0;
    const exitsSoon: Signaller = (_, signal) => {
      sent.push(signal);
      if (signal === 0 && ++probes > 2) {
        throw error('ESRCH');
      }

      return true;
    };

    await expect(stopProcess(4242, 5_000, exitsSoon)).resolves.toBeUndefined();
    expect(sent).not.toContain('SIGKILL');
  });

  it('treats only ESRCH as exited and propagates any other probe failure', async () => {
    await expect(waitForExit(4242, 200, () => { throw error('ESRCH'); })).resolves.toBe(true);
    await expect(waitForExit(4242, 200, () => { throw error('EPERM'); })).rejects.toThrow('EPERM');
    await expect(stopProcess(4242, 200, () => { throw error('EPERM'); })).rejects.toThrow('EPERM');
  });
});