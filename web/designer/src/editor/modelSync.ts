// Keeps the live Monaco model in step with buffer replacements that come from the host (conflict "Take theirs",
// reload after a failed load). Monaco owns the text while the user types, so only a new host revision is pushed in;
// otherwise the model would keep showing, and later re-save, text the store already discarded.

import type { Disposable } from '../lsp/jsonrpc';
import { pathFromDocumentUri } from './session';

/** The part of `monaco.editor.ITextModel` the change router needs. */
export interface ObservableModel {
  readonly uri: { toString(): string };
  getValue(): string;
  onDidChangeContent(listener: () => void): Disposable;
}

/**
 * Reports every model edit against the file the model belongs to, identified by the model's own URI. The editor
 * swaps models asynchronously when the selected file changes, so "the currently selected path" is not a safe owner
 * for an incoming change: a late edit from the previous model would otherwise land in the newly selected file.
 */
export function routeModelChanges(
  workspaceId: string,
  models: { existing: readonly ObservableModel[]; onDidCreate(listener: (model: ObservableModel) => void): Disposable },
  onChange: (path: string, text: string) => void,
): Disposable {
  const subscriptions: Disposable[] = [];
  const attach = (model: ObservableModel) => {
    const path = pathFromDocumentUri(workspaceId, model.uri.toString());
    if (path !== undefined) {
      subscriptions.push(model.onDidChangeContent(() => onChange(path, model.getValue())));
    }
  };

  models.existing.forEach(attach);
  subscriptions.push(models.onDidCreate(attach));
  return { dispose: () => subscriptions.splice(0).forEach((subscription) => subscription.dispose()) };
}

/** The part of `monaco.editor.ITextModel` the sync needs. */
export interface EditableModel {
  getValue(): string;
  setValue(text: string): void;
  isDisposed?(): boolean;
}

export class ModelTextSync {
  private readonly applied = new Map<string, number>();

  /**
   * Applies `text` to `model` when `revision` is newer than the one last seen for `path`. The first revision seen for
   * a path is the one the model was created with. Returns whether the model text was replaced.
   */
  sync(path: string, revision: number, text: string, model: EditableModel | null | undefined): boolean {
    if (model === null || model === undefined || (model.isDisposed?.() ?? false)) {
      return false;
    }

    const last = this.applied.get(path);
    this.applied.set(path, revision);
    if (last === undefined || last === revision || model.getValue() === text) {
      return false;
    }

    model.setValue(text);
    return true;
  }
}
