# Practice against a bot

Sign in with your student access code and open **My practice**. Pick any level.
The board shows where both agents will start, their coordinates and which way
they face. Your agent starts at `(1, 5)`, facing up. The top left corner is
`(0, 0)`. X increases to the right and Y increases down the board.

## Connect your program

Keep the browser open beside your editor. Use the same student access code in
your program and enter the six-character **Personal room code** as the room
code. You can keep using this room code when you switch levels, retry or
return another day. Each student gets their own room.

The [tutorial examples](tutorials/index.md) work with this code. If you have
already created a [GameClient](getting-started.md), try starting an attempt
and reading the board.

# [C#](#tab/csharp)

```csharp
var room = client.JoinRoom(roomCode);
room.StartMatch();
var state = room.WaitForGameStarted();
foreach (var player in state.State!.Players)
    Console.WriteLine($"{player.DisplayName} {player.Position} {player.Facing}");
var agent = room.GetAgent();
```

# [Python](#tab/python)

```python
import time

room = client.join_room(room_code)
room.start_match()
state = room.get_state()
while not state.is_running:
    time.sleep(0.25)
    state = room.get_state()
for player in state.players:
    print(player.display_name, player.position, player.facing)
agent = room.get_agent()
```

***

## Choose a challenge

| Level | What the bot does | What to practice |
| --- | --- | --- |
| 1 · Fixed target | Stays at `(7, 2)` | Move into line, turn and shoot. A shot from your starting tile cannot hit it. |
| 2 · Random target | Stays on a different tile each attempt | Find the target in the snapshot and calculate your route. |
| 3 · Moving patrol | Moves along column 7 between rows 1 and 8 every half second | Predict where it will be when your shot arrives. |
| 4 · Rotating turret | Stays at `(7, 5)` and shoots up, right, down and left in order | Time your movement between shots. |
| 5 · Shooting patrol | Patrols as in level 3 and fires to the left | Dodge incoming shots while intercepting a moving target. |

Both shooters wait three seconds after the attempt starts before firing,
then shoot once per second. Every level has an open 10×10 board with the
usual movement, rotation and shooting cooldowns. Agents block their tiles.
Standing still is allowed for the whole attempt.

## Control and watch an attempt

| Browser | C# | Python |
| --- | --- | --- |
| Start practice | `room.StartMatch()` | `room.start_match()` |
| Stop or cancel countdown | `room.StopMatch()` | `room.stop_match()` |
| Retry | `room.RetryPractice()` | `room.retry_practice()` |

Start and retry both give you a three-second countdown. Wait until the game
is running before sending actions. The usual `SetReady()` and `set_ready()`
also start an attempt. If you start from the browser, your program can join
the same attempt while it is running. Stop or finish before switching levels.

The first hit wins. After three minutes without a hit, the attempt times out.
The final board stays visible until you retry or change levels. Your level
list shows a checkmark and your fastest winning time for each completed level.
Practice results stay out of the classroom leaderboard.

Use **Copy watch link** to let someone follow your board without signing in.
The link follows this room across attempts and level changes. Anyone with
the link can see your display name and live board, including the latest
result. Only you can control the attempt or see your saved progress. Keep
your student access code private.
