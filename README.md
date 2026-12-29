# Remote Arena Game

Remote Arena Game is an educational multiplayer programming game. Students use C# or Python programs to control agents in a shared grid arena; the server owns the simulation and spectators receive read-only state.

Students can also open [My practice](./docs/practice.md) to play five bot levels in a personal room, watch their code run live, and share a read-only watch link.

## Current status

The deterministic C# game engine, versioned HTTP room server, student-code authentication, SQLite persistence, initial C# and Python SDKs, and React spectator/lobby UI are implemented. The host can configure match rules, map walls/spawn points, and team assignments in the lobby. Web and terminal spectators consume the same read-only server snapshots. Automated .NET/Python/web builds run in GitHub Actions, and Docker Compose packages the server and web app.

## Build and test

Requires .NET 10, Python 3.10+, and Node.js 22.12+ for the web tools.

```sh
dotnet build RemoteArenaGame.slnx
dotnet test RemoteArenaGame.slnx
PYTHONPATH=py-lib python3 -m unittest discover -s tests/python -v
npm --prefix web ci
npm --prefix web run build
npm --prefix web run test:e2e
```

The browser test requires Chromium (`cd web && npx playwright install chromium`) and runs an isolated server/database. The terminal spectator is available with `dotnet run --project src/RemoteArenaGame.ConsoleVisualizer`.

The engine project is [RemoteArenaGame.Core](./src/RemoteArenaGame.Core); the server is [RemoteArenaGame.Server](./src/RemoteArenaGame.Server); the SDKs are in [RemoteArenaGame.Client](./src/RemoteArenaGame.Client) and [remote_arena_game](./py-lib/remote_arena_game).

Teacher access codes are issued with `dotnet run --project src/RemoteArenaGame.Server -- admin issue-code "Student label"`. To run the containerized app locally, use `./run.sh` and open <http://localhost:3000>. For a disposable setup without Docker, use `./run-local.sh` and open <http://127.0.0.1:5173>. It resets `.arena-local/players.db` and prints fresh access codes for `test1` and `test2` on each launch. Configure HTTPS and persistent storage before sharing it outside a trusted development environment. See [getting started](./docs/getting-started.md), [server setup](./docs/server-setup.md), and [architecture decisions](./docs/architecture.md).

## Packages and documentation

Install the published SDKs with `dotnet add package RemoteArenaGame.Client` and `python -m pip install remote-arena-game`. The [documentation site](https://theonlydejf.github.io/remote-arena-game/) includes the generated C# API reference and Python guide.

Releases publish when a `vX.Y.Z` tag is pushed. Update all three package versions to match the tag. Configure NuGet and PyPI Trusted Publishing with GitHub OIDC, and enable GitHub Pages with **GitHub Actions** as the deployment source. See the [maintainer release guide](./docs/maintainers.md) for exact setup. Pull requests build and validate the documentation; pushes to `main` publish it.

Run `./build-release.sh` to build downloadable GitHub Release attachments locally. See the [maintainer guide](./docs/maintainers.md#build-github-release-attachments-locally) for prerequisites and output details.

