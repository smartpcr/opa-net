// The A17 browser suite (architecture.md 9.1, D10): real Chromium against the real designer host process. CI-only and
// never gate-blocking; `npm test` (Vitest) does not collect these specs. Run with `npm run test:e2e` after
// `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host`.

import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  testMatch: '**/*.spec.ts',
  outputDir: '../test-results',
  // `globalSetup` starts one host on an OS-assigned port and exports its URL; `globalTeardown` kills it (9.0 rule 4).
  globalSetup: './global-setup.ts',
  globalTeardown: './global-teardown.ts',
  // Each test seeds its own workspace, so tests within and across workers never share state.
  fullyParallel: true,
  workers: process.env.CI ? 2 : undefined,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  timeout: 60_000,
  expect: { timeout: 15_000 },
  reporter: process.env.CI ? [['list'], ['html', { outputFolder: '../playwright-report', open: 'never' }]] : 'list',
  use: {
    // Set by global-setup.ts in the runner process before workers start; workers inherit it.
    baseURL: process.env.OPANET_DESIGNER_HOST_URL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1600, height: 1000 } } }],
});
