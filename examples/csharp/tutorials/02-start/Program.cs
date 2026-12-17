using RemoteArenaGame.Client;

var (serverUrl, studentCode, roomCode, displayName) = ExampleSettings.ReadConnectionSettings();

using GameClient client = new GameClient(serverUrl, studentCode, displayName);
ClientRoomSession room = client.JoinRoom(roomCode);
// Mark yourself ready, then wait for the match before sending actions.
room.SetReady();
Console.WriteLine("Ready; waiting for the game to start...");
ClientRoomState state = room.WaitForGameStarted();
AgentClient agent = room.GetAgent();
Console.WriteLine($"Room status: {state.Room.Status}; match status: {state.State?.Status}");
Console.WriteLine($"Student / agent ID: {agent.Id}");
