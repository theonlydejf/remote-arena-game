using RemoteArenaGame.Client;
using RemoteArenaGame.Core;

string serverUrl = ExampleSettings.Read("ARENA_SERVER_URL", "Server address", "http://localhost:3000");
string studentCode = ExampleSettings.Read("ARENA_STUDENT_CODE", "Student access code");
string roomCode = ExampleSettings.Read("ARENA_ROOM_CODE", "Room code");
string displayName = ExampleSettings.Read("ARENA_DISPLAY_NAME", "Display name", "C# learner");

using GameClient client = new GameClient(serverUrl, studentCode, displayName);
ClientRoomSession room = client.JoinRoom(roomCode);
room.SetReady();
Console.WriteLine("Ready; waiting for the game to start...");
room.WaitForGameStarted();

MapDefinition map = room.GetMap();
ClientRoomState state = room.GetState();
Console.WriteLine($"Map: {map.Width} x {map.Height}, {map.Obstacles.Count} walls.");
if (state.State is null)
{
    Console.WriteLine("No match snapshot is available.");
    return;
}

foreach (PlayerSnapshot player in state.State.Players)
    Console.WriteLine($"{player.DisplayName}: {player.Position}, alive: {player.IsAlive}");
