# 5. Follow a route

**Goal:** Attempt a square while checking match state and action results.

## Plan a sequence of moves

# [C#](#tab/csharp)
```csharp
Direction[] path = [Direction.Right, Direction.Down, Direction.Left, Direction.Up];
```

# [Python](#tab/python)
```python
path = [Direction.RIGHT, Direction.DOWN, Direction.LEFT, Direction.UP]
```

***

If all four actions succeed, the agent returns to its starting cell. The
example does not inspect the map in advance: a wall, edge or another agent
may prevent the square from being completed.

## Check state and stop on rejection

# [C#](#tab/csharp)
```csharp
ClientRoomState state = room.GetState();
if (state.State?.Status != MatchStatus.Running ||
    !state.State.Players.Any(player => player.Id == agent.Id && player.IsAlive))
    break;
ActionResult result = agent.Move(direction);
```

# [Python](#tab/python)
```python
state = room.get_state()
if state.match_status != "Running" or not any(
    player.id == agent.id and player.is_alive for player in state.players
):
    break
result = agent.move(direction)
```

***

The full example checks a new snapshot before each move, stops on rejection
and waits at least the movement cooldown and 350 ms after successful moves.
Reads and rejected actions do not reset inactivity in a normal match.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 05.
Expect `Moved` lines or a rejection explaining why the route stopped.

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/05-loops/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson05.py)]

***
