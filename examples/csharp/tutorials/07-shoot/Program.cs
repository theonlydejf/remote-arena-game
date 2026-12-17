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

ActionResult turn = agent.Rotate(Direction.Right);
if (!turn.Success && turn.FailureReason != ActionFailureReason.NoChange)
{
    Console.WriteLine($"Could not turn: {turn.FailureReason}");
    return;
}

ActionResult shot = agent.Shoot();
Console.WriteLine(shot.Success ? "Shot fired to the right." : $"Shot rejected: {shot.FailureReason}");
