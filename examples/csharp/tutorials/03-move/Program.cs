using RemoteArenaGame.Client;
using RemoteArenaGame.Core;

var (serverUrl, studentCode, roomCode, displayName) = ExampleSettings.ReadConnectionSettings();

using GameClient client = new GameClient(serverUrl, studentCode, displayName);
ClientRoomSession room = client.JoinRoom(roomCode);
// Mark yourself ready and wait for the match before acting.
room.SetReady();
Console.WriteLine("Ready; waiting for the game to start...");
room.WaitForGameStarted();
AgentClient agent = room.GetAgent();

// Request a one-cell move. The server checks walls, other players, and cooldowns.
ActionResult result = agent.Move(Direction.Right);
Console.WriteLine(result.Success ? "Moved right!" : $"Move rejected: {result.FailureReason}");
