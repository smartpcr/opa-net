// The real-socket / real-process twins of host-lifecycle.test.ts. They run only in the non-gating browser lane
// (A17, D10), which already owns service:designer-host-process and loopback ports; `npm test` stays mock-only.

import { spawn } from 'node:child_process';
import { createServer } from 'node:http';
import type { AddressInfo } from 'node:net';
import { expect, test } from '@playwright/test';
import { assertServesDesigner } from './global-setup';
import { stopProcess, waitForExit } from './global-teardown';

test('the readiness probe gives up on a real loopback host that stalls the body', async () => {
  const server = createServer((_, response) => {
    response.writeHead(200, { 'content-type': 'text/html' });
    response.write('<!doctype html><div id="root">');
  });
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve));
  try {
    const url = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
    await expect(assertServesDesigner(url, 300)).rejects.toThrow('did not return a complete response within 300 ms');
  } finally {
    server.closeAllConnections();
    await new Promise((resolve) => server.close(resolve));
  }
});

test('teardown reports a live process as running, then stops it', async () => {
  const child = spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
  const pid = child.pid!;
  try {
    expect(await waitForExit(pid, 200)).toBe(false);
    await stopProcess(pid, 5_000);
    expect(await waitForExit(pid, 0)).toBe(true);
  } finally {
    child.kill('SIGKILL');
  }
});