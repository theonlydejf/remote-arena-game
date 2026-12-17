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

Direction[] path = [Direction.Right, Direction.Down, Direction.Left, Direction.Up];
TimeSpan cooldown = room.GetSettings().MovementCooldown;
foreach (Direction direction in path)
{
    // Refresh the snapshot before each move so we stop when we can no longer act.
    ClientRoomState state = room.GetState();
    if (state.State?.Status != MatchStatus.Running ||
        !state.State.Players.Any(player => player.Id == agent.Id && player.IsAlive))
        break;

    ActionResult result = agent.Move(direction);
    Console.WriteLine(result.Success ? $"Moved {direction}." : $"Stopped: {result.FailureReason}");
    if (!result.Success)
        break;
    // Wait out the cooldown and keep the path easy to watch.
    Thread.Sleep(cooldown > TimeSpan.FromMilliseconds(350) ? cooldown : TimeSpan.FromMilliseconds(350));
}
