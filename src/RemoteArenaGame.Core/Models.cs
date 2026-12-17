using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace RemoteArenaGame.Core;

/// <summary>Integer grid coordinates. X increases right and Y increases down.</summary>
public readonly record struct GridPosition(int X, int Y)
{
    public static GridPosition operator +(GridPosition position, GridPosition delta) =>
        new(position.X + delta.X, position.Y + delta.Y);

    public override string ToString() => $"({X}, {Y})";
}

/// <summary>Continuous arena coordinates, measured in grid-cell units.</summary>
public readonly record struct WorldPosition(double X, double Y);

/// <summary>Cardinal direction, using a downward-positive Y axis.</summary>
public enum Direction
{
    Up,
    Right,
    Down,
    Left
}

public static class DirectionExtensions
{
    public static GridPosition ToGridOffset(this Direction direction) => direction switch
    {
        Direction.Up => new(0, -1),
        Direction.Right => new(1, 0),
        Direction.Down => new(0, 1),
        Direction.Left => new(-1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(direction))
    };

    public static WorldPosition ToWorldOffset(this Direction direction) => direction switch
    {
        Direction.Up => new(0, -1),
        Direction.Right => new(1, 0),
        Direction.Down => new(0, 1),
        Direction.Left => new(-1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(direction))
    };
}

public enum GameMode
{
    FreeForAll,
    Teams
}

public enum MatchStatus
{
    Waiting,
    Running,
    Finished
}

public enum MatchEndReason
{
    LastSurvivor,
    IdleElimination,
    TimeLimit,
    AdministrativeTermination
}

public enum EliminationReason
{
    ProjectileHit,
    IdleTimeout,
    DisconnectedOrForfeited,
    AdministrativeElimination
}

public enum ActionFailureReason
{
    MatchNotRunning,
    AgentNotAlive,
    InvalidMovement,
    OutsideArena,
    Obstructed,
    Occupied,
    Cooldown,
    NoChange,
    CommandLimitReached
}

/// <summary>A validated immutable arena map.</summary>
public sealed class ArenaMap
{
    private readonly HashSet<GridPosition> obstacleSet;
    private readonly ReadOnlyCollection<GridPosition> obstacles;
    private readonly ReadOnlyCollection<GridPosition> spawnPoints;

    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<GridPosition> Obstacles => obstacles;
    public IReadOnlyList<GridPosition> SpawnPoints => spawnPoints;

    public ArenaMap(
        int width,
        int height,
        IEnumerable<GridPosition> obstacles,
        IEnumerable<GridPosition> spawnPoints)
    {
        ArgumentNullException.ThrowIfNull(obstacles);
        ArgumentNullException.ThrowIfNull(spawnPoints);
        if (width is < 5 or > 200)
            throw new ArgumentOutOfRangeException(nameof(width), "Map width must be between 5 and 200.");
        if (height is < 5 or > 200)
            throw new ArgumentOutOfRangeException(nameof(height), "Map height must be between 5 and 200.");

        var obstacleList = obstacles.Distinct().OrderBy(p => p.Y).ThenBy(p => p.X).ToArray();
        var spawnList = spawnPoints.ToArray();
        if (obstacleList.Any(p => !Contains(p, width, height)))
            throw new ArgumentException("Every obstacle must be inside the map.", nameof(obstacles));
        if (spawnList.Length == 0 || spawnList.Distinct().Count() != spawnList.Length)
            throw new ArgumentException("Spawn points must be non-empty and unique.", nameof(spawnPoints));
        if (spawnList.Any(p => !Contains(p, width, height)))
            throw new ArgumentException("Every spawn point must be inside the map.", nameof(spawnPoints));

        obstacleSet = obstacleList.ToHashSet();
        if (spawnList.Any(obstacleSet.Contains))
            throw new ArgumentException("Spawn points cannot overlap obstacles.", nameof(spawnPoints));

        Width = width;
        Height = height;
        this.obstacles = Array.AsReadOnly(obstacleList);
        this.spawnPoints = Array.AsReadOnly(spawnList);
    }

    public bool Contains(GridPosition position) => Contains(position, Width, Height);

    public bool IsObstacle(GridPosition position) => obstacleSet.Contains(position);

    public bool CanFitPlayers(int playerCount) => playerCount <= SpawnPoints.Count;

    public static ArenaMap CreateDefault()
    {
        var spawns = new[]
        {
            new GridPosition(1, 1),
            new GridPosition(8, 1),
            new GridPosition(1, 8),
            new GridPosition(8, 8),
            new GridPosition(4, 1),
            new GridPosition(8, 4),
            new GridPosition(4, 8),
            new GridPosition(1, 4),
            new GridPosition(2, 1),
            new GridPosition(6, 1),
            new GridPosition(8, 2),
            new GridPosition(8, 6),
            new GridPosition(6, 8),
            new GridPosition(2, 8),
            new GridPosition(1, 6),
            new GridPosition(1, 2)
        };
        return new ArenaMap(10, 10, Array.Empty<GridPosition>(), spawns);
    }

    private static bool Contains(GridPosition position, int width, int height) =>
        position.X >= 0 && position.X < width && position.Y >= 0 && position.Y < height;
}

/// <summary>Server-controlled, validated match settings.</summary>
public sealed record MatchConfiguration
{
    public GameMode GameMode { get; init; } = GameMode.FreeForAll;
    /// <summary>A FreeForAll room with a capacity of one runs as solo practice.</summary>
    public int MaximumPlayers { get; init; } = 16;
    public TimeSpan MatchTimeLimit { get; init; } = TimeSpan.FromSeconds(180);
    public TimeSpan MovementCooldown { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan RotationCooldown { get; init; } = TimeSpan.FromMilliseconds(100);
    public TimeSpan ShootingCooldown { get; init; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public double ProjectileSpeed { get; init; } = 5;
    public bool FriendlyFire { get; init; }

    [JsonIgnore]
    public bool IsSoloPractice => GameMode == GameMode.FreeForAll && MaximumPlayers == 1;

    [JsonIgnore]
    public int MinimumPlayers => IsSoloPractice ? 1 : 2;

    public void Validate()
    {
        var minimumCapacity = GameMode == GameMode.FreeForAll ? 1 : 2;
        if (MaximumPlayers < minimumCapacity || MaximumPlayers > 16)
            throw new ArgumentOutOfRangeException(nameof(MaximumPlayers), $"Maximum players must be between {minimumCapacity} and 16.");
        ValidateDuration(MatchTimeLimit, nameof(MatchTimeLimit), TimeSpan.FromSeconds(10), TimeSpan.FromHours(2));
        ValidateDuration(MovementCooldown, nameof(MovementCooldown), TimeSpan.Zero, TimeSpan.FromSeconds(10));
        ValidateDuration(RotationCooldown, nameof(RotationCooldown), TimeSpan.Zero, TimeSpan.FromSeconds(10));
        ValidateDuration(ShootingCooldown, nameof(ShootingCooldown), TimeSpan.Zero, TimeSpan.FromSeconds(10));
        ValidateDuration(IdleTimeout, nameof(IdleTimeout), TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(10));
        if (!double.IsFinite(ProjectileSpeed) || ProjectileSpeed is < 0.1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(ProjectileSpeed), "Projectile speed must be between 0.1 and 100 cells per second.");
    }

    private static void ValidateDuration(TimeSpan value, string name, TimeSpan minimum, TimeSpan maximum)
    {
        if (value < minimum || value > maximum)
            throw new ArgumentOutOfRangeException(name, $"Value must be between {minimum} and {maximum}.");
    }
}

public sealed record MatchParticipant(string PlayerId, string DisplayName, string? TeamId = null);

public sealed record ActionResult(bool Success, ActionFailureReason? FailureReason = null)
{
    public static ActionResult Accepted { get; } = new(true);
    public static ActionResult Rejected(ActionFailureReason reason) => new(false, reason);
}

public sealed record PlayerSnapshot(
    string Id,
    string DisplayName,
    string? TeamId,
    GridPosition Position,
    Direction Facing,
    bool IsAlive,
    EliminationReason? EliminationReason,
    int ShotsFired,
    int Hits,
    int QualifyingActionCount);

public sealed record ProjectileSnapshot(
    long Id,
    string OwnerPlayerId,
    WorldPosition Position,
    Direction Direction,
    double Speed);

public sealed record EliminationEvent(
    int Order,
    string PlayerId,
    string DisplayName,
    EliminationReason Reason,
    TimeSpan At);

public sealed record MatchOutcome(
    string? WinnerPlayerId,
    string? WinningTeamId,
    MatchEndReason Reason,
    TimeSpan Duration,
    IReadOnlyList<EliminationEvent> Eliminations);

public sealed record GameSnapshot(
    long Version,
    long Tick,
    MatchStatus Status,
    GameMode GameMode,
    TimeSpan RemainingTime,
    IReadOnlyList<PlayerSnapshot> Players,
    IReadOnlyList<ProjectileSnapshot> Projectiles,
    MatchOutcome? Outcome);

public sealed class MatchParticipantException(string message) : InvalidOperationException(message);
