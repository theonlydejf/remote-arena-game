import { defineConfig } from "@playwright/test";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { tmpdir } from "node:os";

const webDirectory = dirname(fileURLToPath(import.meta.url));
const projectRoot = resolve(webDirectory, "..");
process.env.ASPNETCORE_URLS = "http://127.0.0.1:8080";
process.env.ARENA_E2E_DB_PATH ??= join(tmpdir(), `remote-arena-e2e-${process.pid}.db`);
process.env.ARENA_CONNECTION_STRING = `Data Source=${process.env.ARENA_E2E_DB_PATH}`;
process.env.ARENA_ALLOWED_ORIGINS = "http://127.0.0.1:5173";
const serverEnvironment = { ...process.env };

export default defineConfig({
  testDir: "./e2e",
  fullyParallel: false,
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  reporter: "list",
  use: {
    baseURL: "http://127.0.0.1:5173",
    browserName: "chromium",
    headless: true,
  },
  webServer: [
    {
      command: "dotnet run --no-build --project src/RemoteArenaGame.Server --no-launch-profile",
      cwd: projectRoot,
      url: "http://127.0.0.1:8080/health",
      reuseExistingServer: false,
      timeout: 120_000,
      env: serverEnvironment,
    },
    {
      command: "npm run dev -- --host 127.0.0.1 --port 5173",
      cwd: webDirectory,
      url: "http://127.0.0.1:5173",
      reuseExistingServer: false,
      timeout: 120_000,
    },
  ],
});
