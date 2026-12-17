import time
from remote_arena_game import Direction, GameClient
from common import read_connection_settings

server_url, student_code, room_code, display_name = read_connection_settings()
client = GameClient(server_url, student_code, display_name)
room = client.join_room(room_code)
agent = room.get_agent()
room.set_ready()
print("Ready; waiting for the game to start...")
# Wait for both the running match and your agent to appear in the snapshot.
while True:
    state = room.get_state()
    if state.is_running and state.match_status == "Running" and any(player.id == agent.id for player in state.players):
        break
    time.sleep(2)

directions = [Direction.RIGHT, Direction.DOWN, Direction.LEFT, Direction.UP]
delay = max(room.get_settings().movement_cooldown, 0.35)
for step in range(12):
    # Stop if the match ends or the agent is eliminated.
    state = room.get_state()
    if state.match_status != "Running" or not any(player.id == agent.id and player.is_alive for player in state.players):
        break
    # The remainder wraps the index back to the first direction.
    direction = directions[step % len(directions)]
    result = agent.move(direction)
    print(f"Moved {direction.value}." if result.success else f"{direction.value}: {result.failure_reason}")
    time.sleep(delay)
