using RemoteArenaGame.Client;

string serverUrl = ExampleSettings.Read("ARENA_SERVER_URL", "Server address", "http://localhost:3000");
string studentCode = ExampleSettings.Read("ARENA_STUDENT_CODE", "Student access code");
string roomCode = ExampleSettings.Read("ARENA_ROOM_CODE", "Room code");
string displayName = ExampleSettings.Read("ARENA_DISPLAY_NAME", "Display name", "C# learner");

using GameClient client = new GameClient(serverUrl, studentCode, displayName);
ClientRoomSession room = client.JoinRoom(roomCode);
room.SetReady();
Console.WriteLine("Ready; waiting for the game to start...");
ClientRoomState state = room.WaitForGameStarted();
AgentClient agent = room.GetAgent();
Console.WriteLine($"Room status: {state.Room.Status}; match status: {state.State?.Status}");
Console.WriteLine($"Student / agent ID: {agent.Id}");
