using RemoteArenaGame.Core;

namespace RemoteArenaGame.Server;

public sealed record StudentAuthenticationRequest(string StudentCode);
public sealed record StudentAuthenticationResponse(string AccessToken, string StudentId, int ExpiresInSeconds);

public sealed record MapDefinition(
    int Width,
    int Height,
    IReadOnlyList<GridPosition> Obstacles,
    IReadOnlyList<GridPosition> SpawnPoints)
{
    public ArenaMap ToMap() => new(Width, Height, Obstacles, SpawnPoints);

    public static MapDefinition FromMap(ArenaMap map) =>
        new(map.Width, map.Height, map.Obstacles, map.SpawnPoints);

    public static MapDefinition Default()
    {
        var map = ArenaMap.CreateDefault();
        return FromMap(map);
    }
}

public sealed record CreateRoomRequest(
    string Name,
    string? DisplayName = null,
    MatchConfiguration? Configuration = null,
    MapDefinition? Map = null,
    string? TeamId = null,
    bool JoinAsPlayer = true);

public sealed record JoinRoomRequest(string JoinCode, string DisplayName, string? TeamId = null);
public sealed record OpenPracticeRequest(string DisplayName);
public sealed record SelectPracticeRequest(PracticeLevel Level);
public sealed record PracticeProgress(PracticeLevel Level, int Completions, double BestSeconds);
public sealed record AssignTeamsRequest(IReadOnlyDictionary<string, string> Teams);
public sealed record UpdateRoomSettingsRequest(MatchConfiguration Configuration, MapDefinition? Map = null);
public sealed record MoveActionRequest(Direction Direction, string CommandId);
public sealed record RotateActionRequest(Direction Direction, string CommandId);
public sealed record ShootActionRequest(string CommandId);
/// <summary>Updates the authenticated player's readiness for the next match.</summary>
public sealed record UpdateReadyRequest(bool IsReady);

public sealed record RoomPlayerView(
    string StudentId,
    string DisplayName,
    string? TeamId,
    bool IsHost,
    bool IsReady = false);

public sealed record RoomView(
    string RoomId,
    string JoinCode,
    string Name,
    string HostStudentId,
    string Status,
    MatchConfiguration Configuration,
    IReadOnlyList<RoomPlayerView> Players,
    string? ActiveMatchId,
    DateTimeOffset? CountdownEndsAt = null,
    PracticeLevel? PracticeLevel = null);

public sealed record RoomStateView(RoomView Room, GameSnapshot? State, DateTimeOffset ServerTimestamp);

public sealed class RoomOperationException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}
