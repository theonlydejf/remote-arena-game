import time

from remote_arena_game import GameClient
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

arena_map = room.get_map()
# get_state gives us a snapshot. Call it again to see later changes.
state = room.get_state()
print(f"Map: {arena_map.width} x {arena_map.height}, {len(arena_map.obstacles)} walls.")
for player in state.players:
    print(f"{player.display_name}: {player.position}, alive: {player.is_alive}")
