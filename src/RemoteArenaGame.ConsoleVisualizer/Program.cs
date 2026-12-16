using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RemoteArenaGame.Core;

var serverUrl = args.ElementAtOrDefault(0) ?? ReadRequired("Server URL (for example https://arena.example): ");
var joinCode = args.ElementAtOrDefault(1) ?? ReadRequired("Room code: ");
if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var baseAddress) ||
    (baseAddress.Scheme != Uri.UriSchemeHttp && baseAddress.Scheme != Uri.UriSchemeHttps))
    throw new ArgumentException("Server URL must be an absolute HTTP or HTTPS URL.", nameof(serverUrl));

using var httpClient = new HttpClient { BaseAddress = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/") };
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
jsonOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));

using var cancellationSource = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellationSource.Cancel();
};

try
{
    var roomResponse = await httpClient.GetAsync(
        $"api/v1/spectate/{Uri.EscapeDataString(joinCode)}",
        cancellationSource.Token);
    if (roomResponse.StatusCode == HttpStatusCode.NotFound)
        throw new InvalidOperationException("No room was found for that code.");
    roomResponse.EnsureSuccessStatusCode();
    var room = await roomResponse.Content.ReadFromJsonAsync<RoomLookup>(
        jsonOptions, cancellationSource.Token)
        ?? throw new JsonException("The room lookup returned an empty response.");

    var map = await httpClient.GetFromJsonAsync<MapDefinition>(
        $"api/v1/rooms/{Uri.EscapeDataString(room.RoomId)}/map",
        jsonOptions,
        cancellationSource.Token)
        ?? throw new JsonException("The room map response was empty.");
    var lastStatus = room.Status;

    while (!cancellationSource.IsCancellationRequested)
    {
        var response = await httpClient.GetFromJsonAsync<RoomStateView>(
            $"api/v1/rooms/{Uri.EscapeDataString(room.RoomId)}/state",
            jsonOptions,
            cancellationSource.Token)
            ?? throw new JsonException("The room snapshot response was empty.");

        if (lastStatus != "Running" && response.Room.Status == "Running")
        {
            map = await httpClient.GetFromJsonAsync<MapDefinition>(
                $"api/v1/rooms/{Uri.EscapeDataString(room.RoomId)}/map",
                jsonOptions,
                cancellationSource.Token)
                ?? map;
        }
        lastStatus = response.Room.Status;

        Render(room.JoinCode, map, response);
        if (response.State?.Status == MatchStatus.Finished)
            break;
        await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationSource.Token);
    }
}
catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
{
    Console.WriteLine("Spectating stopped.");
}

static string ReadRequired(string prompt)
{
    Console.Write(prompt);
    var value = Console.ReadLine();
    return string.IsNullOrWhiteSpace(value)
        ? throw new ArgumentException("A value is required.")
        : value.Trim();
}

static void Render(string joinCode, MapDefinition map, RoomStateView response)
{
    var state = response.State;
    var grid = new char[map.Height, map.Width];
    for (var y = 0; y < map.Height; y++)
    for (var x = 0; x < map.Width; x++)
        grid[y, x] = '.';

    foreach (var obstacle in map.Obstacles)
        if (Inside(obstacle, map))
            grid[obstacle.Y, obstacle.X] = '#';
    foreach (var spawn in map.SpawnPoints)
        if (Inside(spawn, map) && grid[spawn.Y, spawn.X] == '.')
            grid[spawn.Y, spawn.X] = '+';

    if (state is not null)
    {
        foreach (var projectile in state.Projectiles)
        {
            var x = (int)Math.Floor(projectile.Position.X);
            var y = (int)Math.Floor(projectile.Position.Y);
            if (x >= 0 && x < map.Width && y >= 0 && y < map.Height &&
                grid[y, x] is '.' or '+')
                grid[y, x] = '*';
        }

        foreach (var player in state.Players)
        {
            if (!Inside(player.Position, map))
                continue;
            var initial = string.IsNullOrWhiteSpace(player.DisplayName)
                ? '?'
                : char.ToUpperInvariant(player.DisplayName[0]);
            grid[player.Position.Y, player.Position.X] = player.IsAlive ? initial : 'x';
        }
    }

    if (!Console.IsOutputRedirected)
        Console.Clear();
    Console.WriteLine($"REMOTE ARENA  |  ROOM {joinCode}");
    Console.WriteLine(state is null
        ? $"STATUS: {response.Room.Status}"
        : $"STATUS: {state.Status}  |  TICK: {state.Tick}  |  TIME: {state.RemainingTime:mm\\:ss}");
    Console.WriteLine("Legend: # wall  + spawn  * projectile  A-Z player  x eliminated");
    for (var y = 0; y < map.Height; y++)
    {
        for (var x = 0; x < map.Width; x++)
            Console.Write(grid[y, x]);
        Console.WriteLine();
    }
    if (state?.Outcome is { } outcome)
    {
        var winner = outcome.WinningTeamId is not null
            ? $"Team {outcome.WinningTeamId}"
            : outcome.WinnerPlayerId is not null
                ? state.Players.FirstOrDefault(player => player.Id == outcome.WinnerPlayerId)?.DisplayName ?? "Unknown player"
                : "No winner";
        Console.WriteLine($"RESULT: {winner}  |  {outcome.Reason}");
    }
}

static bool Inside(GridPosition position, MapDefinition map) =>
    position.X >= 0 && position.X < map.Width &&
    position.Y >= 0 && position.Y < map.Height;

sealed record RoomLookup(string RoomId, string JoinCode, string Status);
sealed record MapDefinition(
    int Width,
    int Height,
    IReadOnlyList<GridPosition> Obstacles,
    IReadOnlyList<GridPosition> SpawnPoints);
sealed record RoomStateView(RoomLookup Room, GameSnapshot? State, DateTimeOffset ServerTimestamp);
