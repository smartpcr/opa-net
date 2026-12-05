// Stops the host global-setup.ts started (architecture.md 9.0 rule 4) and removes its temporary workspace root.
// Nothing is killed when the suite ran against an external OPANET_DESIGNER_HOST_URL.

import { rmSync } from 'node:fs';
import { Env } from './global-setup';

/** `process.kill`'s shape; tests substitute it to simulate a process that will not exit. */
export type Signaller = (pid: number, signal?: NodeJS.Signals | number) => boolean;

const EXIT_TIMEOUT_MS = 10_000;
const killProcess: Signaller = (pid, signal) => process.kill(pid, signal);

export default async function globalTeardown(): Promise<void> {
  const pid = Number(process.env[Env.pid]);
  if (Number.isInteger(pid) && pid > 0) {
    // Throws, leaving the temporary directory for inspection, when the host outlives SIGKILL.
    await stopProcess(pid);
  }

  const tempDir = process.env[Env.tempDir];
  if (tempDir !== undefined && tempDir.length > 0) {
    rmSync(tempDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
  }
}

/** SIGTERM, then SIGKILL if the process is still alive after `timeoutMs`; fails if it survives both. */
export async function stopProcess(pid: number, timeoutMs = EXIT_TIMEOUT_MS, signal: Signaller = killProcess): Promise<void> {
  for (const name of ['SIGTERM', 'SIGKILL'] as const) {
    if (!send(pid, name, signal)) {
      return;
    }

    if (await waitForExit(pid, timeoutMs, signal)) {
      return;
    }
  }

  throw new Error(`The designer host (pid ${pid}) is still running ${timeoutMs} ms after SIGKILL`);
}

/** Polls until `pid` is gone: `true` once it exited, `false` when it is still alive at the deadline. */
export async function waitForExit(pid: number, timeoutMs: number, signal: Signaller = killProcess): Promise<boolean> {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    if (!send(pid, 0, signal)) {
      return true;
    }

    if (Date.now() >= deadline) {
      return false;
    }

    await new Promise((resolve) => setTimeout(resolve, 100));
  }
}

/** Signals `pid`: `false` when no such process exists (ESRCH); any other failure (e.g. EPERM) propagates. */
function send(pid: number, name: NodeJS.Signals | 0, signal: Signaller): boolean {
  try {
    signal(pid, name);
    return true;
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === 'ESRCH') {
      return false;
    }

    throw error;
  }
}