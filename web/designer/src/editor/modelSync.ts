// Keeps the live Monaco model in step with buffer replacements that come from the host (conflict "Take theirs",
// reload after a failed load). Monaco owns the text while the user types, so only a new host revision is pushed in;
// otherwise the model would keep showing, and later re-save, text the store already discarded.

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
