import { defineConfig, devices } from '@playwright/test';
import { externalStack, reuseDevServers, tenantUrl } from './e2e/support/externalStack';

const devServers = reuseDevServers ? [] : [
  {
    command: 'corepack pnpm --filter @regent/tenant-dashboard exec vite --host 127.0.0.1 --port 5273 --strictPort',
    url: 'http://127.0.0.1:5273',
    reuseExistingServer: true,
    timeout: 120_000
  },
  {
    command: 'corepack pnpm --filter @regent/ops-console exec vite --host 127.0.0.1 --port 4273 --strictPort',
    url: 'http://127.0.0.1:4273',
    reuseExistingServer: true,
    timeout: 120_000
  }
];

export default defineConfig({
  testDir: './e2e',
  timeout: 60_000,
  expect: { timeout: 15_000 },
  use: { ...devices['Desktop Chrome'], baseURL: tenantUrl },
  webServer: externalStack ? undefined : [
    ...devServers,
    {
      command: 'corepack pnpm --filter @regent/tenant-dashboard build && corepack pnpm --filter @regent/tenant-dashboard exec vite preview --host 127.0.0.1 --port 5274 --strictPort',
      url: 'http://127.0.0.1:5274',
      reuseExistingServer: true,
      timeout: 120_000
    }
  ]
});
