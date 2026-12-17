from remote_arena_game import GameClient
from common import read_connection_settings

server_url, student_code, room_code, display_name = read_connection_settings()
client = GameClient(server_url, student_code, display_name)
room = client.join_room(room_code)
agent = room.get_agent()
print(f"Room code: {room.join_code}")
print(f"My student ID: {agent.id}")
print("Share the room code, not your personal student code.")
