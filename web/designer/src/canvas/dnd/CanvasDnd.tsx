// The canvas's one dnd-kit adapter (C-29): every `@dnd-kit/*` import lives in this module. It turns dnd-kit's drag
// operations into the canvas's own `DragSource` / `DropTarget` vocabulary (`../interactions`), so nothing else in the
// app knows about dnd-kit. Groups are nested sortable containers: each condition is a sortable item of its parent group
// (dropping on it means "insert before it"), and each group ends with an append zone. Deeper targets get a higher
// collision priority, so the innermost group under the pointer wins.

import { DragDropProvider, useDragDropManager, useDraggable, useDragOperation, useDroppable } from '@dnd-kit/react';
import { useSortable } from '@dnd-kit/react/sortable';
import { createContext, type MutableRefObject, type ReactNode, useContext, useEffect } from 'react';
import { ACCEPTS, type DragSource, type DropCheck, type DropTarget } from '../interactions';

interface CanvasDndData {
  source?: DragSource;
  target?: DropTarget;
  [key: string]: unknown;
}

/** Drives drags programmatically: the tests use it, since jsdom cannot produce the pointer geometry dnd-kit reads. */
export interface CanvasDndDriver {
  /** Starts dragging the draggable `sourceId` and hovers the droppable `targetId`. */
  hover(sourceId: string, targetId: string): Promise<void>;
  /** Ends the current drag on its target (`cancel` drops nowhere). */
  release(cancel?: boolean): void;
}

/** The dnd ids of canvas elements; `driver.hover` addresses them. */
export const DndIds = {
  block: (id: string) => `block:${id}`,
  groupEnd: (id: string) => `group-end:${id}`,
  operand: (id: string, slot: string) => `operand:${id}:${slot}`,
  rule: (id: string) => `rule:${id}`,
  rulePosition: (id: string) => `rule-position:${id}`,
  rulesEnd: 'rules-end',
  palette: (key: string) => `palette:${key}`,
  schema: (path: string) => `schema:${path}`,
};

export interface CanvasDndProviderProps {
  children?: ReactNode;
  /** A drag ended on a drop target. */
  onDrop?: (source: DragSource, target: DropTarget) => void;
  /** Hover pre-validation: the verdict a drop target shows while a source hovers it. */
  check?: (source: DragSource, target: DropTarget) => DropCheck;
  /** No visual plugins (drag overlay, feedback animation): jsdom lacks the Web Animations API they need. */
  headless?: boolean;
  driverRef?: MutableRefObject<CanvasDndDriver | undefined>;
}

const CheckContext = createContext<(source: DragSource, target: DropTarget) => DropCheck>(() => ({ allowed: true }));

export function CanvasDndProvider({ children, onDrop, check, headless = false, driverRef }: CanvasDndProviderProps) {
  return (
    <DragDropProvider<CanvasDndData>
      {...(headless ? { plugins: [] } : {})}
      // The canvas re-renders from the server's model after the edit; dnd-kit must not reorder the DOM optimistically.
      onDragOver={(event) => event.preventDefault()}
      onDragEnd={(event) => {
        const source = event.operation.source?.data?.source;
        const target = event.operation.target?.data?.target;
        if (!event.canceled && source !== undefined && target !== undefined) {
          onDrop?.(source, target);
        }
      }}
    >
      <CheckContext.Provider value={check ?? (() => ({ allowed: true }))}>
        {driverRef !== undefined && <Driver driverRef={driverRef} />}
        {children}
      </CheckContext.Provider>
    </DragDropProvider>
  );
}

function Driver({ driverRef }: { driverRef: MutableRefObject<CanvasDndDriver | undefined> }) {
  const manager = useDragDropManager();
  useEffect(() => {
    if (manager === null) {
      return undefined;
    }

    driverRef.current = {
      hover: async (sourceId, targetId) => {
        manager.actions.setDragSource(sourceId);
        manager.actions.start({ coordinates: { x: 0, y: 0 } });
        await manager.actions.setDropTarget(targetId);
      },
      release: (cancel = false) => {
        manager.actions.stop({ canceled: cancel });
      },
    };
    return () => {
      driverRef.current = undefined;
    };
  }, [manager, driverRef]);
  return null;
}

/** The verdict shown on a drop target while something hovers it: `undefined` when nothing does. */
export type DropVerdict = DropCheck | undefined;

function useVerdict(target: DropTarget | undefined, isDropTarget: boolean): DropVerdict {
  const check = useContext(CheckContext);
  const { source } = useDragOperation<CanvasDndData>();
  const dragged = source?.data?.source;
  return isDropTarget && target !== undefined && dragged !== undefined ? check(dragged, target) : undefined;
}

/** A drag source that is not a drop target: palette entries, schema fields and rule cards. */
export function useCanvasDraggable(id: string, source: DragSource, disabled = false) {
  const { ref, handleRef, isDragging } = useDraggable<CanvasDndData>({ id, type: source.kind, data: { source }, disabled });
  return { ref, handleRef, isDragging };
}

/** A drop target that is not a drag source: operand slots, group append zones and rule positions. */
export function useCanvasDroppable(id: string, target: DropTarget, depth: number, disabled = false) {
  const { ref, isDropTarget } = useDroppable<CanvasDndData>({
    id,
    data: { target },
    accept: [...ACCEPTS[target.kind]],
    // Operand slots sit inside their block's sortable item; they must win over it.
    collisionPriority: depth * 2 + (target.kind === 'operand' ? 1 : 0),
    disabled,
  });
  return { ref, isDropTarget, verdict: useVerdict(target, isDropTarget && !disabled) };
}

/**
 * A condition as a sortable item of its parent group: dragged by its handle (`move`), and a drop target meaning
 * "insert before me" (`target.index` is the item's index in the group).
 */
export function useCanvasSortable(
  id: string,
  index: number,
  groupId: string,
  source: DragSource,
  target: DropTarget,
  depth: number,
  disabled = false,
) {
  const { ref, handleRef, isDragging, isDropTarget } = useSortable<CanvasDndData>({
    id,
    index,
    group: groupId,
    type: source.kind,
    accept: [...ACCEPTS[target.kind]],
    collisionPriority: depth * 2,
    data: { source, target },
    disabled,
  });
  return { ref, handleRef, isDragging, isDropTarget, verdict: useVerdict(target, isDropTarget && !disabled) };
}
