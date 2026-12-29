import { defineConfig } from "@playwright/test";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { tmpdir } from "node:os";

const webDirectory = dirname(fileURLToPath(import.meta.url));
const projectRoot = resolve(webDirectory, "..");
// Keep the isolated test servers separate from a running classroom or local game.
const webUrl = "http://127.0.0.1:15173";
const apiUrl = "http://127.0.0.1:18080";
process.env.ASPNETCORE_URLS = apiUrl;
process.env.VITE_ARENA_API_URL = apiUrl;
process.env.ARENA_E2E_DB_PATH ??= join(tmpdir(), `remote-arena-e2e-${process.pid}.db`);
process.env.ARENA_CONNECTION_STRING = `Data Source=${process.env.ARENA_E2E_DB_PATH}`;
process.env.ARENA_ALLOWED_ORIGINS = webUrl;
const serverEnvironment = { ...process.env };

export default defineConfig({
  testDir: "./e2e",
  fullyParallel: false,
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  reporter: "list",
  use: {
    baseURL: webUrl,
    browserName: "chromium",
    headless: true,
  },
  webServer: [
    {
      command: "dotnet run --no-build --project src/RemoteArenaGame.Server --no-launch-profile",
      cwd: projectRoot,
      url: `${apiUrl}/health`,
      reuseExistingServer: false,
      timeout: 120_000,
      env: serverEnvironment,
    },
    {
      command: `npm run dev -- --host 127.0.0.1 --port ${new URL(webUrl).port} --strictPort --bypass-lock`,
      cwd: webDirectory,
      url: webUrl,
      reuseExistingServer: false,
      timeout: 120_000,
    },
  ],
});
