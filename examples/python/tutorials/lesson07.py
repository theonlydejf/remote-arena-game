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

turn = agent.rotate(Direction.RIGHT)
# NoChange means we're already facing right, so we can still fire.
if turn.success or turn.failure_reason == "NoChange":
    # Success means the shot fired. Your hits counter increases when a projectile hits a player.
    shot = agent.shoot()
    print("Shot fired to the right." if shot.success else f"Shot rejected: {shot.failure_reason}")
else:
    print(f"Could not turn: {turn.failure_reason}")
