"""Learning objective: authenticate and submit one legal grid move."""

from remote_arena_game import Direction, GameClient
from tutorials.common import read_setting

server_url = read_setting("ARENA_SERVER_URL", "Server address", "http://127.0.0.1:8080")
student_code = read_setting("ARENA_STUDENT_CODE", "Student access code")
room_code = read_setting("ARENA_ROOM_CODE", "Room code")
display_name = read_setting("ARENA_DISPLAY_NAME", "Display name", "Python learner")

client = GameClient(server_url, student_code, display_name)
room = client.join_room(room_code)
agent = room.get_agent()

state = room.get_state()
print(f"Room {room.join_code}: tick {state.tick}, {len(state.players)} players")
result = agent.move(Direction.UP)
print("Moved one cell." if result.success else f"Move rejected: {result.failure_reason}")
