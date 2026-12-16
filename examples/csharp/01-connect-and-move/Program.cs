using RemoteArenaGame.Client;
using RemoteArenaGame.Core;

var serverUrl = Environment.GetEnvironmentVariable("ARENA_SERVER_URL") ?? "http://127.0.0.1:8080";
var studentCode = Environment.GetEnvironmentVariable("ARENA_STUDENT_CODE")
    ?? throw new InvalidOperationException("Set ARENA_STUDENT_CODE to your teacher-issued code.");
var roomCode = Environment.GetEnvironmentVariable("ARENA_ROOM_CODE")
    ?? throw new InvalidOperationException("Set ARENA_ROOM_CODE to your classroom room code.");
var displayName = Environment.GetEnvironmentVariable("ARENA_DISPLAY_NAME") ?? "C# learner";

using var client = new GameClient(serverUrl, studentCode, displayName);
var room = client.JoinRoom(roomCode);
var agent = room.GetAgent();
var state = room.GetState();
Console.WriteLine($"Room {room.JoinCode}: tick {state.State?.Tick}, {state.State?.Players.Count ?? 0} players");

var result = agent.Move(Direction.Up);
Console.WriteLine(result.Success ? "Moved one cell." : $"Move rejected: {result.FailureReason}");
