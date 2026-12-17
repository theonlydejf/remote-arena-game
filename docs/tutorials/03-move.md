# 3. Move an agent

**Goal:** Request a one-cell move and inspect the server's response. The
example connects and waits as described in [lessons 1–2](02-start.md).

## Directions and coordinates

The arena is a grid. `(0, 0)` is the top-left cell; X increases to the right,
and Y increases downward. The SDK offers up, right, down and left. A move
changes position by one cell but does **not** change facing.

# [C#](#tab/csharp)
```csharp
ActionResult result = agent.Move(Direction.Right);
Console.WriteLine(result.Success ? "Moved right!" : $"Move rejected: {result.FailureReason}");
```

# [Python](#tab/python)
```python
result = agent.move(Direction.RIGHT)
print("Moved right!" if result.success else f"Move rejected: {result.failure_reason}")
```

***

The server validates each request. `Success` / `success` means the move was
accepted. Otherwise the result contains a reason such as `Obstructed`,
`Occupied`, `OutsideArena` or `Cooldown`. Network or HTTP errors are
exceptions, not action rejections. Accepted actions are not a guarantee that
the next action is ready: movement has a cooldown.

**Run:** Follow the [run instructions](index.md#run-a-lesson) for lesson 03.
Try another direction if a wall or edge blocks the spawn. Continue with
[action results and cooldowns](04-results.md).

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/03-move/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson03.py)]

***
