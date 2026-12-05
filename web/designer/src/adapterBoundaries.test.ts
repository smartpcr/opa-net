import { describe, expect, it } from 'vitest';

// C-29: monaco-languageclient (and the Monaco packages it is built on) are wrapped by exactly one adapter module,
// `editor/`; dnd-kit is likewise confined to the `canvas/dnd/` adapter.
const RESTRICTED = [
  { pattern: /from\s+['"](monaco-languageclient|@typefox\/monaco-editor-react|@codingame\/monaco-vscode-[^'"]*|vscode)(\/[^'"]*)?['"]/, home: './editor/' },
  { pattern: /from\s+['"]@dnd-kit\//, home: './canvas/dnd/' },
];

const sources = import.meta.glob<string>(['./**/*.ts', './**/*.tsx', '!./**/*.test.ts', '!./**/*.test.tsx'], {
  query: '?raw',
  import: 'default',
  eager: true,
});

describe('adapter boundaries (C-29)', () => {
  it('imports Monaco and dnd-kit only from their adapter modules', () => {
    expect(Object.keys(sources).length).toBeGreaterThan(0);
    const violations = Object.entries(sources).flatMap(([file, text]) =>
      RESTRICTED.filter(({ pattern, home }) => !file.startsWith(home) && pattern.test(text)).map(
        ({ home }) => `${file} imports a library owned by ${home}`,
      ),
    );
    expect(violations).toEqual([]);
  });
});
