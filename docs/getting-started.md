# Getting started

This guide covers the working local HTTP server and the C# and Python clients. A teacher must give each student a private student access code and a room join code.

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
    "http://127.0.0.1:8080",
    studentCode: "RAG-7K4M-P9Q2",
    displayName: "Matej");

var room = client.CreateRoom("Friday Arena");
Console.WriteLine($"Share room code: {room.JoinCode}");
while (room.GetPlayers().Count < 2)
    await Task.Delay(TimeSpan.FromSeconds(1));
room.StartMatch();
var agent = room.GetAgent();

while (agent.IsAlive && room.IsRunning)
{
    var state = room.GetState().State;
    var enemy = state?.Players.FirstOrDefault(player => player.IsAlive && player.Id != agent.Id);
    if (enemy is not null)
    {
        agent.Rotate(Direction.Right);
        agent.Shoot();
    }

    var result = agent.Move(Direction.Up);
    if (!result.Success)
        Console.WriteLine($"Move rejected: {result.FailureReason}");
}
```

Join instead of creating by using `client.JoinRoom("ABCD12")`. The server starts a match only when at least two students are in the lobby; the host example waits for a classmate before starting.

### Python

```python
from remote_arena_game import Direction, GameClient

client = GameClient(
    "http://127.0.0.1:8080",
    student_code="RAG-7K4M-P9Q2",
    display_name="Matej",
)

room = client.join_room("ABCD12")
agent = room.get_agent()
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

`(0,0)` is the top-left grid cell. X grows right and Y grows down. Movement is one orthogonal cell and is independent of orientation. Projectiles use continuous cell coordinates. Only accepted movement, a real facing change, and accepted shooting reset the configured inactivity timer; reads and rejected actions do not.

The simulation advances at 20 Hz and spectator snapshots publish at 10 Hz. Both rates are server-controlled. See [architecture decisions](./architecture.md) for collision ordering, tie-breaks, and implementation boundaries.
