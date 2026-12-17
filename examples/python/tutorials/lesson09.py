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

first = agent.move(Direction.RIGHT)
if first.success:
    print("Moved right.")
else:
    print(f"Could not move right: {first.failure_reason}")
    # Try a different cell only if the first rejection was about the destination.
    if first.failure_reason in ("Obstructed", "Occupied", "OutsideArena"):
        alternative = agent.move(Direction.DOWN)
        print("Moved down instead." if alternative.success else f"Down also failed: {alternative.failure_reason}")
