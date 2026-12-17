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

// Rotation changes which way the agent faces while it stays in the same cell.
ActionResult result = agent.Rotate(Direction.Right);
Console.WriteLine(result.Success ? "Now facing right." : $"Turn rejected: {result.FailureReason}");
