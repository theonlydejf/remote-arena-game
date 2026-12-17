# 10. Combine the SDK operations

**Goal:** Build a bounded bot that reads state, moves and respects cooldowns.

## Pace the bot

# [C#](#tab/csharp)
```csharp
TimeSpan delay = room.GetSettings().MovementCooldown;
if (delay < TimeSpan.FromMilliseconds(350))
    delay = TimeSpan.FromMilliseconds(350);
```

# [Python](#tab/python)
```python
delay = max(room.get_settings().movement_cooldown, 0.35)
```

***

The example attempts up to twelve moves, cycling through four directions.
Before each one it fetches fresh state and stops if the match is no longer
running or this agent is not alive. It prints each action result and waits
between attempts, including rejections, rather than polling tightly.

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

This is not a pathfinder: obstacles can reject moves. Build on
[lesson 9](09-decisions.md) to choose an alternate route, then consider
facing, shooting and their separate cooldowns. In normal matches an idle
agent can be eliminated; only accepted movement, an actual rotation or a
shot resets inactivity.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 10.
Expect at most twelve action messages; the game ending can stop it earlier.

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/10-bot/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson10.py)]

***
