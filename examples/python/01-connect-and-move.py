"""Learning objective: authenticate and submit one legal grid move."""

import os

from remote_arena_game import Direction, GameClient

server_url = os.environ.get("ARENA_SERVER_URL", "http://127.0.0.1:8080")
student_code = os.environ["ARENA_STUDENT_CODE"]
room_code = os.environ["ARENA_ROOM_CODE"]
display_name = os.environ.get("ARENA_DISPLAY_NAME", "Python learner")

client = GameClient(server_url, student_code, display_name)
room = client.join_room(room_code)
agent = room.get_agent()

state = room.get_state()
print(f"Room {room.join_code}: tick {state.tick}, {len(state.players)} players")
result = agent.move(Direction.UP)
print("Moved one cell." if result.success else f"Move rejected: {result.failure_reason}")
