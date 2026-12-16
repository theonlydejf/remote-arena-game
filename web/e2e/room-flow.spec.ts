import { execFileSync } from "node:child_process";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { expect, test } from "@playwright/test";
import { testDatabaseConnectionString } from "./test-database";

const projectRoot = resolve(dirname(fileURLToPath(import.meta.url)), "../..");

function issueStudentCode(label: string): string {
  const output = execFileSync(
    "dotnet",
    ["run", "--no-build", "--project", "src/RemoteArenaGame.Server", "--", "admin", "issue-code", label],
    {
      cwd: projectRoot,
      encoding: "utf8",
      env: {
        ...process.env,
        ARENA_CONNECTION_STRING: testDatabaseConnectionString,
      },
    },
  );
  const code = output.match(/Access code \(shown once\): ([A-Z0-9-]+)/)?.[1];
  if (!code) throw new Error("The server did not issue a student access code.");
  return code;
}

async function signIn(
  page: import("@playwright/test").Page,
  code: string,
  displayName: string,
): Promise<void> {
  await page.goto("/");
  await page.getByLabel("STUDENT ACCESS CODE").fill(code);
  await page.getByLabel("DISPLAY NAME").fill(displayName);
  await page.getByRole("button", { name: /Continue/ }).click();
  await expect(page.getByText(displayName, { exact: true })).toBeVisible();
}

test("host configures a team room and both players reach the results view", async ({ browser }) => {
  const hostPage = await browser.newPage();
  const playerPage = await browser.newPage();
  const pageErrors: string[] = [];
  hostPage.on("pageerror", (error) => pageErrors.push(error.message));
  playerPage.on("pageerror", (error) => pageErrors.push(error.message));

  await signIn(hostPage, issueStudentCode("Host"), "Host");
  await hostPage.getByLabel("ROOM NAME").fill("E2E Arena");
  await hostPage.getByRole("button", { name: /Create room/ }).click();
  await expect(hostPage.getByText("ROOM SETTINGS")).toBeVisible();
  const roomCode = (await hostPage.locator(".code-chip").textContent())?.trim();
  expect(roomCode).toBeTruthy();

  await signIn(playerPage, issueStudentCode("Player"), "Player");
  await playerPage.getByLabel("ROOM CODE").fill(roomCode!);
  await playerPage.getByRole("button", { name: /Join room/ }).click();
  await expect(playerPage.getByText("E2E Arena")).toBeVisible();
  await expect(hostPage.getByText("2 fighters")).toBeVisible({ timeout: 10_000 });

  const resolvedRoomResponse = await hostPage.request.get(
    `http://127.0.0.1:8080/api/v1/spectate/${roomCode}`,
  );
  expect(resolvedRoomResponse.status()).toBe(200);
  const resolvedRoom = await resolvedRoomResponse.json() as { roomId: string };
  expect((await hostPage.request.get(
    `http://127.0.0.1:8080/api/v1/rooms/${resolvedRoom.roomId}/state`,
  )).status()).toBe(200);
  expect((await hostPage.request.get(
    `http://127.0.0.1:8080/api/v1/rooms/${resolvedRoom.roomId}/map`,
  )).status()).toBe(200);

  await hostPage.getByLabel("GAME MODE").selectOption("Teams");
  await hostPage.getByLabel("IDLE TIMEOUT · SEC").fill("1");
  await hostPage.getByRole("button", { name: "Cell 3, 3: empty" }).click();
  const settingsSaved = hostPage.waitForResponse((response) =>
    response.url().includes("/settings") && response.request().method() === "PUT");
  await hostPage.getByRole("button", { name: "Save settings" }).click();
  expect((await settingsSaved).ok()).toBe(true);
  await expect(hostPage.locator(".match-heading .eyebrow")).toContainText("TEAM MATCH");
  const savedMap = await (await hostPage.request.get(
    `http://127.0.0.1:8080/api/v1/rooms/${resolvedRoom.roomId}/map`,
  )).json() as { obstacles: Array<{ x: number; y: number }> };
  expect(savedMap.obstacles).toContainEqual({ x: 3, y: 3 });
  await expect(hostPage.getByText("TEAM ASSIGNMENTS")).toBeVisible();
  const teamSelects = hostPage.locator(".teams-settings select");
  await teamSelects.nth(0).selectOption("A");
  await teamSelects.nth(1).selectOption("B");
  await hostPage.getByRole("button", { name: "Save teams" }).click();
  await hostPage.getByRole("button", { name: "Start match" }).click();

  await expect(hostPage.getByText("MATCH COMPLETE")).toBeVisible({ timeout: 15_000 });
  await hostPage.getByRole("button", { name: "Elimination order" }).click();
  await expect(hostPage.locator(".elimination-list li")).toHaveCount(2);
  await expect(playerPage.getByText("MATCH COMPLETE")).toBeVisible({ timeout: 15_000 });
  expect(pageErrors).toEqual([]);

  const consoleOutput = execFileSync(
    "dotnet",
    ["run", "--no-build", "--project", "src/RemoteArenaGame.ConsoleVisualizer", "--",
      "http://127.0.0.1:8080", roomCode!],
    {
      cwd: projectRoot,
      encoding: "utf8",
      env: {
        ...process.env,
        ARENA_CONNECTION_STRING: testDatabaseConnectionString,
      },
    },
  );
  expect(consoleOutput).toContain(`REMOTE ARENA  |  ROOM ${roomCode}`);
  expect(consoleOutput).toContain("RESULT:");

  await hostPage.close();
  await playerPage.close();
});
