# Teacher guide: run a classroom game

This guide is for the person administering the server. Students can follow
the [student tutorials](index.md). Practise the steps before class.

## 1. Start the server

Install Docker with Compose. On macOS, if you use Colima, select its Docker
context; `run.sh` starts Colima if necessary. From a repository checkout run:

```sh
./run.sh
```

Wait for the health check to succeed and open <http://localhost:3000>. The
stack serves the web app and API on port **3000**, with SQLite in the
`arena-data` Docker volume. Students do not need direct access to the database
or to the internal server port.

For the detailed deployment, TLS, reverse proxy and configuration options, see
[Server setup](../server-setup.md).

## 2. Connect the classroom network

Put students on a trusted network that can reach the server. Share
`http://<server-ip>:3000`, replacing `<server-ip>` with your machine's local
network IP. On a Mac using Wi-Fi, `ipconfig getifaddr en0` often shows it.
Allow inbound TCP port 3000 through the server's firewall if needed, and test
the address from a student device. `localhost` on a student's device refers to
that device, not your server.

The default HTTP setup does **not** encrypt student codes on the network. Use
a trusted classroom network, or set up HTTPS at a trusted reverse proxy as
described in the server guide. Room-code holders can view the room and match
state without signing in; avoid personal display names.

## 3. Issue private student codes

With the stack running, issue a separate code for each student:

```sh
docker compose exec arena-server dotnet RemoteArenaGame.Server.dll admin issue-code "Student label"
```

The access code is shown **once**. Send it privately to that student; do not
post command output, screenshots, or database files publicly. Codes are bearer
credentials. The [server guide](../server-setup.md#instructor-code-management)
also explains replacing and revoking a code. For Docker, use the same
`docker compose exec arena-server dotnet RemoteArenaGame.Server.dll admin`
prefix with `replace-code <student-id>` or `revoke-code <student-id>`.

## 4. Create and configure a room

For individual exercises, have each student sign in and open [My practice](../practice.md).
The server gives them a personal room code for all five levels. Students can
share a read-only watch link with you and keep their saved times private.
Use persistent server storage to keep rooms and progress between classes.
The disposable `run-local.sh` launcher resets its database each time it starts.

Sign in using your own access code. Enter a room name and click **Create
room**. Uncheck **Join as a player** first if you want to host without
occupying a player slot. Share the short room code with your class.

![Room creation and join controls highlighted.](../images/tutorial-room-choices.png)

In **Room settings**, choose the game mode and player limit, review the match
duration, movement/rotation/shooting cooldowns and idle timeout, then click
**Save settings**. For one student practising alone, choose **Solo practice**:
the limit becomes one, inactivity is ignored, and the result is excluded from
the leaderboard. Normal matches need at least two players. Team games also
need valid assignments for at least two teams. Maps need enough spawn points
for the configured capacity.

By default, each living agent blocks its tile. To let teammates and opponents
move onto the same tile, check **Allow agents to share tiles** in **Room
settings** and click **Save settings**. Agents still spawn on separate tiles,
and walls still block movement. You can change this rule between matches.

![The room code, readiness control and room settings highlighted.](../images/tutorial-ready.png)

The highlighted settings panel (3) is visible to the host in the lobby.

## 5. Start and observe

Students sign in with their own codes, enter the shared room code, and join.
Each player confirms readiness; when everyone is ready and the minimum player
count is met, the three-second countdown begins. A player becoming unready
or a new lobby member cancels it. The C# and Python tutorial programs set
their own player's readiness; the web button is an alternative.

Watch the roster, arena and match status. To end a running match early, the
room host can click **Stop match** below the player list. The match ends with
no winner, and students can ready up for another round.
The sample programs wait for a running match; Ctrl+C stops
the program. A player eliminated in a normal match does not automatically
respawn during that match.

## 6. Logs, stopping and backups

From the checkout, inspect logs with:

```sh
docker compose logs -f
```

Press Ctrl+C to stop following logs; this does not stop the server. Stop the
stack without deleting the database volume:

```sh
docker compose down
```

Back up SQLite only while the server is stopped, or use SQLite's online
backup facilities. Store backups privately and test restoration before relying
on them. Do not use `docker compose down -v` unless you deliberately intend to
delete the data and have verified your backup.

**Troubleshooting:** If students cannot connect, check the server health,
local IP, firewall and network isolation. If a match will not start, check
player count, readiness, map spawns and team assignments. If an SDK action is
rejected, examine its failure reason and cooldown.
