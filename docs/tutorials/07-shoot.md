# 7. Shoot

**Goal:** Turn toward a direction and request a shot.

## Ensure the desired facing

# [C#](#tab/csharp)
```csharp
ActionResult turn = agent.Rotate(Direction.Right);
if (!turn.Success && turn.FailureReason != ActionFailureReason.NoChange)
{
    Console.WriteLine($"Could not turn: {turn.FailureReason}");
    return;
}
ActionResult shot = agent.Shoot();
```

# [Python](#tab/python)
```python
turn = agent.rotate(Direction.RIGHT)
if turn.success or turn.failure_reason == "NoChange":
    shot = agent.shoot()
```

***

`NoChange` means the agent was already facing right, so shooting is safe.
For another rotation rejection the complete example does not fire in an
unexpected direction. Shooting has a separate cooldown from rotating.

`Shoot` / `shoot` has no direction argument: it fires in the current facing.
An accepted shot creates a projectile; it does not promise a hit. Check the
shot's result for a cooldown, an eliminated agent or a finished match.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 07 and
watch the arena. Next: [inspect the map and players](08-state.md).

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/07-shoot/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson07.py)]

***
