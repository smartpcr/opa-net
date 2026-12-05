import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react';
import { configDefaults, defineConfig } from 'vitest/config';

// The production bundle is served by the designer host (architecture.md 2.8), so it is emitted straight into the
// host's static-file root; that directory is build output and is git-ignored.
const hostWebRoot = fileURLToPath(new URL('../../src/OpaNet.Designer.Host/wwwroot', import.meta.url));

// `vite` (dev) proxies the host endpoints so the designer can run against `dotnet run` on the default loopback port.
const hostUrl = process.env.OPANET_DESIGNER_HOST ?? 'http://127.0.0.1:5000';

// The Stage 8.1 Reqnroll steps stage QA specs under src/__forge_e2e__/ (they import the designer by relative path).
// A plain `npm test` never collects them, so a copy left behind by a killed run cannot break the suite; the steps
// name the one staged spec they run through FORGE_E2E_SPEC (a path relative to this directory).
const e2eSpec = process.env.FORGE_E2E_SPEC;

export default defineConfig({
  plugins: [react()],
  build: {
    outDir: hostWebRoot,
    emptyOutDir: true,
    assetsDir: 'assets',
    sourcemap: false,
    // Monaco and the vscode API services are large by nature; they load lazily after the shell renders.
    chunkSizeWarningLimit: 8192,
  },
  worker: {
    format: 'es',
  },
  server: {
    proxy: {
      '/api': hostUrl,
      '/healthz': hostUrl,
      '/lsp': { target: hostUrl.replace(/^http/, 'ws'), ws: true },
    },
  },
  test: {
    environment: 'jsdom',
    // e2e/*.test.ts unit-test the browser suite's host lifecycle; the browser specs themselves are e2e/*.spec.ts.
    include: e2eSpec ? [e2eSpec] : ['src/**/*.test.ts', 'src/**/*.test.tsx', 'e2e/**/*.test.ts'],
    exclude: e2eSpec ? configDefaults.exclude : [...configDefaults.exclude, 'src/__forge_e2e__/**'],
    restoreMocks: true,
  },
});
