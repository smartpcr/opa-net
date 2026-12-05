import { useSyncExternalStore } from 'react';
import type { FileState, WorkspaceStore } from './store';

const STATUS_LABEL: Record<FileState['status'], string> = {
  unloaded: '',
  loading: 'loading…',
  clean: '',
  dirty: 'modified',
  saving: 'saving…',
  conflict: 'conflict',
  error: 'error',
};

export function FileList({ store }: { store: WorkspaceStore }) {
  const state = useSyncExternalStore(store.subscribe, store.getSnapshot);

  if (state.loadError !== undefined) {
    return (
      <p className="file-list-error" role="alert">
        Could not load workspace files: {state.loadError}
      </p>
    );
  }

  return (
    <ul className="file-list" aria-label="Workspace files">
      {state.files.map((file) => {
        const active = file.path === state.activePath;
        return (
          <li
            key={file.path}
            className={`file file-${file.status}${active ? ' file-active' : ''}`}
            data-path={file.path}
            data-status={file.status}
            aria-current={active ? 'true' : undefined}
          >
            <button type="button" className="file-name" onClick={() => void store.open(file.path)}>
              {file.path}
            </button>
            {STATUS_LABEL[file.status] !== '' && <span className="file-status">{STATUS_LABEL[file.status]}</span>}
            {file.status === 'dirty' && (
              <button type="button" className="file-save" onClick={() => void store.save(file.path)}>
                Save
              </button>
            )}
            {file.status === 'error' && (
              <span className="file-error-detail" role="alert">
                <span className="file-error-message">
                  {file.buffer === undefined ? 'Could not load' : 'Could not save'}: {file.error}
                </span>{' '}
                {file.buffer === undefined ? (
                  <button type="button" className="file-retry" onClick={() => void store.reload(file.path)}>
                    Retry
                  </button>
                ) : (
                  <button type="button" className="file-save" onClick={() => void store.save(file.path)}>
                    Save
                  </button>
                )}
              </span>
            )}
            {file.status === 'conflict' && (
              <span className="file-conflict-actions" role="alert" title={file.error}>
                <button type="button" onClick={() => void store.overwrite(file.path)}>
                  Keep mine
                </button>
                <button type="button" onClick={() => void store.reload(file.path)}>
                  Take theirs
                </button>
              </span>
            )}
          </li>
        );
      })}
    </ul>
  );
}
