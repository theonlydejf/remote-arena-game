using RemoteArenaGame.Client;

// Use environment variables where available and prompt for the rest.
var (serverUrl, studentCode, roomCode, displayName) = ExampleSettings.ReadConnectionSettings();

// The student code identifies you, and the room code selects the arena.
using GameClient client = new GameClient(serverUrl, studentCode, displayName);
ClientRoomSession room = client.JoinRoom(roomCode);
AgentClient agent = room.GetAgent();

Console.WriteLine($"Room: {room.Name} ({room.JoinCode})");
Console.WriteLine($"Student / agent ID: {agent.Id}");
