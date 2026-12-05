// Starts the designer host for the A17 browser suite (architecture.md 9.0 rule 4, `service:designer-host-process`):
// `dotnet <publishDir>/OpaNet.Designer.Host.dll` from the Stage 8.1 publish output, with the DLL path, the process
// working directory and the ASP.NET Core content root all equal to `publishDir`, so `wwwroot` is the compiled designer.
// The host binds an OS-assigned loopback port (9.0 rule 2); its `Now listening on:` line gives the `baseURL`.
// When OPANET_DESIGNER_HOST_URL is already set, that host is used and nothing is spawned.

import { type ChildProcess, spawn } from 'node:child_process';
import { createWriteStream, existsSync, mkdirSync, mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
export const publishDir = path.resolve(repoRoot, 'artifacts/designer-host');
export const hostLogPath = path.resolve(repoRoot, 'artifacts/playwright/designer-host.log');

/** Environment keys shared with global-teardown.ts (same runner process) and, for the URL, with the workers. */
export const Env = {
  url: 'OPANET_DESIGNER_HOST_URL',
  pid: 'OPANET_PW_HOST_PID',
  tempDir: 'OPANET_PW_TEMP_DIR',
} as const;

const STARTUP_TIMEOUT_MS = 60_000;
const PROBE_TIMEOUT_MS = 15_000;
const LISTENING = /Now listening on:\s*(http:\/\/\S+)/;

export default async function globalSetup(): Promise<void> {
  const external = process.env[Env.url];
  if (external !== undefined && external.length > 0) {
    await assertServesDesigner(external);
    return;
  }

  const dll = path.join(publishDir, 'OpaNet.Designer.Host.dll');
  if (!existsSync(dll)) {
    throw new Error(
      `${dll} not found. Publish the host with the designer first:\n` +
        '  dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host',
    );
  }

  const tempDir = mkdtempSync(path.join(tmpdir(), 'opanet-pw-'));
  const workspaceRoot = path.join(tempDir, 'workspaces');
  mkdirSync(workspaceRoot);
  mkdirSync(path.dirname(hostLogPath), { recursive: true });
  const log = createWriteStream(hostLogPath, { flags: 'w' });

  const child = spawn(
    'dotnet',
    [dll, '--contentRoot', publishDir, '--urls', 'http://127.0.0.1:0', '--Workspace:Root', workspaceRoot],
    {
      cwd: publishDir,
      stdio: ['ignore', 'pipe', 'pipe'],
      // The console lifetime logger must print `Now listening on:`; colour codes would split the line.
      env: {
        ...process.env,
        DOTNET_NOLOGO: '1',
        DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION: 'false',
        Logging__LogLevel__Microsoft__Hosting__Lifetime: 'Information',
      },
      windowsHide: true,
    },
  );
  process.env[Env.tempDir] = tempDir;
  if (child.pid !== undefined) {
    process.env[Env.pid] = String(child.pid);
  }

  try {
    const url = await waitForListening(child, log);
    await assertServesDesigner(url);
    process.env[Env.url] = url;
  } catch (error) {
    child.kill();
    throw new Error(`${error instanceof Error ? error.message : String(error)} (host log: ${hostLogPath})`);
  }
}

function waitForListening(child: ChildProcess, log: NodeJS.WritableStream): Promise<string> {
  return new Promise((resolve, reject) => {
    let output = '';
    let settled = false;
    const settle = (action: () => void) => {
      if (!settled) {
        settled = true;
        clearTimeout(timer);
        action();
      }
    };

    // The host keeps writing after startup; both streams are drained into the log so the pipes never fill up.
    const onData = (chunk: Buffer) => {
      log.write(chunk);
      if (settled) {
        return;
      }

      output += chunk.toString('utf8');
      const match = LISTENING.exec(output);
      if (match?.[1] !== undefined) {
        settle(() => resolve(match[1]!.replace(/\/+$/, '')));
      }
    };
    child.stdout?.on('data', onData);
    child.stderr?.on('data', onData);
    child.once('error', (error) => settle(() => reject(new Error(`Could not start dotnet: ${error.message}`))));
    child.once('exit', (code, signal) =>
      settle(() => reject(new Error(`The designer host exited before listening (code ${code}, signal ${signal}):\n${output}`))),
    );
    const timer = setTimeout(
      () => settle(() => reject(new Error(`No "Now listening on:" line within ${STARTUP_TIMEOUT_MS} ms:\n${output}`))),
      STARTUP_TIMEOUT_MS,
    );
  });
}

/**
 * Fails fast unless `GET /` is the compiled designer: 200, HTML, with the React root element. One deadline covers the
 * headers and the body, so a host that accepts the connection but stalls cannot hold global setup.
 */
export async function assertServesDesigner(url: string, timeoutMs = PROBE_TIMEOUT_MS): Promise<void> {
  const signal = AbortSignal.timeout(timeoutMs);
  let response: Response;
  let body: string;
  try {
    response = await fetch(new URL('/', url), { signal });
    body = await response.text();
  } catch (error) {
    if (signal.aborted) {
      throw new Error(`GET ${url}/ did not return a complete response within ${timeoutMs} ms`);
    }

    throw error;
  }

  const type = response.headers.get('content-type') ?? '';
  if (response.status !== 200 || !type.includes('text/html') || !body.includes('<div id="root">')) {
    throw new Error(
      `GET ${url}/ did not return the designer (status ${response.status}, content-type '${type}'); ` +
        `is ${path.join(publishDir, 'wwwroot')} the compiled designer (-p:BuildDesigner=true)?`,
    );
  }
}
