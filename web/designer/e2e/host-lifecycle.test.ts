// @vitest-environment node
// Failure paths of the browser suite's host lifecycle (global-setup.ts / global-teardown.ts): a stalled host must not
// hang setup, and a host that will not exit must fail teardown instead of passing as cleaned up. Runs under `npm test`;
// the browser specs (`*.spec.ts`) do not.

import { spawn } from 'node:child_process';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { afterEach, describe, expect, it } from 'vitest';
import { assertServesDesigner } from './global-setup';
import { type Signaller, stopProcess, waitForExit } from './global-teardown';

describe('assertServesDesigner', () => {
  let server: Server | undefined;

  afterEach(async () => {
    server?.closeAllConnections();
    await new Promise((resolve) => server?.close(resolve) ?? resolve(undefined));
    server = undefined;
  });

  async function serve(handler: Parameters<typeof createServer>[1]): Promise<string> {
    server = createServer(handler);
    await new Promise<void>((resolve) => server!.listen(0, '127.0.0.1', resolve));
    return `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
  }

  it('fails within the deadline when the host sends headers and then stalls the body', async () => {
    const url = await serve((_, response) => {
      response.writeHead(200, { 'content-type': 'text/html' });
      response.write('<!doctype html><div id="root">');
    });

    const started = Date.now();
    await expect(assertServesDesigner(url, 300)).rejects.toThrow('did not return a complete response within 300 ms');
    expect(Date.now() - started).toBeLessThan(5_000);
  });

  it('fails within the deadline when the host never answers', async () => {
    const url = await serve(() => undefined);

    await expect(assertServesDesigner(url, 300)).rejects.toThrow('within 300 ms');
  });

  it('accepts the designer page and rejects any other page', async () => {
    let page = '<!doctype html><div id="root"></div>';
    const url = await serve((_, response) => {
      response.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
      response.end(page);
    });

    await expect(assertServesDesigner(url, 5_000)).resolves.toBeUndefined();
    page = '<!doctype html><p>not the designer</p>';
    await expect(assertServesDesigner(url, 5_000)).rejects.toThrow('did not return the designer');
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

  it('treats only ESRCH as exited and propagates any other probe failure', async () => {
    await expect(waitForExit(4242, 200, () => { throw error('ESRCH'); })).resolves.toBe(true);
    await expect(waitForExit(4242, 200, () => { throw error('EPERM'); })).rejects.toThrow('EPERM');
    await expect(stopProcess(4242, 200, () => { throw error('EPERM'); })).rejects.toThrow('EPERM');
  });

  it('reports a live process as still running at the deadline, and stops a real one', async () => {
    const child = spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
    const pid = child.pid!;
    try {
      await expect(waitForExit(pid, 200)).resolves.toBe(false);
      await expect(stopProcess(pid, 5_000)).resolves.toBeUndefined();
      await expect(waitForExit(pid, 0)).resolves.toBe(true);
    } finally {
      child.kill('SIGKILL');
    }
  });
});
