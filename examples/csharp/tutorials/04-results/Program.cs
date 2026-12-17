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

TimeSpan cooldown = room.GetSettings().MovementCooldown;
Console.WriteLine($"Movement cooldown: {cooldown}");
ActionResult first = agent.MoveBlocking(Direction.Right);
Console.WriteLine(first.Success ? "First move worked." : $"First move: {first.FailureReason}");

if (first.Success)
{
    ActionResult second = agent.MoveBlocking(Direction.Right);
    Console.WriteLine(second.Success ? "Second move worked." : $"Second move: {second.FailureReason}");
}
