# Student SDK tutorials

These lessons show how to connect to Remote Arena, join a room, control your
agent and use game state to make decisions. Each page explains the SDK calls
and ends with a complete runnable example. Select C# or Python using the tabs.

## What you need

Ask your teacher for the server address and your **private student access
code**. You will also need a room code: either ask the host for it or create
a room and find it on the room page. [Lesson 1](01-join.md#find-or-create-a-room)
shows both options and explains the difference between the two codes.

The server must be running. For individual practice, the room host can choose
**Solo practice** in the room settings. Regular matches require at least two
players. See the [teacher guide](teacher.md) for server setup.

![Sign-in screen with student code, display name and Continue highlighted.](../images/tutorial-sign-in.png)

The numbered fields are the private student code (1), your display name (2)
and **Continue** (3). The code shown in the empty field is a placeholder.

## Install and get the examples

Clone this repository and run the commands below from its root:

```sh
git clone https://github.com/theonlydejf/remote-arena-game.git
cd remote-arena-game
```

# [C#](#tab/csharp)

Install the .NET 10 SDK. Each lesson has a `.csproj` under
`examples/csharp/tutorials/` that references the SDK in this checkout.
Each `Program.cs` calls `ExampleSettings.ReadConnectionSettings()` to
get the server address, student code, room code, and display name. The SDK
connection and game code are visible in each lesson's `Program.cs`.

The project references require the source checkout. If using the examples ZIP
without source, replace the `ProjectReference` in the lesson's `.csproj`
with references to compatible SDK DLLs or NuGet packages.

# [Python](#tab/python)

Install Python 3.10 or later, create a virtual environment and install the
SDK from this checkout:

```sh
python3 -m venv .venv
```

Activate it with `source .venv/bin/activate` on macOS/Linux, or
`.venv\Scripts\Activate.ps1` in Windows PowerShell, then run:

```sh
python -m pip install -e .
```

On Windows, use `python` instead of `python3` if needed. The tutorials use
the current checkout, including its readiness method. The shared `common.py`
only reads connection settings; each lesson shows the SDK calls.

***

## Connection settings

When a setting is missing, the examples prompt for it. Press Enter to accept
the displayed server address or display-name default. Student and room codes
are required. The server address defaults to `http://localhost:3000`, which
works only when the server is on your own computer.

You can instead set `ARENA_SERVER_URL`, `ARENA_STUDENT_CODE`,
`ARENA_ROOM_CODE` and `ARENA_DISPLAY_NAME` in your environment. Nonempty
values are used without prompting. Do not share your access code: it is
visible as you type, and shell commands can be recorded in history.

## Run a lesson

# [C#](#tab/csharp)

For lesson 1:

```sh
dotnet run --project examples/csharp/tutorials/01-join
```

Change `01-join` to the project folder for another lesson:
`02-start`, `03-move`, `04-results`, `05-loops`, `06-rotate`, `07-shoot`,
`08-state`, `09-decisions` or `10-bot`.

# [Python](#tab/python)

For lesson 1:

```sh
python examples/python/tutorials/lesson01.py
```

Change `01` to `02` through `10` for the other lessons.

***

Lesson 1 joins the room without starting a game. Lessons 2–10 mark the
player ready and wait for a running match; no readiness click is required.
Other players still need to join and be ready. Waiting has no overall timeout;
press Ctrl+C to stop the program. After a match ends, players must ready up
again for a new round.

[Start lesson 1: Connect and join](01-join.md)
