import { useSyncExternalStore } from 'react';
import type { EditorSession } from './session';

/** Shows a failed Monaco language-client start and lets the user retry it. */
export function LanguageClientStatus({ session }: { session: EditorSession }) {
  const error = useSyncExternalStore(session.onLanguageClientError, session.getLanguageClientError);
  if (error === undefined) {
    return null;
  }

  return (
    <p className="language-client-error" role="alert">
      Language features are unavailable: {error.message}{' '}
      <button type="button" onClick={() => void session.startLanguageClient().catch(() => undefined)}>
        Retry
      </button>
    </p>
  );
}
