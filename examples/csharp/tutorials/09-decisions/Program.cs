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

ActionResult first = agent.Move(Direction.Right);
if (first.Success)
{
    Console.WriteLine("Moved right.");
    return;
}

Console.WriteLine($"Could not move right: {first.FailureReason}");
// Try a different cell only if the first rejection was about the destination.
if (first.FailureReason is ActionFailureReason.Obstructed or
    ActionFailureReason.Occupied or ActionFailureReason.OutsideArena)
{
    ActionResult alternative = agent.Move(Direction.Down);
    Console.WriteLine(alternative.Success ? "Moved down instead." : $"Down also failed: {alternative.FailureReason}");
}
