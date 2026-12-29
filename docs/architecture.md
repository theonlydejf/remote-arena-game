# Architecture and initial decisions

## Reference project findings

The [Remote Explorer Game](https://github.com/theonlydejf/remote-explorer-game) provides useful educational prior art:

- Its `RemoteGameSessionFactory` and `RemoteGameSession` give students a small, approachable facade over HTTP.
- The C# and Python libraries use corresponding synchronous and asynchronous entry points.
- Its examples progress from simple movement to feedback, multiple agents, and asynchronous clients.
- The console visualizer reads the same local session model rather than owning a second game simulation.
- Its package metadata and documentation are maintained alongside their source code.

The reference is a single .NET project whose core session types, HTTP listener, game state, and console visualizer share an assembly. Its server stores sessions in process-local dictionaries, uses an HTTP listener and request-driven movement, and does not provide rooms, matches, persistent identities, moving projectiles, or a continuously advancing match. Those implementation details do not meet this project's concurrency or authority requirements and are not being copied.

## Component boundaries

```text
RemoteArenaGame.Core
  deterministic map, match, action validation, projectiles, collision, outcome
                |
                v
RemoteArenaGame.Server
  authentication, room lifecycle, serialized commands, clock/host, API, persistence
       |                        |
       v                        v
C# and Python SDKs       web and terminal spectators
  typed HTTP facade       read-only snapshots
```

The engine has no ASP.NET, database, console, or browser dependency. The server serializes calls for an individual room; separate rooms can advance independently. SDKs and visualizers consume server snapshots and do not duplicate game rules.

## Decisions and critical invariants

1. **Coordinates:** integer cells use `(0,0)` at the top left; X increases right and Y increases down. A projectile uses continuous cell-space coordinates.
2. **Movement** covers one orthogonal cell per accepted move, independent of facing. Living agents block their cells unless the host enables `AllowTileSharing`. Walls and arena boundaries always block movement. Rejected moves do not count as activity.
3. **Simulation clock:** the core takes explicit elapsed time in `Advance`. A host supplies monotonic elapsed intervals; tests use exact deterministic intervals and never sleep.
4. **Action semantics:** actions return only after authoritative validation and application. A command ID is scoped to its player and repeated IDs return the original result. Successful movement, actual rotation, and accepted shooting are qualifying actions.
5. **Projectiles:** continuous segments are tested against map cells and living-agent cells. Earliest collision wins; exact-time ties prefer a wall, then a player ordered by stable ID, then the arena boundary. Projectile processing uses stable projectile IDs.
6. **Ordering and tie-breaks:** players, maps, projectiles, and elimination processing use explicit stable ordering. The most recent qualifying action wins a time-limit or all-eliminated tie; equal sequences fall back to ordinal player ID, and team selection is resolved from the chosen player's team.
7. **Isolation:** a match instance owns its mutable state. Its room aggregate serializes server-side writers and publishes immutable snapshots.
8. **No sensors:** snapshots expose all map obstacles, living/dead players, and active projectiles. Polling and other reads never update activity.

## Reference-to-new-project mapping

| Reference concept | New project approach |
| --- | --- |
| `IGameSession` / `RemoteGameSession` | Typed `GameClient`, `ClientRoomSession`, and `AgentClient` facades |
| `RemoteGameSessionFactory` | Student-code-authenticated `GameClient` construction |
| Movement result types | `ActionResult` with success or a typed game-rule rejection |
| Server-side `ConnectionHandler` | Room-scoped authoritative command processor and hosted simulation |
| Console visualizer | `RemoteArenaGame.ConsoleVisualizer`, a read-only consumer of public room snapshots |
| C# and Python examples | Matching initial SDK examples targeting the same versioned API |

The browser and terminal spectators use the same server snapshots; neither simulates game rules locally. GitHub Actions validates .NET and Python tests, web builds, and a browser-driven room workflow.
