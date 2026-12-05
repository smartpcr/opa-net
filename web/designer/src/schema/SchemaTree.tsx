// The `input` / `data` schema tree from `rego/schemaTree` (architecture.md 4.4). Each field is a canvas drag source
// (Stage 8.3): dropped on an operand slot it becomes a `ref` operand, dropped in a group a `<field> == <empty>` compare.

import { useEffect, useState } from 'react';
import { DndIds, useCanvasDraggable } from '../canvas/dnd/CanvasDnd';
import type { Disposable } from '../lsp/jsonrpc';

/** A node of the `rego/schemaTree` result (`SchemaTreeNode` in OpaNet.LanguageServer). */
export interface SchemaTreeNode {
  /** The full path, e.g. `input.user.role`. */
  path: string;
  /** `object`, `array`, `set`, `string`, `number`, `boolean`, `null`, `any`, `package` or `function`. */
  type: string;
  children: SchemaTreeNode[];
}

export const SCHEMA_TREE_METHOD = 'rego/schemaTree';

/** The part of `LspConnection` the panel needs. */
export interface SchemaTreeConnection {
  readonly state: string;
  sendRequest<R>(method: string, params?: unknown): Promise<R>;
  onStateChange(listener: (state: string) => void): Disposable;
}

type TreeState = { roots: SchemaTreeNode[] | undefined; error: string | undefined };

/** Fetches the tree for `workspaceId`, again after every reconnect (a restarted host may know other schemas). */
export function useSchemaTree(connection: SchemaTreeConnection | undefined, workspaceId: string | undefined): TreeState {
  const [state, setState] = useState<TreeState>({ roots: undefined, error: undefined });

  useEffect(() => {
    setState({ roots: undefined, error: undefined });
    if (connection === undefined || workspaceId === undefined) {
      return undefined;
    }

    let disposed = false;
    const load = () =>
      connection.sendRequest<SchemaTreeNode[]>(SCHEMA_TREE_METHOD, { workspaceId }).then(
        (roots) => !disposed && setState({ roots, error: undefined }),
        (error: unknown) =>
          !disposed && setState((current) => ({ ...current, error: error instanceof Error ? error.message : String(error) })),
      );
    // Before the first handshake the `ready` transition below triggers the first load.
    if (connection.state === 'ready') {
      void load();
    }

    const subscription = connection.onStateChange((state) => {
      if (state === 'ready') {
        void load();
      }
    });
    return () => {
      disposed = true;
      subscription.dispose();
    };
  }, [connection, workspaceId]);

  return state;
}

export function SchemaTree({ roots, error }: { roots: SchemaTreeNode[] | undefined; error?: string }) {
  if (roots === undefined) {
    return <p className="placeholder">{error === undefined ? 'Loading schema…' : `Schema unavailable: ${error}`}</p>;
  }

  return (
    <ul className="schema-tree" role="tree" aria-label="Schema">
      {roots.map((node) => (
        <SchemaNode key={node.path} node={node} />
      ))}
    </ul>
  );
}

function SchemaNode({ node }: { node: SchemaTreeNode }) {
  const name = node.path.slice(node.path.lastIndexOf('.') + 1);
  // Packages and functions are not values an operand can reference.
  const draggable = node.type !== 'package' && node.type !== 'function';
  const { ref } = useCanvasDraggable(DndIds.schema(node.path), { kind: 'schemaField', path: node.path }, !draggable);
  return (
    <li className="schema-node" role="treeitem" aria-expanded={node.children.length > 0 ? true : undefined} data-path={node.path}>
      <span ref={ref} className="schema-name" title={node.path} data-schema-field={draggable ? node.path : undefined}>
        {name}
      </span>{' '}
      <span className="schema-type">{node.type}</span>
      {node.children.length > 0 && (
        <ul role="group">
          {node.children.map((child) => (
            <SchemaNode key={child.path} node={child} />
          ))}
        </ul>
      )}
    </li>
  );
}
