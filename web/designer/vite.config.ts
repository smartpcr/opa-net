import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// The production bundle is served by the designer host (architecture.md 2.8), so it is emitted straight into the
// host's static-file root; that directory is build output and is git-ignored.
const hostWebRoot = fileURLToPath(new URL('../../src/OpaNet.Designer.Host/wwwroot', import.meta.url));

// `vite` (dev) proxies the host endpoints so the designer can run against `dotnet run` on the default loopback port.
const hostUrl = process.env.OPANET_DESIGNER_HOST ?? 'http://127.0.0.1:5000';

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
    include: ['src/**/*.test.ts', 'src/**/*.test.tsx'],
    restoreMocks: true,
  },
});
