import { defineConfig, devices } from '@playwright/test'

/**
 * End-to-end tests against the running stack (UI → API → RabbitMQ → Worker → PostgreSQL), crawling a local fixture
 * site. Start the stack first:
 *
 *   docker compose -f docker-compose.yml -f compose.e2e.yaml up -d --build
 *   npm run e2e
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 120_000,
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:3000',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
