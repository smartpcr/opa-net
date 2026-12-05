import { useEffect, useState } from 'react';
import type { LspConnection } from '../lsp/connection';

export interface Diagnostic {
  range: { start: { line: number; character: number } };
  severity?: number;
  code?: string | number;
  message: string;
}

interface PublishDiagnosticsParams {
  uri: string;
  diagnostics: Diagnostic[];
}

const SEVERITY = ['', 'error', 'warning', 'info', 'hint'];

/** Lists `textDocument/publishDiagnostics` from the shared connection, newest per document. */
export function ProblemsPanel({
  connection,
  onSelect,
}: {
  connection: LspConnection | undefined;
  /** A problem was clicked (e.g. an "Empty slot" diagnostic focuses its slot in the inspector). */
  onSelect?: (uri: string, diagnostic: Diagnostic) => void;
}) {
  const [byUri, setByUri] = useState<ReadonlyMap<string, Diagnostic[]>>(new Map());

  useEffect(() => {
    setByUri(new Map());
    if (connection === undefined) {
      return undefined;
    }

    const subscription = connection.onNotification<PublishDiagnosticsParams>(
      'textDocument/publishDiagnostics',
      (params) => setByUri((current) => new Map(current).set(params.uri, params.diagnostics)),
    );
    return () => subscription.dispose();
  }, [connection]);

  const problems = [...byUri].flatMap(([uri, diagnostics]) => diagnostics.map((diagnostic) => ({ uri, diagnostic })));
  if (problems.length === 0) {
    return <p className="problems-empty">No problems.</p>;
  }

  return (
    <ul className="problems" aria-label="Problems">
      {problems.map(({ uri, diagnostic }, index) => (
        <li
          key={`${uri}:${index}`}
          className={`problem problem-${SEVERITY[diagnostic.severity ?? 1] ?? 'error'}`}
          onClick={onSelect === undefined ? undefined : () => onSelect(uri, diagnostic)}
        >
          <span className="problem-location">
            {uri.split('/').pop()}:{diagnostic.range.start.line + 1}:{diagnostic.range.start.character + 1}
          </span>{' '}
          {diagnostic.code !== undefined && <code className="problem-code">{diagnostic.code}</code>}{' '}
          <span className="problem-message">{diagnostic.message}</span>
        </li>
      ))}
    </ul>
  );
}
