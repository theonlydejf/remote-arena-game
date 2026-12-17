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

path = [Direction.RIGHT, Direction.DOWN, Direction.LEFT, Direction.UP]
cooldown = room.get_settings().movement_cooldown
for direction in path:
    # Refresh the snapshot before each move so we stop when we can no longer act.
    state = room.get_state()
    if state.match_status != "Running" or not any(player.id == agent.id and player.is_alive for player in state.players):
        break
    result = agent.move(direction)
    print(f"Moved {direction.value}." if result.success else f"Stopped: {result.failure_reason}")
    if not result.success:
        break
    # Wait out the cooldown and keep the path easy to watch.
    time.sleep(max(cooldown, 0.35))
