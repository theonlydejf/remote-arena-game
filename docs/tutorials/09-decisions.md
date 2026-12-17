# 9. React to a rejected action

**Goal:** Distinguish an obstructed path from other failures.

## Choose an alternative

# [C#](#tab/csharp)
```csharp
ActionResult first = agent.Move(Direction.Right);
if (first.FailureReason is ActionFailureReason.Obstructed or
    ActionFailureReason.Occupied or ActionFailureReason.OutsideArena)
{
    ActionResult alternative = agent.Move(Direction.Down);
}
```

# [Python](#tab/python)
```python
first = agent.move(Direction.RIGHT)
if first.failure_reason in ("Obstructed", "Occupied", "OutsideArena"):
    alternative = agent.move(Direction.DOWN)
```

***

Only these reasons indicate that the attempted cell is unavailable: a wall,
another player or the arena boundary. A cooldown, eliminated agent or ended
match requires different handling. The unsuccessful first move does not
start a new movement cooldown, but another event may still cause the
alternative to fail. The complete example prints both outcomes where needed.

Alternatively, inspect the map and a fresh snapshot to plan before sending a
move. The server remains authoritative because other players can move between
your read and action.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 09.
Try adding another direction if down is also blocked.

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/09-decisions/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson09.py)]

***
