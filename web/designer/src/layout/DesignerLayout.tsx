import type { ReactNode } from 'react';

export interface DesignerLayoutProps {
  /** Palette, schema tree and file list (left rail). */
  leftRail: ReactNode;
  /** The block canvas; omitted when the canvas kill switch is off, and the editor then fills the centre. */
  canvas?: ReactNode;
  editor: ReactNode;
  inspector: ReactNode;
  /** Problems and run panel. */
  bottom: ReactNode;
  status?: ReactNode;
}

/** The designer regions of the brief's "Layout" table: left rail, centre split, right inspector, bottom panel. */
export function DesignerLayout({ leftRail, canvas, editor, inspector, bottom, status }: DesignerLayoutProps) {
  return (
    <div className="designer">
      <aside className="region region-left" aria-label="Palette, schema and files">
        {leftRail}
      </aside>
      <main
        className={`region region-centre${canvas === undefined ? ' region-centre-text-only' : ''}`}
        aria-label={canvas === undefined ? 'Editor' : 'Canvas and editor'}
      >
        {canvas !== undefined && (
          <section className="centre-pane centre-canvas" aria-label="Block canvas">
            {canvas}
          </section>
        )}
        <section className="centre-pane centre-editor" aria-label="Text editor">
          {editor}
        </section>
      </main>
      <aside className="region region-right" aria-label="Inspector">
        {inspector}
      </aside>
      <footer className="region region-bottom" aria-label="Problems and run">
        {bottom}
      </footer>
      {status !== undefined && <div className="status-bar">{status}</div>}
    </div>
  );
}

export function Panel({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div className="panel">
      <h2 className="panel-title">{title}</h2>
      <div className="panel-body">{children}</div>
    </div>
  );
}
