import { execFileSync } from "node:child_process";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { expect, test } from "@playwright/test";
import { testDatabaseConnectionString } from "./test-database";

const serverUrl = process.env.ASPNETCORE_URLS!;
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

  await signIn(hostPage, issueStudentCode("Host record"), "Host");
  await hostPage.getByLabel("ROOM NAME").fill("E2E Arena");
  await hostPage.getByRole("button", { name: /Create room/ }).click();
  await expect(hostPage.getByText("ROOM SETTINGS")).toBeVisible();
  await expect(hostPage.getByText("Playing as Host", { exact: true })).toBeVisible();
  const roomCode = (await hostPage.locator(".code-chip").textContent())?.trim();
  expect(roomCode).toBeTruthy();

  await signIn(playerPage, issueStudentCode("Player"), "Player");
  await playerPage.getByLabel("ROOM CODE").fill(roomCode!);
  await playerPage.getByRole("button", { name: /Join room/ }).click();
  await expect(playerPage.getByText("E2E Arena")).toBeVisible();
  await expect(playerPage.getByText("Playing as Player", { exact: true })).toBeVisible();
  await expect(hostPage.getByText("2 fighters")).toBeVisible({ timeout: 10_000 });

  const resolvedRoomResponse = await hostPage.request.get(
    `${serverUrl}/api/v1/spectate/${roomCode}`,
  );
  expect(resolvedRoomResponse.status()).toBe(200);
  const resolvedRoom = await resolvedRoomResponse.json() as { roomId: string };
  expect((await hostPage.request.get(
    `${serverUrl}/api/v1/rooms/${resolvedRoom.roomId}/state`,
  )).status()).toBe(200);
  expect((await hostPage.request.get(
    `${serverUrl}/api/v1/rooms/${resolvedRoom.roomId}/map`,
  )).status()).toBe(200);

  await hostPage.getByLabel("GAME MODE").selectOption("Teams");
  const tileSharing = hostPage.getByLabel("ALLOW AGENTS TO SHARE TILES");
  await expect(tileSharing).not.toBeChecked();
  await expect(playerPage.getByLabel("ALLOW AGENTS TO SHARE TILES")).toHaveCount(0);
  await tileSharing.check();
  await hostPage.getByLabel("IDLE TIMEOUT · SEC").fill("1");
  await hostPage.getByRole("button", { name: "Cell 3, 3: empty" }).click();
  const settingsSaved = hostPage.waitForResponse((response) =>
    response.url().includes("/settings") && response.request().method() === "PUT");
  await hostPage.getByRole("button", { name: "Save settings" }).click();
  expect((await settingsSaved).ok()).toBe(true);
  await expect(hostPage.locator(".match-heading .eyebrow")).toContainText("TEAM MATCH");
  await expect(playerPage.locator(".match-heading .eyebrow")).toContainText("TILE SHARING ON");
  const savedMap = await (await hostPage.request.get(
    `${serverUrl}/api/v1/rooms/${resolvedRoom.roomId}/map`,
  )).json() as { obstacles: Array<{ x: number; y: number }> };
  expect(savedMap.obstacles).toContainEqual({ x: 3, y: 3 });
  await expect(hostPage.getByText("TEAM ASSIGNMENTS")).toBeVisible();
  const teamSelects = hostPage.locator(".teams-settings select");
  await teamSelects.nth(0).selectOption("A");
  await teamSelects.nth(1).selectOption("B");
  await hostPage.getByRole("button", { name: "Save teams" }).click();
  const readyButton = hostPage.getByRole("button", { name: "I'm ready", exact: true });
  const notReadyButton = hostPage.getByRole("button", { name: "Not ready", exact: true });
  const ownStatus = hostPage.locator(".roster-row").filter({ hasText: "YOU ·" }).locator(".status-tag");
  await expect(ownStatus).toHaveText("NOT READY");
  await expect(readyButton).toHaveCSS("background-color", "rgb(117, 201, 184)");
  await readyButton.click();
  await expect(ownStatus).toHaveText("READY");
  await expect(notReadyButton).toBeVisible();
  await expect(notReadyButton).not.toHaveCSS("background-color", "rgb(117, 201, 184)");
  await notReadyButton.click();
  await expect(ownStatus).toHaveText("NOT READY");
  await readyButton.click();
  await playerPage.getByRole("button", { name: "I'm ready" }).click();
  await expect(hostPage.getByText("MATCH STARTS IN")).toBeVisible();

  await expect(hostPage.getByText("MATCH COMPLETE")).toBeVisible({ timeout: 15_000 });
  await hostPage.getByRole("button", { name: "Elimination order" }).click();
  await expect(hostPage.locator(".elimination-list li")).toHaveCount(2);
  await expect(playerPage.getByText("MATCH COMPLETE")).toBeVisible({ timeout: 15_000 });
  await expect(tileSharing).toBeChecked();
  await tileSharing.uncheck();
  await hostPage.getByRole("button", { name: "Save settings" }).click();
  await expect(playerPage.locator(".match-heading .eyebrow")).not.toContainText("TILE SHARING ON");
  expect(pageErrors).toEqual([]);

  const consoleOutput = execFileSync(
    "dotnet",
    ["run", "--no-build", "--project", "src/RemoteArenaGame.ConsoleVisualizer", "--",
      serverUrl, roomCode!],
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

test("a new player joins a running match", async ({ browser }) => {
  const hostPage = await browser.newPage();
  const playerPage = await browser.newPage();
  const latePage = await browser.newPage();
  await signIn(hostPage, issueStudentCode("Late test host"), "Host");
  await hostPage.getByRole("button", { name: /Create room/ }).click();
  const roomCode = (await hostPage.locator(".code-chip").textContent())!.trim();
  await signIn(playerPage, issueStudentCode("Late test player"), "Player");
  await playerPage.getByLabel("ROOM CODE").fill(roomCode);
  await playerPage.getByRole("button", { name: /Join room/ }).click();
  await expect(hostPage.getByText("2 fighters")).toBeVisible({ timeout: 10_000 });
  await hostPage.getByRole("button", { name: "I'm ready" }).click();
  await playerPage.getByRole("button", { name: "I'm ready" }).click();
  await expect(hostPage.locator(".tick-badge")).not.toHaveText("TICK —", { timeout: 10_000 });

  await signIn(latePage, issueStudentCode("Late test newcomer"), "Newcomer");
  await latePage.getByLabel("ROOM CODE").fill(roomCode);
  await latePage.getByRole("button", { name: /Join room/ }).click();
  await expect(latePage.getByText("3 fighters")).toBeVisible({ timeout: 10_000 });
  await expect(latePage.locator(".roster-row").filter({ hasText: "Newcomer" })).toContainText("ALIVE");
  await hostPage.close();
  await playerPage.close();
  await latePage.close();
});

test("a host can create and manage a room before joining as a player", async ({ page: hostPage, browser }) => {
  await signIn(hostPage, issueStudentCode("Classroom organizer"), "Organizer");
  await hostPage.getByRole("checkbox", { name: "JOIN AS A PLAYER" }).uncheck();
  await hostPage.getByRole("button", { name: /Create room/ }).click();
  await expect(hostPage.getByText("Hosting as Organizer", { exact: true })).toBeVisible();
  await expect(hostPage.getByText("0 fighters")).toBeVisible();
  await expect(hostPage.getByRole("button", { name: "I'm ready" })).toHaveCount(0);
  const roomCode = (await hostPage.locator(".code-chip").textContent())!.trim();

  await hostPage.getByLabel("IDLE TIMEOUT · SEC").fill("1");
  const settingsSaved = hostPage.waitForResponse((response) =>
    response.url().endsWith("/settings") && response.request().method() === "PUT");
  await hostPage.getByRole("button", { name: "Save settings" }).click();
  expect((await settingsSaved).ok()).toBe(true);

  const firstPlayer = await browser.newPage();
  const secondPlayer = await browser.newPage();
  for (const [page, name] of [[firstPlayer, "First"], [secondPlayer, "Second"]] as const) {
    await signIn(page, issueStudentCode(name), name);
    await page.getByLabel("ROOM CODE").fill(roomCode);
    await page.getByRole("button", { name: /Join room/ }).click();
    await page.getByRole("button", { name: "I'm ready" }).click();
  }

  await expect(hostPage.getByText("MATCH COMPLETE")).toBeVisible({ timeout: 15_000 });
  await expect(hostPage.getByText("2 fighters")).toBeVisible();
  await expect(hostPage.locator(".result-player")).toHaveCount(2);
  await expect(hostPage.locator(".result-player").filter({ hasText: "Organizer" })).toHaveCount(0);

  await hostPage.getByRole("button", { name: "Join as a player" }).click();
  await expect(hostPage.getByText("Playing as Organizer", { exact: true })).toBeVisible();
  await expect(hostPage.getByText("3 fighters")).toBeVisible();
  await expect(hostPage.getByRole("button", { name: "I'm ready" })).toBeVisible();

  await firstPlayer.close();
  await secondPlayer.close();
});

test("only the room owner can stop a running match", async ({ page: hostPage, browser }) => {
  const playerPage = await browser.newPage();
  await signIn(hostPage, issueStudentCode("Stop match host"), "Host");
  await hostPage.getByRole("button", { name: /Create room/ }).click();
  const roomCode = (await hostPage.locator(".code-chip").textContent())!.trim();
  const stopButton = hostPage.getByRole("button", { name: "Stop match" });
  const guestStopButton = playerPage.getByRole("button", { name: "Stop match" });
  await expect(stopButton).toHaveCount(0);
  await hostPage.getByLabel("IDLE TIMEOUT · SEC").fill("120");
  const settingsSaved = hostPage.waitForResponse((response) =>
    response.url().endsWith("/settings") && response.request().method() === "PUT");
  await hostPage.getByRole("button", { name: "Save settings" }).click();
  expect((await settingsSaved).ok()).toBe(true);

  const playerCode = issueStudentCode("Stop match player");
  const authentication = playerPage.waitForResponse((response) =>
    response.url().endsWith("/api/v1/auth/student") && response.ok());
  await signIn(playerPage, playerCode, "Player");
  const { accessToken } = await (await authentication).json() as { accessToken: string };
  await playerPage.getByLabel("ROOM CODE").fill(roomCode);
  await playerPage.getByRole("button", { name: /Join room/ }).click();
  await expect(hostPage.getByText("2 fighters")).toBeVisible();
  await hostPage.getByRole("button", { name: "I'm ready" }).click();
  await playerPage.getByRole("button", { name: "I'm ready" }).click();
  await expect(stopButton).toBeVisible({ timeout: 10_000 });
  await expect(playerPage.locator(".status-tag").first()).toHaveText("ALIVE");
  await expect(guestStopButton).toHaveCount(0);

  const resolvedRoom = await (await hostPage.request.get(
    `${serverUrl}/api/v1/spectate/${roomCode}`,
  )).json() as { roomId: string };
  const stopUrl = `${serverUrl}/api/v1/rooms/${resolvedRoom.roomId}/stop`;
  expect((await playerPage.request.post(stopUrl, {
    headers: { Authorization: `Bearer ${accessToken}` },
  })).status()).toBe(403);
  await expect(stopButton).toBeVisible();

  const stopped = hostPage.waitForResponse((response) =>
    response.url().endsWith(`/api/v1/rooms/${resolvedRoom.roomId}/stop`));
  await stopButton.click();
  expect((await stopped).ok()).toBe(true);
  await expect(hostPage.getByText("MATCH COMPLETE")).toBeVisible();
  await expect(playerPage.getByText("MATCH COMPLETE")).toBeVisible();
  await expect(hostPage.getByText(/FINAL RESULT · Administrative Termination/i)).toBeVisible();
  await expect(stopButton).toHaveCount(0);
  await expect(guestStopButton).toHaveCount(0);
  await expect(hostPage.getByRole("button", { name: "I'm ready" })).toBeVisible();
  await playerPage.close();
});

test("one player starts solo practice without entering the leaderboard", async ({ page }) => {
  test.setTimeout(45_000);
  await signIn(page, issueStudentCode("Practice bot"), "Practice bot");
  await page.getByRole("button", { name: /Create room/ }).click();
  await page.getByLabel("GAME MODE").selectOption("SoloPractice");
  await expect(page.getByLabel("PLAYER LIMIT")).toHaveValue("1");
  await page.getByLabel("MATCH SECONDS").fill("10");
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.locator(".match-heading .eyebrow")).toContainText("SOLO PRACTICE");
  await page.getByRole("button", { name: "I'm ready" }).click();
  await expect(page.getByText("MATCH STARTS IN")).toBeVisible();
  await expect(page.locator(".status-tag")).toHaveText("ALIVE");
  await expect(page.getByRole("heading", { name: "Practice complete" })).toBeVisible({ timeout: 15_000 });

  await page.getByRole("button", { name: "Leave room" }).click();
  const leaderboard = page.waitForResponse((response) => response.url().endsWith("/api/v1/leaderboard"));
  await page.getByRole("button", { name: /View standings/ }).click();
  const response = await leaderboard;
  expect(response.ok()).toBe(true);
  expect(await response.json()).not.toContainEqual(expect.objectContaining({ displayName: "Practice bot" }));
});

test("a personal practice room shows code-driven attempts, private bests and a read-only watch link", async ({ page, browser }) => {
  test.setTimeout(60_000);
  const api = `${serverUrl}/api/v1`;
  const code = issueStudentCode("Practice learner");
  await signIn(page, code, "Learner");
  await page.getByRole("button", { name: /My practice/i }).click();
  await expect(page.getByRole("heading", { name: "Arena preview" })).toBeVisible();
  await expect(page.getByText("(1, 5) · Facing Up")).toBeVisible();
  await expect(page.getByText("(7, 2) · Facing Up")).toBeVisible();
  await expect(page.locator(".practice-levels button:enabled")).toHaveCount(5);
  const joinCode = (await page.locator(".code-chip").innerText()).trim();
  expect(joinCode).toHaveLength(6);

  // The student's program signs in independently and reuses the permanent code.
  const auth = await (await page.request.post(api + "/auth/student", { data: { studentCode: code } })).json();
  const headers = { Authorization: `Bearer ${auth.accessToken}` };
  const joined = await (await page.request.post(api + "/rooms/join", {
    headers, data: { joinCode, displayName: "Program" },
  })).json();
  expect(joined.practiceLevel).toBe("FixedTarget");
  const path = api + "/rooms/" + joined.roomId;

  await page.context().grantPermissions(["clipboard-read", "clipboard-write"]);
  await page.getByRole("button", { name: "Copy watch link" }).click();
  const watchLink = await page.evaluate(() => navigator.clipboard.readText());
  expect(watchLink).toContain("#watch=" + joined.roomId);
  const viewer = await browser.newPage({ viewport: { width: 375, height: 812 } });
  await viewer.goto(watchLink);
  await expect(viewer.getByText(/Watching practice/)).toBeVisible();
  await expect(viewer.getByText("(7, 2) · Facing Up")).toBeVisible();
  await expect(viewer.getByRole("button", { name: "Start practice" })).toHaveCount(0);
  await expect(viewer.locator(".code-chip, .practice-levels")).toHaveCount(0);
  expect(await viewer.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375);
  expect((await viewer.request.get(api + "/practice/progress")).status()).toBe(401);
  expect((await viewer.request.post(path + "/start")).status()).toBe(401);
  expect((await (await viewer.request.get(path + "/state")).json()).room.joinCode).toBe("");

  await page.getByRole("button", { name: "Start practice" }).click();
  await expect(viewer.getByText("STARTING IN")).toBeVisible();
  await expect(page.getByRole("heading", { name: "Live arena" })).toBeVisible({ timeout: 8000 });
  let sequence = 0;
  async function act(action: string, direction?: string) {
    const response = await page.request.post(path + "/actions/" + action, {
      headers, data: { commandId: String(++sequence), direction },
    });
    expect(response.ok()).toBeTruthy();
    return (await response.json()).success;
  }
  for (let step = 0; step < 3; step++) {
    await expect.poll(() => act("move", "Up")).toBe(true);
  }
  expect(await act("rotate", "Right")).toBe(true);
  await expect(viewer.getByText("(1, 2) · Facing Right")).toBeVisible();
  expect(await act("shoot")).toBe(true);
  await expect(viewer.getByRole("heading", { name: "Level complete" })).toBeVisible();
  await expect(page.getByText("1 / 5 COMPLETE")).toBeVisible();
  await expect(viewer.getByText("1 / 5 COMPLETE")).toHaveCount(0);
  expect(await (await page.request.get(api + "/leaderboard", { headers })).json())
    .not.toContainEqual(expect.objectContaining({ displayName: "Learner" }));

  await page.getByRole("button", { name: /Moving patrol/ }).click();
  await expect(page.getByText("(7, 1) · Facing Down")).toBeVisible();
  await expect(viewer.getByRole("heading", { name: "Moving patrol" })).toBeVisible();
  await page.getByRole("button", { name: "Start practice" }).click();
  await expect(viewer.getByText(/\(7, [2-8]\) · Facing Down/)).toBeVisible({ timeout: 9000 });
  await page.getByRole("button", { name: "Stop" }).click();
  await expect(viewer.getByText("Attempt stopped")).toBeVisible();
  await page.getByRole("button", { name: "Retry" }).click();
  await page.getByRole("button", { name: "Cancel" }).click();
  await page.getByRole("button", { name: "Leave room" }).click();
  await page.getByRole("button", { name: /My practice/i }).click();
  await expect(page.locator(".code-chip")).toHaveText(joinCode);
  await expect(page.getByText("1 / 5 COMPLETE")).toBeVisible();
  await expect(page.getByRole("heading", { name: "Moving patrol" })).toBeVisible();
  await viewer.getByRole("button", { name: "Exit viewer" }).click();
  await expect(viewer.getByLabel("STUDENT ACCESS CODE")).toBeVisible();
  await viewer.goto(watchLink);
  await expect(viewer.getByText(/Watching practice/)).toBeVisible();
  await viewer.close();
});
