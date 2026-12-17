using RemoteArenaGame.Client;
using RemoteArenaGame.Core;

var (serverUrl, studentCode, roomCode, displayName) = ExampleSettings.ReadConnectionSettings();

using GameClient client = new GameClient(serverUrl, studentCode, displayName);
ClientRoomSession room = client.JoinRoom(roomCode);
// Mark yourself ready and wait for the match before acting.
room.SetReady();
Console.WriteLine("Ready; waiting for the game to start...");
room.WaitForGameStarted();

MapDefinition map = room.GetMap();
// GetState gives us a snapshot. Call it again to see later changes.
ClientRoomState state = room.GetState();
Console.WriteLine($"Map: {map.Width} x {map.Height}, {map.Obstacles.Count} walls.");
if (state.State is null)
{
    Console.WriteLine("No match snapshot is available.");
    return;
}

foreach (PlayerSnapshot player in state.State.Players)
    Console.WriteLine($"{player.DisplayName}: {player.Position}, alive: {player.IsAlive}");
