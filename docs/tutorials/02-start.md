# 2. Ready up and wait for the match

**Goal:** Mark your player ready and wait until your agent is in a running
match. [Lesson 1](01-join.md) explains the client and room.

## Confirm readiness from code

# [C#](#tab/csharp)
```csharp
room.SetReady();
```

# [Python](#tab/python)
```python
room.set_ready()
```

***

This marks the authenticated **player**, not the entire room, as ready. It
works for the host and other members; each player must confirm separately.
Pass `false` / `False` to cancel readiness before the game starts. The web
UI offers the same controls, but the tutorial programs do not require a click.
Reconfirm readiness for a new round.

![Room code, readiness button and host settings highlighted.](../images/tutorial-ready.png)

When all members are ready and the minimum player count is met, the server
starts a three-second countdown. Unreadying or a new lobby member cancels it.
Solo practice requires one player; ordinary matches require at least two.
Team rooms also need valid team assignments.

## Wait for an agent

# [C#](#tab/csharp)
```csharp
ClientRoomState state = room.WaitForGameStarted();
AgentClient agent = room.GetAgent();
```

# [Python](#tab/python)
```python
agent = room.get_agent()
while True:
    state = room.get_state()
    if state.is_running and state.match_status == "Running" and any(
        player.id == agent.id for player in state.players
    ):
        break
    time.sleep(2)
```

***

The C# wait helper and Python polling example fetch a fresh snapshot every two
seconds until the room and match are running and your student ID appears in
the match. Neither sets readiness itself. Neither has an overall timeout: use
Ctrl+C to stop a console example. In C#, the helper also accepts a
cancellation token. If you join an already-running match, the wait ends when
your agent appears.

An agent in the snapshot may already have been eliminated. Before acting
later in a match, check its alive state as shown in [lesson 8](08-state.md).
The returned snapshot does not update automatically.

**Run:** Follow the [run instructions](index.md#run-a-lesson) for lesson 02.
The example prints room and match status once the wait completes. If it
keeps waiting, check player count, readiness and team assignments.

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/02-start/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson02.py)]

***
