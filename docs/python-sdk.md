# Python SDK

Install the SDK from PyPI:

```sh
python -m pip install remote-arena-game
```

It supports Python 3.10 and later and uses only the Python standard library.

## Join a room and control your agent

For [personal practice](practice.md), select a level in the browser and use
your personal room code with `client.join_room`. Check `room.practice_level`
after a state refresh. Use `room.start_match()`, `room.stop_match()` and
`room.retry_practice()` to control attempts. The async client supports the
same three methods with `await`.

```python
import time
from remote_arena_game import Direction, GameClient

client = GameClient(
    "https://arena.example",
    student_code="RAG-7K4M-P9Q2",
    display_name="Ada",
)

room = client.join_room("ABCD12")
agent = room.get_agent()
room.set_ready()
while True:
    state = room.get_state()
    if state.is_running and state.match_status == "Running" and any(player.id == agent.id for player in state.players):
        break
    time.sleep(2)
print(f"Tick {state.tick}; {len(state.players)} players")

result = agent.move(Direction.UP)
if not result.success:
    print(f"Move rejected: {result.failure_reason}")
```

The host can create a room with `client.create_room("Friday Arena")`; share its `room.join_code` with students. Each player can call `room.set_ready()` (or use the web UI). The host's `room.start_match()` also marks the host ready. Once everyone is ready and enough players have joined, a three-second countdown starts. The example polls until both room and match are running and your agent appears; it has no overall timeout. Players joining an already-running match enter immediately when capacity and a spawn are available. Check the agent's alive state before acting.

For cooldown-aware actions, use `move_blocking`, `rotate_blocking`, and
`shoot_blocking`. An accepted action waits for its own cooldown in simulation
time; a rejection returns without retrying. Do not send concurrent actions of
the same kind for the same student. Match changes or elimination during the
wait raise `RuntimeError`, and network errors can occur after acceptance. See
the [cooldown tutorial](tutorials/04-results.md) for details.

## Async client

The async API has the same HTTP behavior and runs standard-library requests outside the event loop:

```python
import asyncio

from remote_arena_game import AsyncGameClient, Direction


async def main():
    client = AsyncGameClient(
        "https://arena.example",
        student_code="RAG-7K4M-P9Q2",
        display_name="Ada",
    )
    room = await client.join_room("ABCD12")
    agent = room.get_agent()
    await asyncio.to_thread(room.set_ready)
    while True:
        state = await room.get_state()
        if state.is_running and state.match_status == "Running" and any(player.id == agent.id for player in state.players):
            break
        await asyncio.sleep(2)
    result = await agent.move(Direction.UP)
    print(state.tick, result.success)


asyncio.run(main())
```

`set_ready` is synchronous on `AsyncRoom`; `asyncio.to_thread` keeps its
network request off the event loop.

For cooldown-aware asynchronous actions, use `await agent.move_blocking_async(...)`,
`rotate_blocking_async(...)`, or `shoot_blocking_async()`. Cancelling the await
does not stop the worker thread or guarantee that the action was not sent.
The inherited methods without `_async` block the event loop.

## Error behavior

Ordinary game-rule rejections, such as a blocked move or a cooldown, are returned as `ActionResult` values. Network and malformed-response errors are raised as `GameTransportError`; structured HTTP errors use `ClientError`.

See the generated [`GameClient` API reference](xref:RemoteArenaGame.Client.GameClient) and the runnable [Python example on GitHub](https://github.com/theonlydejf/remote-arena-game/blob/main/examples/python/01-connect-and-move.py).
