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

# Rotation changes which way the agent faces while it stays in the same cell.
result = agent.rotate(Direction.RIGHT)
print("Now facing right." if result.success else f"Turn rejected: {result.failure_reason}")
print("Turning changes facing, not position.")
