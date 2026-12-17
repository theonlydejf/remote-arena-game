# Server setup

The server allows 60 student authentication attempts per minute per source IP, 600 API requests per minute per authenticated student, and 120 anonymous API requests per minute per source IP. Behind a reverse proxy, anonymous and authentication limits may be shared by the classroom.

## Local development

```sh
dotnet build RemoteArenaGame.slnx
dotnet test RemoteArenaGame.slnx
PYTHONPATH=py-lib python3 -m unittest discover -s tests/python -v
dotnet run --project src/RemoteArenaGame.Server
```

The API listens on loopback port `8080`. It applies EF Core migrations at startup and writes SQLite data to `remote-arena.db` in the current working directory. Change the database path with `ARENA_CONNECTION_STRING`, for example `Data Source=/srv/arena/remote-arena.db`.

## Environment

| Variable | Default | Description |
| --- | --- | --- |
| `ASPNETCORE_URLS` | `http://127.0.0.1:8080` | Kestrel bind address; use a reverse proxy for public HTTPS. |
| `ARENA_CONNECTION_STRING` | `Data Source=remote-arena.db` | SQLite connection string. |
| `ARENA_ALLOWED_ORIGINS` | `http://localhost:5173` | Comma-separated exact browser origins allowed by CORS. |

Use persistent storage and back up the SQLite database while the server is stopped or using SQLite's online backup facilities. Credentials are only shown once by the admin CLI; the database contains hashes. Do not copy database files or command output into public logs.

## Instructor code management

Administrative code issuance and revocation run from the host operating-system account with write access to the database:

```sh
dotnet run --project src/RemoteArenaGame.Server -- admin issue-code "Student label"
dotnet run --project src/RemoteArenaGame.Server -- admin replace-code <student-id>
dotnet run --project src/RemoteArenaGame.Server -- admin revoke-code <student-id>
```

Store one-time codes in a private classroom channel and remove exported command output after distribution. The server has no public code-issuance endpoint.

## Maps

Map JSON has integer width/height, obstacle cell objects, and unique spawn-point cell objects:

```json
{
  "width": 10,
  "height": 10,
  "obstacles": [{ "x": 4, "y": 4 }],
  "spawnPoints": [
    { "x": 1, "y": 1 },
    { "x": 8, "y": 8 }
  ]
}
```

Room map definitions are validated for dimensions, in-bounds unique spawns, and no obstacle/spawn overlap. The spawn-point count must meet the configured room capacity. The built-in map has 16 spawn cells.

## Running remotely

Bind Kestrel only to a private interface where possible. Terminate TLS at a trusted reverse proxy, forward WebSocket upgrades for `/hubs/arena`, configure `ARENA_ALLOWED_ORIGINS` to the exact web app origin, apply host firewall rules, and use a supported certificate. Never expose the SQLite file or admin CLI over HTTP. Student access codes are bearer credentials: distribute privately and revoke compromised codes.

Spectator room-code lookup, map reads, room-state reads, and SignalR snapshots are intentionally read-only and public. Anyone with a room code can resolve the room and view its display names and live match state; avoid using personal names and share room codes only with the intended audience.

## Docker Compose

The Compose setup serves the web app on port `3000`, proxies API and SignalR requests to the server, and stores the SQLite database in the persistent `arena-data` volume. The script starts Colima if it is the selected Docker context and is not running, then builds and starts the services:

```sh
./run.sh
docker compose exec arena-server dotnet RemoteArenaGame.Server.dll admin issue-code "Student label"
```

Open <http://localhost:3000> and distribute the generated one-time code privately. On a trusted local network, other devices can use `http://<server-ip>:3000`; on a Mac using Wi-Fi, `ipconfig getifaddr en0` usually prints the IP address. Stop the stack with `docker compose down`; the named database volume is retained. To remove the database as well, explicitly remove the `arena-data` volume only after making any required backup.

The production web image uses same-origin API requests through its Nginx reverse proxy. For a separately hosted frontend, set `VITE_ARENA_API_URL` at build time and add its exact origin to `ARENA_ALLOWED_ORIGINS`. The Compose configuration is intended as a deployment starting point: terminate HTTPS at a trusted reverse proxy and use managed persistent backups for any shared classroom deployment.

## Terminal spectator

Run the console visualizer with a server URL and the room's shared join code:

```sh
dotnet run --project src/RemoteArenaGame.ConsoleVisualizer -- http://localhost:8080 ABC123
```

Omit either argument to be prompted. The visualizer uses read-only public room snapshots and exits after displaying a completed match; press Ctrl+C to stop during a live match. It does not need a student access code.
