import time

from remote_arena_game import GameClient
from common import read_connection_settings

server_url, student_code, room_code, display_name = read_connection_settings()
client = GameClient(server_url, student_code, display_name)
room = client.join_room(room_code)
agent = room.get_agent()
# Mark yourself ready, then poll until the match is running and your agent appears.
room.set_ready()
print("Ready; waiting for the game to start...")
while True:
    state = room.get_state()
    if state.is_running and state.match_status == "Running" and any(player.id == agent.id for player in state.players):
        break
    time.sleep(2)
print(f"Room status: {state.status}")
print(f"Match status: {state.match_status}")
print(f"Tick: {state.tick}")
print(f"My agent ID: {agent.id}")
