import { defineConfig, devices } from "@playwright/test";

/**
 * Testes de ponta a ponta contra o ambiente completo (docker compose up).
 * E2E_BASE_URL: endereço do app web (padrão http://127.0.0.1:3000).
 * E2E_MAILPIT_URL: Mailpit, para ler o e-mail de confirmação (padrão http://127.0.0.1:8025).
 */
export default defineConfig({
  testDir: "./tests",
  timeout: 90_000,
  expect: { timeout: 15_000 },
  fullyParallel: true,
  workers: process.env.CI ? 2 : 3,
  retries: 0,
  reporter: process.env.CI ? [["list"], ["html", { open: "never" }]] : "list",
  use: {
    baseURL: process.env.E2E_BASE_URL ?? "http://127.0.0.1:3000",
    locale: "pt-BR",
    timezoneId: "America/Sao_Paulo",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },
  projects: [
    {
      name: "desktop-chromium",
      use: {
        ...devices["Desktop Chrome"],
        viewport: { width: 1440, height: 900 },
      },
    },
    {
      name: "desktop-safari",
      use: {
        ...devices["Desktop Safari"],
        viewport: { width: 1440, height: 900 },
      },
    },
    { name: "iphone-safari", use: { ...devices["iPhone 15"] } },
  ],
});
