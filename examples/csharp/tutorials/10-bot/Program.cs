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
AgentClient agent = room.GetAgent();

Direction[] directions = [Direction.Right, Direction.Down, Direction.Left, Direction.Up];
TimeSpan delay = room.GetSettings().MovementCooldown;
if (delay < TimeSpan.FromMilliseconds(350))
    delay = TimeSpan.FromMilliseconds(350);

for (int step = 0; step < 12; step++)
{
    ClientRoomState state = room.GetState();
    if (state.State?.Status != MatchStatus.Running ||
        !state.State.Players.Any(player => player.Id == agent.Id && player.IsAlive))
        break;
    Direction direction = directions[step % directions.Length];
    ActionResult result = agent.Move(direction);
    Console.WriteLine(result.Success ? $"Moved {direction}." : $"{direction}: {result.FailureReason}");
    Thread.Sleep(delay);
}
