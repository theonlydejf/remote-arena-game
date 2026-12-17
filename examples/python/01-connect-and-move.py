"""Learning objective: authenticate and submit one legal grid move."""

from remote_arena_game import Direction, GameClient
from tutorials.common import read_connection_settings

server_url, student_code, room_code, display_name = read_connection_settings("http://127.0.0.1:8080")

client = GameClient(server_url, student_code, display_name)
room = client.join_room(room_code)
agent = room.get_agent()

state = room.get_state()
print(f"Room {room.join_code}: tick {state.tick}, {len(state.players)} players")
# The server accepts the move only if the match is running and the destination is legal.
result = agent.move(Direction.UP)
print("Moved one cell." if result.success else f"Move rejected: {result.failure_reason}")
