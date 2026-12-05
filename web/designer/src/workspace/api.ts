// Client for the host workspace API (architecture.md 4.5): files carry an `ETag`, and `PUT` sends it back in
// `If-Match` so a concurrent change is reported as `412 opanet_etag_mismatch` instead of being overwritten.

export interface WorkspaceSummary {
  id: string;
  name: string;
}

export interface WorkspaceFileEntry {
  path: string;
  etag: string;
}

export interface FileContent {
  text: string;
  etag: string;
}

export type SaveResult = { kind: 'saved'; etag: string } | { kind: 'conflict' };

export type FetchLike = (input: string, init?: RequestInit) => Promise<Response>;

export class WorkspaceApiError extends Error {
  readonly status: number;
  readonly code: string | undefined;

  constructor(status: number, code: string | undefined, message: string) {
    super(message);
    this.name = 'WorkspaceApiError';
    this.status = status;
    this.code = code;
  }
}

const BASE = '/api/v1/workspaces';

export function fileUrl(workspaceId: string, path: string): string {
  const encodedPath = path
    .split('/')
    .filter((segment) => segment.length > 0)
    .map(encodeURIComponent)
    .join('/');
  return `${BASE}/${encodeURIComponent(workspaceId)}/files/${encodedPath}`;
}

export class WorkspaceApi {
  private readonly fetchFn: FetchLike;

  constructor(fetchFn: FetchLike = (input, init) => fetch(input, init)) {
    this.fetchFn = fetchFn;
  }

  async listWorkspaces(): Promise<WorkspaceSummary[]> {
    return (await this.json(BASE)) as WorkspaceSummary[];
  }

  async listFiles(workspaceId: string): Promise<WorkspaceFileEntry[]> {
    return (await this.json(`${BASE}/${encodeURIComponent(workspaceId)}/files`)) as WorkspaceFileEntry[];
  }

  async readFile(workspaceId: string, path: string): Promise<FileContent> {
    const response = await this.fetchFn(fileUrl(workspaceId, path));
    await ensureOk(response);
    return { text: await response.text(), etag: response.headers.get('ETag') ?? '' };
  }

  /** Writes `text`; `etag` is sent as `If-Match` (omitted for a new file). */
  async writeFile(workspaceId: string, path: string, text: string, etag: string | undefined): Promise<SaveResult> {
    const headers: Record<string, string> = { 'Content-Type': 'text/plain; charset=utf-8' };
    if (etag !== undefined && etag.length > 0) {
      headers['If-Match'] = etag;
    }

    const response = await this.fetchFn(fileUrl(workspaceId, path), { method: 'PUT', headers, body: text });
    if (response.status === 412) {
      return { kind: 'conflict' };
    }

    await ensureOk(response);
    return { kind: 'saved', etag: response.headers.get('ETag') ?? '' };
  }

  private async json(url: string): Promise<unknown> {
    const response = await this.fetchFn(url, { headers: { Accept: 'application/json' } });
    await ensureOk(response);
    const contentType = response.headers.get('Content-Type') ?? '';
    if (!isJsonContentType(contentType)) {
      // The host serves index.html for unmapped routes, so an unserved API answers 200 with the SPA page.
      throw new WorkspaceApiError(
        response.status,
        'opanet_unexpected_response',
        `Workspace API not available: ${url} returned ${contentType || 'no content type'} instead of JSON.`,
      );
    }

    return response.json();
  }
}

function isJsonContentType(contentType: string): boolean {
  const mediaType = contentType.split(';')[0]?.trim().toLowerCase() ?? '';
  return mediaType === 'application/json' || mediaType.endsWith('+json');
}

async function ensureOk(response: Response): Promise<void> {
  if (response.ok) {
    return;
  }

  let code: string | undefined;
  let message = `${response.status} ${response.statusText}`.trim();
  try {
    const body = (await response.json()) as { code?: string; message?: string };
    code = body.code;
    message = body.message ?? message;
  } catch {
    // Non-JSON error body; keep the status line.
  }

  throw new WorkspaceApiError(response.status, code, message);
}
