// Stops the host global-setup.ts started (architecture.md 9.0 rule 4) and removes its temporary workspace root.
// Nothing is killed when the suite ran against an external OPANET_DESIGNER_HOST_URL.

import { rmSync } from 'node:fs';
import { Env } from './global-setup';

export default async function globalTeardown(): Promise<void> {
  const pid = Number(process.env[Env.pid]);
  if (Number.isInteger(pid) && pid > 0) {
    try {
      process.kill(pid);
    } catch (error) {
      // ESRCH: the host already exited.
      if ((error as NodeJS.ErrnoException).code !== 'ESRCH') {
        throw error;
      }
    }

    await waitForExit(pid);
  }

  const tempDir = process.env[Env.tempDir];
  if (tempDir !== undefined && tempDir.length > 0) {
    rmSync(tempDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
  }
}

async function waitForExit(pid: number, timeoutMs = 10_000): Promise<void> {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    try {
      process.kill(pid, 0);
    } catch {
      return;
    }

    await new Promise((resolve) => setTimeout(resolve, 100));
  }
}
