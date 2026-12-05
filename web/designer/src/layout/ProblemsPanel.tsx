import { useEffect, useState } from 'react';
import type { LspConnection } from '../lsp/connection';
import type { EvalDiagnostic } from '../run/api';
import { DiagnosticLine } from '../run/RunPanel';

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

export interface ProblemsPanelProps {
  connection: LspConnection | undefined;
  /** Compile errors of the last run (`422` from `/api/v1/eval`), listed after the language server's diagnostics. */
  runErrors?: readonly EvalDiagnostic[];
  /** A problem was clicked (e.g. an "Empty slot" diagnostic focuses its slot in the inspector). */
  onSelect?: (uri: string, diagnostic: Diagnostic) => void;
}

/** Lists `textDocument/publishDiagnostics` from the shared connection, newest per document, and the last run's compile errors. */
export function ProblemsPanel({ connection, runErrors = [], onSelect }: ProblemsPanelProps) {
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
  if (problems.length === 0 && runErrors.length === 0) {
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
      {runErrors.map((error, index) => (
        <li
          key={`run:${index}`}
          className={`problem problem-${error.severity === 'warning' ? 'warning' : 'error'}`}
          data-problem-source="run"
        >
          <span
            className="problem-source"
            title="Reported by the last Run; it stays until the next Run, even if the code has changed since."
          >
            (last run)
          </span>{' '}
          <DiagnosticLine diagnostic={error} />
        </li>
      ))}
    </ul>
  );
}
