# 4. Action results and cooldowns

**Goal:** Use action results and cooldown-aware methods to pace requests.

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

## Move and wait for the cooldown

# [C#](#tab/csharp)
```csharp
ActionResult first = agent.MoveBlocking(Direction.Right);
if (first.Success)
{
    ActionResult second = agent.MoveBlocking(Direction.Right);
    Console.WriteLine(second.Success ? "Moved again." : $"Second move: {second.FailureReason}");
}
else
    Console.WriteLine($"First move: {first.FailureReason}");
```

# [Python](#tab/python)
```python
first = agent.move_blocking(Direction.RIGHT)
if first.success:
    second = agent.move_blocking(Direction.RIGHT)
    print("Moved again." if second.success else f"Second move: {second.failure_reason}")
else:
    print(f"First move: {first.failure_reason}")
```

***

`MoveBlocking` sends one move. If accepted, it waits until the server's
simulation has advanced by at least the movement cooldown before returning.
The next move is then no longer on cooldown, provided no other code has moved
the same student concurrently. The method polls the server, so it may wait
slightly longer; if the simulation stops advancing, it can wait indefinitely.

If the server rejects the move, the method returns that `ActionResult` without
waiting or retrying. In particular, a `Cooldown` rejection can mean an earlier
move is still cooling down. The next move can also be rejected for other
reasons, such as a wall, an occupied cell, elimination, or the match ending.
Always inspect the result.

The regular `Move` / `move` returns after the server responds and does not
wait for the cooldown. Sleeping for the configured duration yourself uses
wall-clock time; the simulation can advance more slowly, so that alone does
not guarantee the cooldown has elapsed.

## Rotate and shoot

Each action has a separate cooldown. These methods behave the same way as
blocking movement, but wait for the rotation or shooting cooldown instead:

# [C#](#tab/csharp)
```csharp
ActionResult rotation = agent.RotateBlocking(Direction.Up);
ActionResult shot = agent.ShootBlocking();
```

# [Python](#tab/python)
```python
rotation = agent.rotate_blocking(Direction.UP)
shot = agent.shoot_blocking()
```

***

Inspect both results before relying on the actions. For example, rotating
toward the current direction is rejected as `NoChange`. Avoid concurrent
actions of the **same kind** for the same student, including from another
client: an accepted concurrent action can reset that cooldown.

If the match changes or ends, or the agent is eliminated while waiting, the
method raises `InvalidOperationException` in C# or `RuntimeError` in Python.
Network errors can also occur during the wait. In these cases the action may
already have been accepted; do not assume it is safe to repeat it.

## Wait asynchronously

Use the asynchronous variants when your program must do other work during the
wait. These examples assume an existing asynchronous room and agent:

# [C#](#tab/csharp)
```csharp
ActionResult result = await agent.MoveBlockingAsync(Direction.Right, pollingIntervalMs: 100, cancellationToken: cancellationToken);
// RotateBlockingAsync and ShootBlockingAsync also accept a cancellation token.
```

# [Python](#tab/python)
```python
result = await agent.move_blocking_async(Direction.RIGHT)
# Also available: rotate_blocking_async and shoot_blocking_async.
```

***

C# blocking methods poll every 250 milliseconds by default. The optional
`pollingIntervalMs` argument lets you choose a positive interval for both
synchronous and asynchronous blocking methods. Shorter intervals can detect
readiness sooner but send more requests; they do not change the cooldown.
C# cancellation stops the request or wait, but the action might already have
been accepted. Python's async methods use a worker thread: cancelling the
await does **not** stop that thread or guarantee that the action was not sent.
Use the `_async` methods with `AsyncAgent`; its inherited synchronous blocking
methods would block the event loop.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 04.
Observe both results; another player, an arena edge or a wall can block either
move. Next: [attempt a route](05-loops.md).

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/04-results/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson04.py)]

***
