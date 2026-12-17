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

Direction[] directions = [Direction.Right, Direction.Down, Direction.Left, Direction.Up];
TimeSpan delay = room.GetSettings().MovementCooldown;
if (delay < TimeSpan.FromMilliseconds(350))
    delay = TimeSpan.FromMilliseconds(350);

for (int step = 0; step < 12; step++)
{
    // Stop if the match ends or the agent is eliminated.
    ClientRoomState state = room.GetState();
    if (state.State?.Status != MatchStatus.Running ||
        !state.State.Players.Any(player => player.Id == agent.Id && player.IsAlive))
        break;
    // The remainder wraps the index back to the first direction.
    Direction direction = directions[step % directions.Length];
    ActionResult result = agent.Move(direction);
    Console.WriteLine(result.Success ? $"Moved {direction}." : $"{direction}: {result.FailureReason}");
    Thread.Sleep(delay);
}
