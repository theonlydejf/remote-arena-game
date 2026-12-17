# 6. Rotate an agent

**Goal:** Set facing independently of movement.

## Change facing

# [C#](#tab/csharp)
```csharp
ActionResult result = agent.Rotate(Direction.Right);
```

# [Python](#tab/python)
```python
result = agent.rotate(Direction.RIGHT)
```

***

Rotation specifies an **absolute** direction, not a relative turn. It changes
facing without changing position; projectiles travel in that facing direction.
Movement does not automatically rotate the agent.

An already-matching facing returns `NoChange`; no real turn occurs. A turn
can also be rejected for `Cooldown` or because the match ended. Rotation has
its own cooldown, available as `RotationCooldown` / `rotation_cooldown`.
Inspect the result instead of assuming facing changed.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 06.
Try changing the target direction, then continue to [shooting](07-shoot.md).

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/06-rotate/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson06.py)]

***
