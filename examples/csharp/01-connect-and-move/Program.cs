using RemoteArenaGame.Client;
using RemoteArenaGame.Core;

var serverUrl = Environment.GetEnvironmentVariable("ARENA_SERVER_URL") ?? "http://127.0.0.1:8080";
var studentCode = Environment.GetEnvironmentVariable("ARENA_STUDENT_CODE")
    ?? throw new InvalidOperationException("Set ARENA_STUDENT_CODE to your teacher-issued code.");
var roomCode = Environment.GetEnvironmentVariable("ARENA_ROOM_CODE")
    ?? throw new InvalidOperationException("Set ARENA_ROOM_CODE to your classroom room code.");
var displayName = Environment.GetEnvironmentVariable("ARENA_DISPLAY_NAME") ?? "C# learner";

using var client = new GameClient(serverUrl, studentCode, displayName);
var room = await client.JoinRoomAsync(roomCode);
var agent = room.GetAgent();

// Hra zacne tri sekundy pote, co jsou vsichni v mistnosti pripraveni.
// Pri pripojeni do jiz bezici hry je agent pripraven ihned.
if (room.Status != "Running")
    await room.SetReadyAsync();
Console.WriteLine("Cekam na zacatek hry...");
var state = await room.WaitForGameStartedAsync();
var player = state.State!.Players.Single(p => p.Id == agent.Id);
var map = await room.GetMapAsync();

// Najdi ctverec 2x2, ktery obsahuje pocatecni pozici a nema steny.
var start = player.Position;
var directions = new (int Dx, int Dy, Direction Horizontal, Direction Vertical)[]
{
    (1, 1, Direction.Right, Direction.Down),
    (1, -1, Direction.Right, Direction.Up),
    (-1, 1, Direction.Left, Direction.Down),
    (-1, -1, Direction.Left, Direction.Up)
};
var square = directions.FirstOrDefault(option =>
    new[] { new GridPosition(start.X + option.Dx, start.Y),
            new GridPosition(start.X + option.Dx, start.Y + option.Dy),
            new GridPosition(start.X, start.Y + option.Dy) }
        .All(cell => cell.X >= 0 && cell.Y >= 0 && cell.X < map.Width && cell.Y < map.Height &&
                     !map.Obstacles.Contains(cell)));
if (square.Dx == 0)
    throw new InvalidOperationException("Vedle pocatecni pozice neni volny ctverec 2x2.");

var path = new[]
{
    square.Horizontal, square.Vertical,
    square.Horizontal == Direction.Right ? Direction.Left : Direction.Right,
    square.Vertical == Direction.Down ? Direction.Up : Direction.Down
};
var delay = state.Room.Configuration.MovementCooldown;
if (delay < TimeSpan.FromMilliseconds(350))
    delay = TimeSpan.FromMilliseconds(350);
var step = 0;

while (state.Room.IsRunning && state.State?.Status == MatchStatus.Running &&
       state.State.Players.Any(p => p.Id == agent.Id && p.IsAlive))
{
    var result = await agent.MoveAsync(path[step]);
    if (result.Success)
        step = (step + 1) % path.Length;
    else
        Console.WriteLine($"Pohyb odmitnut: {result.FailureReason}. Zkusim to znovu.");

    // Pockej alespon na cooldown a vzdy znovu nacti skutecny stav hry.
    await Task.Delay(delay);
    state = await room.GetStateAsync();
}
Console.WriteLine("Hra skoncila nebo byl agent vyrazen.");
