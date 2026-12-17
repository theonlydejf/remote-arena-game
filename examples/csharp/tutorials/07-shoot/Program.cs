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

ActionResult turn = agent.Rotate(Direction.Right);
// NoChange means we're already facing right, so we can still fire.
if (!turn.Success && turn.FailureReason != ActionFailureReason.NoChange)
{
    Console.WriteLine($"Could not turn: {turn.FailureReason}");
    return;
}

// Success means the shot fired. Your Hits counter increases when a projectile hits a player.
ActionResult shot = agent.Shoot();
Console.WriteLine(shot.Success ? "Shot fired to the right." : $"Shot rejected: {shot.FailureReason}");
