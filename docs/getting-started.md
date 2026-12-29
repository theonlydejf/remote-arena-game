# Getting started

This guide covers the local HTTP server and the C# and Python clients. Each student needs a private student access code. Use a room join code for a class game or open [My practice](practice.md) to get a personal room and play against a bot.

## 1. Start the server

Install the .NET 10 SDK, then from the repository root:

```sh
dotnet run --project src/RemoteArenaGame.Server
```

By default the API listens on `http://127.0.0.1:8080`, stores data in `remote-arena.db`, and exposes its OpenAPI document at `/openapi/v1.json` in Development.

## 2. Get a student code

On the server machine, an instructor issues a code:

```sh
dotnet run --project src/RemoteArenaGame.Server -- admin issue-code "Student label"
```

Share each one-time displayed access code privately with its student. The server persists a SHA-256 hash of the code, not the original code. Revoke or replace a code by the student ID printed by the command:

```sh
dotnet run --project src/RemoteArenaGame.Server -- admin revoke-code <student-id>
dotnet run --project src/RemoteArenaGame.Server -- admin replace-code <student-id>
```

## 3. Create or join a room

Install the Python SDK from a checkout:

```sh
python -m pip install -e .
```

Or reference the C# SDK project from a .NET console app:

```sh
dotnet add reference /path/to/remote-arena-game/src/RemoteArenaGame.Client/RemoteArenaGame.Client.csproj
```

### C#

```csharp
using RemoteArenaGame.Client;
using RemoteArenaGame.Core;

using var client = new GameClient(
    Environment.GetEnvironmentVariable("ARENA_SERVER_URL") ?? "http://127.0.0.1:8080",
    studentCode: Environment.GetEnvironmentVariable("ARENA_STUDENT_CODE")
        ?? throw new InvalidOperationException("Set ARENA_STUDENT_CODE."),
    displayName: "Matej");

var room = await client.JoinRoomAsync(
    Environment.GetEnvironmentVariable("ARENA_ROOM_CODE")
        ?? throw new InvalidOperationException("Set ARENA_ROOM_CODE."));
var agent = room.GetAgent();
if (room.Status != "Running")
    await room.SetReadyAsync();
var state = await room.WaitForGameStartedAsync();
var result = await agent.MoveAsync(Direction.Up);
Console.WriteLine(result.Success ? "Moved" : $"Move rejected: {result.FailureReason}");
```

Each lobby member must mark themselves ready via `SetReadyAsync()` or the web UI. The server starts a three-second countdown once everyone is ready and the room has enough players. A new lobby member or an unready player cancels it; settings or team changes clear readiness. After a match or server restart, everyone must mark ready again. `WaitForGameStartedAsync()` refreshes state until the player's agent is in a running match; pass a cancellation token to stop waiting. A new player can also join a running match immediately if the room has capacity and a free spawn; in team mode they must pass an existing team ID to `JoinRoomAsync`.

Regular matches need at least two players. To practice alone, choose **Solo practice** in the room settings or create a free-for-all room with a player limit of one. Solo practice runs until the match timer ends and is excluded from the leaderboard. When creating a room on the web, clear **Join as a player** to host without an agent.

The complete [C# example](https://github.com/theonlydejf/remote-arena-game/blob/main/examples/csharp/01-connect-and-move/Program.cs) moves around a 2×2 square, observes the movement cooldown, and handles rejected moves and the end of the match. Rebuild and republish the SDK DLLs to give students these new methods.

The runnable C# and Python examples prompt for connection details that are
not set in environment variables. Enter accepts the shown defaults; student
and room codes are required. The student code is visible as you type.

#### Room status and game snapshots

`room.IsRunning` fetches the latest room state from the server on each access. In contrast, `state.Room.IsRunning` checks the room status saved in an existing snapshot; it does not fetch updates. `state.State?.Status` is the status of the match simulation itself. The room and match statuses usually agree, but can differ if saving a finished result is delayed or fails.

Refresh a snapshot when checking it in a loop:

```csharp
var state = await room.WaitForGameStartedAsync();
while (state.State?.Status == MatchStatus.Running)
{
    // Control the agent here, respecting the configured cooldowns.
    await Task.Delay(TimeSpan.FromSeconds(1));
    state = await room.GetStateAsync();
}
```

`GetStateAsync()` returns a point-in-time snapshot, not an automatically updating object. Before the first match, `state.State` can be null; between rounds, it can contain the previous finished match.

### Python

```python
import time
from remote_arena_game import Direction, GameClient

client = GameClient(
    "http://127.0.0.1:8080",
    student_code="RAG-7K4M-P9Q2",
    display_name="Matej",
)

room = client.join_room("ABCD12")
agent = room.get_agent()
# Mark yourself ready in the web UI and wait for the countdown before acting.
while not room.is_running:
    time.sleep(2)
while agent.is_alive and room.is_running:
    state = room.get_state()
    enemies = [player for player in state.players if player.is_alive and player.id != agent.id]
    if enemies:
        agent.rotate(Direction.RIGHT)
        agent.shoot()
    result = agent.move(Direction.UP)
    if not result.success:
        print(f"Move rejected: {result.failure_reason}")
```

The SDK turns ordinary game-rule rejections into `ActionResult` values. Network problems raise `GameTransportError` (Python) or the underlying `HttpRequestException` (C#); structured HTTP failures are `ClientError` and `GameApiException`.

## Async Python

```python
import asyncio

from remote_arena_game import AsyncGameClient, Direction

async def main():
    client = AsyncGameClient(
        "http://127.0.0.1:8080",
        student_code="RAG-7K4M-P9Q2",
        display_name="Matej",
    )
    room = await client.join_room("ABCD12")
    agent = room.get_agent()
    # Mark yourself ready in the web UI before the game can start.
    while not await room.get_is_running():
        await asyncio.sleep(2)
    state = await room.get_state()
    result = await agent.move(Direction.UP)
    print(state.tick, result.success)

asyncio.run(main())
```

The async Python facade runs standard-library HTTP I/O outside the event loop. C# methods have `Async` counterparts and accept cancellation tokens.

## Run the web spectator

```sh
cd web
npm ci
npm run dev
```

Open `http://localhost:5173`, sign in with a student code, then create or join a room. In production, set `VITE_ARENA_API_URL` at build time and set the server's `ARENA_ALLOWED_ORIGINS` to the exact HTTPS frontend origin. The browser keeps bearer tokens in memory only.

## Run the terminal spectator

The read-only console visualizer uses the shared room code; it does not need student credentials:

```sh
dotnet run --project src/RemoteArenaGame.ConsoleVisualizer -- http://127.0.0.1:8080 ABC123
```

Omit arguments to enter the server URL and room code interactively. It displays the same authoritative map, players, projectiles, and result as the web spectator.

## Run browser tests

```sh
cd web
npx playwright install chromium
npm run test:e2e
```

The end-to-end test starts an isolated server and exercises student sign-in, room creation/joining, settings, team assignment, match completion, and both spectator views.

## Coordinate and timing rules

By default, moving onto a tile with a living agent returns `Occupied`. The host can enable **Allow agents to share tiles** in **Room settings** and click **Save settings** before a match. To check the rule in a room snapshot, read `state.Room.Configuration.AllowTileSharing` in C# or `state.configuration.allow_tile_sharing` in Python.

`(0,0)` is the top-left grid cell. X grows right and Y grows down. Movement is one orthogonal cell and is independent of orientation. Projectiles use continuous cell coordinates. Only accepted movement, a real facing change, and accepted shooting reset the configured inactivity timer; reads and rejected actions do not.

The simulation advances at 20 Hz and spectator snapshots publish at 10 Hz. Both rates are server-controlled. See [architecture decisions](./architecture.md) for collision ordering, tie-breaks, and implementation boundaries.
