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

cooldown = room.get_settings().movement_cooldown
print(f"Movement cooldown: {cooldown} seconds")
# move_blocking waits out the cooldown after an accepted move.
first = agent.move_blocking(Direction.RIGHT)
print("First move worked." if first.success else f"First move: {first.failure_reason}")
# Only continue the planned sequence if the first move worked.
if first.success:
    second = agent.move_blocking(Direction.RIGHT)
    print("Second move worked." if second.success else f"Second move: {second.failure_reason}")
