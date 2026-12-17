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

ActionResult first = agent.Move(Direction.Right);
if (first.Success)
{
    Console.WriteLine("Moved right.");
    return;
}

Console.WriteLine($"Could not move right: {first.FailureReason}");
if (first.FailureReason is ActionFailureReason.Obstructed or
    ActionFailureReason.Occupied or ActionFailureReason.OutsideArena)
{
    ActionResult alternative = agent.Move(Direction.Down);
    Console.WriteLine(alternative.Success ? "Moved down instead." : $"Down also failed: {alternative.FailureReason}");
}
