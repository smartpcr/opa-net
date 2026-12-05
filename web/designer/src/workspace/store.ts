// Workspace file state for the file list: the last saved text and etag per file plus the unsaved buffer. A save that
// loses an etag race (412) marks the file `conflict` and keeps the buffer, so no edit is ever discarded silently.

import { WorkspaceApi } from './api';

export type FileStatus = 'unloaded' | 'loading' | 'clean' | 'dirty' | 'saving' | 'conflict' | 'error';

export interface FileState {
  path: string;
  etag: string | undefined;
  /** The text as last loaded from or saved to the host. */
  savedText: string | undefined;
  /** The editor buffer; equals `savedText` while the file is clean. */
  buffer: string | undefined;
  status: FileStatus;
  error?: string;
  /** Incremented each time the host's text replaces the buffer, so the editor knows to replace its model text. */
  revision: number;
}

export interface WorkspaceState {
  workspaceId: string | undefined;
  files: readonly FileState[];
  activePath: string | undefined;
  loadError?: string;
}

export class WorkspaceStore {
  private state: WorkspaceState = { workspaceId: undefined, files: [], activePath: undefined };
  private readonly listeners = new Set<() => void>();
  private readonly api: WorkspaceApi;

  constructor(api: WorkspaceApi = new WorkspaceApi()) {
    this.api = api;
  }

  readonly getSnapshot = (): WorkspaceState => this.state;

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  file(path: string): FileState | undefined {
    return this.state.files.find((file) => file.path === path);
  }

  async load(workspaceId: string): Promise<void> {
    this.set({ workspaceId, files: [], activePath: undefined });
    try {
      const entries = await this.api.listFiles(workspaceId);
      const files = entries
        .map<FileState>((entry) => ({
          path: entry.path,
          etag: entry.etag,
          savedText: undefined,
          buffer: undefined,
          status: 'unloaded',
          revision: 0,
        }))
        .sort((a, b) => a.path.localeCompare(b.path));
      this.set({ ...this.state, files });
    } catch (error) {
      this.set({ ...this.state, loadError: messageOf(error) });
    }
  }

  /** Activates a file and fetches it unless its text is already loaded; a file whose load failed is fetched again. */
  async open(path: string): Promise<void> {
    this.set({ ...this.state, activePath: path });
    const file = this.file(path);
    if (file === undefined || file.buffer !== undefined || file.status === 'loading') {
      return;
    }

    await this.fetch(path);
  }

  edit(path: string, text: string): void {
    const file = this.file(path);
    if (file === undefined || file.buffer === text) {
      return;
    }

    const status: FileStatus =
      file.status === 'conflict' || file.status === 'saving' ? file.status : text === file.savedText ? 'clean' : 'dirty';
    this.update(path, { buffer: text, status });
  }

  /** Saves the buffer with `If-Match`; a 412 marks the file `conflict` and leaves the buffer untouched. */
  async save(path: string): Promise<void> {
    const file = this.file(path);
    const workspaceId = this.state.workspaceId;
    if (file === undefined || workspaceId === undefined || file.buffer === undefined || file.status === 'saving') {
      return;
    }

    const text = file.buffer;
    this.update(path, { status: 'saving', error: undefined });
    try {
      const result = await this.api.writeFile(workspaceId, path, text, file.etag);
      if (result.kind === 'conflict') {
        this.update(path, { status: 'conflict', error: 'The file changed on the host since it was loaded.' });
        return;
      }

      const current = this.file(path);
      const buffer = current?.buffer ?? text;
      this.update(path, { etag: result.etag, savedText: text, status: buffer === text ? 'clean' : 'dirty' });
    } catch (error) {
      this.update(path, { status: 'error', error: messageOf(error) });
    }
  }

  /** Conflict resolution "keep mine": adopt the host's current etag, then save the buffer over it. */
  async overwrite(path: string): Promise<void> {
    const workspaceId = this.state.workspaceId;
    if (workspaceId === undefined || this.file(path) === undefined) {
      return;
    }

    try {
      const latest = await this.api.readFile(workspaceId, path);
      this.update(path, { etag: latest.etag, savedText: latest.text, status: 'dirty' });
    } catch (error) {
      this.update(path, { status: 'error', error: messageOf(error) });
      return;
    }

    await this.save(path);
  }

  /** Conflict resolution "take theirs", or a retry after a failed load: replace the buffer with the host's text. */
  reload(path: string): Promise<void> {
    return this.fetch(path);
  }

  private async fetch(path: string): Promise<void> {
    const workspaceId = this.state.workspaceId;
    if (workspaceId === undefined) {
      return;
    }

    this.update(path, { status: 'loading', error: undefined });
    try {
      const content = await this.api.readFile(workspaceId, path);
      const revision = (this.file(path)?.revision ?? 0) + 1;
      this.update(path, { etag: content.etag, savedText: content.text, buffer: content.text, status: 'clean', revision });
    } catch (error) {
      this.update(path, { status: 'error', error: messageOf(error) });
    }
  }

  private update(path: string, patch: Partial<FileState>): void {
    this.set({
      ...this.state,
      files: this.state.files.map((file) => (file.path === path ? { ...file, ...patch } : file)),
    });
  }

  private set(state: WorkspaceState): void {
    this.state = state;
    this.listeners.forEach((listener) => listener());
  }
}

function messageOf(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
