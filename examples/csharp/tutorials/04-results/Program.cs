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

TimeSpan cooldown = room.GetSettings().MovementCooldown;
Console.WriteLine($"Movement cooldown: {cooldown}");
// MoveBlocking waits out the cooldown after an accepted move.
ActionResult first = agent.MoveBlocking(Direction.Right);
Console.WriteLine(first.Success ? "First move worked." : $"First move: {first.FailureReason}");

// Only continue the planned sequence if the first move worked.
if (first.Success)
{
    ActionResult second = agent.MoveBlocking(Direction.Right);
    Console.WriteLine(second.Success ? "Second move worked." : $"Second move: {second.FailureReason}");
}
