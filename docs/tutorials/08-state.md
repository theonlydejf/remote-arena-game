# 8. Inspect the arena and game state

**Goal:** Fetch the map and inspect a point-in-time player snapshot.

## Get the map

# [C#](#tab/csharp)
```csharp
MapDefinition map = room.GetMap();
Console.WriteLine($"{map.Width} x {map.Height}, {map.Obstacles.Count} walls");
```

# [Python](#tab/python)
```python
arena_map = room.get_map()
print(f"{arena_map.width} x {arena_map.height}, {len(arena_map.obstacles)} walls")
```

***

The map gives dimensions, obstacle cells and spawn points. Grid positions in
C# expose `X` and `Y`; Python positions are `(x, y)` tuples.

## Get a snapshot

# [C#](#tab/csharp)
```csharp
ClientRoomState state = room.GetState();
if (state.State is not null)
    foreach (PlayerSnapshot player in state.State.Players)
        Console.WriteLine($"{player.DisplayName}: {player.Position}, alive: {player.IsAlive}");
```

# [Python](#tab/python)
```python
state = room.get_state()
for player in state.players:
    print(f"{player.display_name}: {player.position}, alive: {player.is_alive}")
```

***

`GetState` / `get_state` makes a server request and returns a snapshot, not
a live object. Fetch again to see later changes. C# `state.State` is null
before the first match; Python exposes an empty `players` tuple then. Both
include eliminated players in a match snapshot. Match status and room status
usually agree, but can differ when result persistence is delayed or fails.
`room.IsRunning` / `room.is_running` makes a fresh request; checking a
previously returned state does not.

Use the player's ID to find your own agent, and check `IsAlive` / `is_alive`
before deciding what to do. State reads do not reset the inactivity timer.

**Run:** Use the [run instructions](index.md#run-a-lesson) for lesson 08.
Next: [react to a blocked path](09-decisions.md).

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/08-state/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson08.py)]

***
