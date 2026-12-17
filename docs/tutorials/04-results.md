# 4. Action results and cooldowns

**Goal:** Use room settings and action results to pace requests.

## Read the configured cooldown

# [C#](#tab/csharp)
```csharp
TimeSpan cooldown = room.GetSettings().MovementCooldown;
```

# [Python](#tab/python)
```python
cooldown = room.get_settings().movement_cooldown
```

***

The host configures separate movement, rotation and shooting cooldowns. C#
uses `TimeSpan`; Python uses seconds as `float`. C# `GetSettings()` fetches
a fresh room state. Python `get_settings()` reads the room details most
recently fetched by that room object; call `room.get_state()` first if you
need to refresh them.

## Wait after an accepted move

# [C#](#tab/csharp)
```csharp
ActionResult first = agent.Move(Direction.Right);
if (first.Success)
    Thread.Sleep(cooldown);
ActionResult second = agent.Move(Direction.Right);
```

# [Python](#tab/python)
```python
first = agent.move(Direction.RIGHT)
if first.success:
    time.sleep(cooldown)
second = agent.move(Direction.RIGHT)
```

***

A successful result confirms acceptance, **not** completion of the cooldown.
A rejected move does not start a new movement cooldown, although a previous
one may still be active. There is no exact remaining-cooldown API; the second
move can still fail, so inspect its result as the complete example does.
Blocking sleep pauses your program, not the server.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 04.
Observe both results; another player, an arena edge or a wall can block either
move. Next: [attempt a route](05-loops.md).

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/04-results/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson04.py)]

***
