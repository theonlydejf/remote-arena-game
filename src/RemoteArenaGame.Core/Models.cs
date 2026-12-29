using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace RemoteArenaGame.Core;

/// <summary>Integer grid coordinates. X increases right and Y increases down.</summary>
/// <param name="X">Zero-based column.</param>
/// <param name="Y">Zero-based row.</param>
public readonly record struct GridPosition(int X, int Y)
{
    /// <summary>Adds a grid offset to a position.</summary>
    /// <param name="position">Starting cell.</param>
    /// <param name="delta">Column and row offsets.</param>
    /// <returns>The resulting grid coordinates.</returns>
    public static GridPosition operator +(GridPosition position, GridPosition delta) =>
        new(position.X + delta.X, position.Y + delta.Y);

    /// <summary>Subtracts a grid offset from a position.</summary>
    /// <param name="position">Starting cell.</param>
    /// <param name="delta">Column and row offsets to subtract.</param>
    /// <returns>The resulting grid coordinates.</returns>
    public static GridPosition operator -(GridPosition position, GridPosition delta) =>
        new(position.X - delta.X, position.Y - delta.Y);

    /// <summary>Negates both grid coordinates.</summary>
    /// <param name="position">Position to negate.</param>
    /// <returns>The negated grid coordinates.</returns>
    public static GridPosition operator -(GridPosition position) =>
        new(-position.X, -position.Y);

    /// <summary>Formats the coordinates as <c>(X, Y)</c>.</summary>
    /// <returns>A human-readable position.</returns>
    public override string ToString() => $"({X}, {Y})";
}

/// <summary>Continuous arena coordinates, measured in grid-cell units.</summary>
/// <param name="X">Horizontal coordinate, increasing to the right.</param>
/// <param name="Y">Vertical coordinate, increasing downward.</param>
public readonly record struct WorldPosition(double X, double Y)
{
    /// <summary>Adds another continuous position to this position.</summary>
    public static WorldPosition operator +(WorldPosition left, WorldPosition right) =>
        new(left.X + right.X, left.Y + right.Y);

    /// <summary>Subtracts another continuous position from this position.</summary>
    public static WorldPosition operator -(WorldPosition left, WorldPosition right) =>
        new(left.X - right.X, left.Y - right.Y);

    /// <summary>Negates both continuous coordinates.</summary>
    public static WorldPosition operator -(WorldPosition position) =>
        new(-position.X, -position.Y);

    /// <summary>Scales both continuous coordinates by a factor.</summary>
    public static WorldPosition operator *(WorldPosition position, double factor) =>
        new(position.X * factor, position.Y * factor);

    /// <summary>Scales both continuous coordinates by a factor.</summary>
    public static WorldPosition operator *(double factor, WorldPosition position) =>
        position * factor;
}

/// <summary>Cardinal direction, using a downward-positive Y axis.</summary>
public enum Direction
{
    /// <summary>One cell toward decreasing Y.</summary>
    Up,
    /// <summary>One cell toward increasing X.</summary>
    Right,
    /// <summary>One cell toward increasing Y.</summary>
    Down,
    /// <summary>One cell toward decreasing X.</summary>
    Left
}

/// <summary>Converts cardinal directions into movement offsets.</summary>
public static class DirectionExtensions
{
    /// <summary>Converts a direction to a one-cell grid offset.</summary>
    /// <param name="direction">Cardinal direction to convert.</param>
    /// <returns>The corresponding integer offset.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="direction"/> is not a defined direction.</exception>
    public static GridPosition ToGridOffset(this Direction direction) => direction switch
    {
        Direction.Up => new(0, -1),
        Direction.Right => new(1, 0),
        Direction.Down => new(0, 1),
        Direction.Left => new(-1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(direction))
    };

    /// <summary>Converts a direction to a unit offset in continuous coordinates.</summary>
    /// <param name="direction">Cardinal direction to convert.</param>
    /// <returns>The corresponding continuous offset.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="direction"/> is not a defined direction.</exception>
    public static WorldPosition ToWorldOffset(this Direction direction) => direction switch
    {
        Direction.Up => new(0, -1),
        Direction.Right => new(1, 0),
        Direction.Down => new(0, 1),
        Direction.Left => new(-1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(direction))
    };
}

/// <summary>Determines how players compete in a match.</summary>
public enum GameMode
{
    /// <summary>Each player competes individually; capacity one enables solo practice.</summary>
    FreeForAll,
    /// <summary>Players compete as assigned teams.</summary>
    Teams
}

/// <summary>Lifecycle state of a match simulation.</summary>
public enum MatchStatus
{
    /// <summary>The simulation has not started.</summary>
    Waiting,
    /// <summary>The simulation accepts actions and advances.</summary>
    Running,
    /// <summary>The simulation has ended.</summary>
    Finished
}

/// <summary>Reason a match ended.</summary>
public enum MatchEndReason
{
    /// <summary>The last surviving player or team was determined.</summary>
    LastSurvivor,
    /// <summary>Inactivity eliminations ended the match.</summary>
    IdleElimination,
    /// <summary>The configured time limit was reached.</summary>
    TimeLimit,
    /// <summary>The match was terminated administratively.</summary>
    AdministrativeTermination
}

/// <summary>Reason a player was eliminated.</summary>
public enum EliminationReason
{
    /// <summary>The player was hit by a projectile.</summary>
    ProjectileHit,
    /// <summary>The player exceeded the inactivity limit.</summary>
    IdleTimeout,
    /// <summary>The player disconnected or forfeited.</summary>
    DisconnectedOrForfeited,
    /// <summary>An administrator eliminated the player.</summary>
    AdministrativeElimination
}

/// <summary>Reason the server or simulation rejected an action.</summary>
public enum ActionFailureReason
{
    /// <summary>The match is not running.</summary>
    MatchNotRunning,
    /// <summary>The agent has been eliminated.</summary>
    AgentNotAlive,
    /// <summary>The movement is not exactly one orthogonal cell.</summary>
    InvalidMovement,
    /// <summary>The destination is outside the arena.</summary>
    OutsideArena,
    /// <summary>An obstacle blocks the destination.</summary>
    Obstructed,
    /// <summary>Another living agent occupies the destination and tile sharing is disabled.</summary>
    Occupied,
    /// <summary>The action's cooldown has not elapsed.</summary>
    Cooldown,
    /// <summary>The requested rotation would not change the agent's facing.</summary>
    NoChange,
    /// <summary>The per-player command ID cache has reached its limit.</summary>
    CommandLimitReached
}

/// <summary>A validated immutable arena map.</summary>
public sealed class ArenaMap
{
    private readonly HashSet<GridPosition> obstacleSet;
    private readonly ReadOnlyCollection<GridPosition> obstacles;
    private readonly ReadOnlyCollection<GridPosition> spawnPoints;

    /// <summary>Number of grid columns.</summary>
    public int Width { get; }
    /// <summary>Number of grid rows.</summary>
    public int Height { get; }
    /// <summary>Distinct obstacle cells, ordered by row and then column.</summary>
    public IReadOnlyList<GridPosition> Obstacles => obstacles;
    /// <summary>Unique cells available for spawning players.</summary>
    public IReadOnlyList<GridPosition> SpawnPoints => spawnPoints;

    /// <summary>Creates and validates an immutable arena map.</summary>
    /// <param name="width">Number of columns, from 5 through 200.</param>
    /// <param name="height">Number of rows, from 5 through 200.</param>
    /// <param name="obstacles">Blocked cells; duplicates are removed.</param>
    /// <param name="spawnPoints">Nonempty, unique, unblocked spawn cells.</param>
    /// <exception cref="ArgumentNullException">A cell collection is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is outside its allowed range.</exception>
    /// <exception cref="ArgumentException">A cell is outside the map, or spawn cells are invalid.</exception>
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

    /// <summary>Checks whether a grid cell lies within the map boundaries.</summary>
    /// <param name="position">Cell to test.</param>
    /// <returns><see langword="true"/> if the cell is inside the map.</returns>
    public bool Contains(GridPosition position) => Contains(position, Width, Height);

    /// <summary>Checks whether a cell is blocked by an obstacle.</summary>
    /// <param name="position">Cell to test.</param>
    /// <returns><see langword="true"/> if the cell is an obstacle.</returns>
    public bool IsObstacle(GridPosition position) => obstacleSet.Contains(position);

    /// <summary>Checks whether the map has at least the requested number of spawn points.</summary>
    /// <param name="playerCount">Number of players to accommodate.</param>
    /// <returns><see langword="true"/> if enough spawn points exist.</returns>
    public bool CanFitPlayers(int playerCount) => playerCount <= SpawnPoints.Count;

    /// <summary>Creates the default 10-by-10 map, with no obstacles and 16 spawn points.</summary>
    /// <returns>A new default arena map.</returns>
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
    /// <summary>Match mode; the default is free-for-all.</summary>
    public GameMode GameMode { get; init; } = GameMode.FreeForAll;
    /// <summary>Maximum players, from 1 to 16 for free-for-all or 2 to 16 for teams. Defaults to 16.</summary>
    /// <remarks>A free-for-all room with a capacity of one runs as solo practice.</remarks>
    public int MaximumPlayers { get; init; } = 16;
    /// <summary>Match duration, from 10 seconds to 2 hours. Defaults to 3 minutes.</summary>
    public TimeSpan MatchTimeLimit { get; init; } = TimeSpan.FromSeconds(180);
    /// <summary>Minimum interval between accepted moves, from 0 to 10 seconds. Defaults to 200 ms.</summary>
    public TimeSpan MovementCooldown { get; init; } = TimeSpan.FromMilliseconds(200);
    /// <summary>Minimum interval between accepted rotations, from 0 to 10 seconds. Defaults to 100 ms.</summary>
    public TimeSpan RotationCooldown { get; init; } = TimeSpan.FromMilliseconds(100);
    /// <summary>Minimum interval between accepted shots, from 0 to 10 seconds. Defaults to 500 ms.</summary>
    public TimeSpan ShootingCooldown { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>Inactivity limit, from 1 second to 10 minutes. Defaults to 10 seconds; ignored in solo practice.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Projectile speed in cells per second, from 0.1 to 100. Defaults to 5.</summary>
    public double ProjectileSpeed { get; init; } = 5;
    /// <summary>Whether projectiles can hit teammates. Defaults to false.</summary>
    public bool FriendlyFire { get; init; }
    /// <summary>Whether agents can move onto a tile occupied by other living agents. Defaults to false.</summary>
    public bool AllowTileSharing { get; init; }

    /// <summary>Whether these settings describe a one-player free-for-all practice match.</summary>
    [JsonIgnore]
    public bool IsSoloPractice => GameMode == GameMode.FreeForAll && MaximumPlayers == 1;

    /// <summary>Minimum participants: one in solo practice, otherwise two.</summary>
    [JsonIgnore]
    public int MinimumPlayers => IsSoloPractice ? 1 : 2;

    /// <summary>Validates the configured player limit, durations, and projectile speed.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A setting is outside its supported range.</exception>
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

/// <summary>Identity and team information for a match participant.</summary>
/// <param name="PlayerId">Stable, unique player identifier.</param>
/// <param name="DisplayName">Name displayed to players and spectators.</param>
/// <param name="TeamId">Team identifier, required for team matches.</param>
public sealed record MatchParticipant(string PlayerId, string DisplayName, string? TeamId = null);

/// <summary>Result of an action validated by the authoritative simulation.</summary>
/// <param name="Success">Whether the action was accepted.</param>
/// <param name="FailureReason">Reason for rejection, or null when accepted.</param>
public sealed record ActionResult(bool Success, ActionFailureReason? FailureReason = null)
{
    /// <summary>Result representing an accepted action.</summary>
    public static ActionResult Accepted { get; } = new(true);
    /// <summary>Creates a rejected action result.</summary>
    /// <param name="reason">Reason the action was rejected.</param>
    /// <returns>A result with <see cref="Success"/> set to false.</returns>
    public static ActionResult Rejected(ActionFailureReason reason) => new(false, reason);
}

/// <summary>Point-in-time public state of a match participant.</summary>
/// <param name="Id">Stable player identifier.</param>
/// <param name="DisplayName">Player's display name.</param>
/// <param name="TeamId">Optional team identifier.</param>
/// <param name="Position">Current grid cell.</param>
/// <param name="Facing">Direction the agent is facing.</param>
/// <param name="IsAlive">Whether the player has not been eliminated.</param>
/// <param name="EliminationReason">Reason for elimination, or null while alive.</param>
/// <param name="ShotsFired">Number of accepted shots.</param>
/// <param name="Hits">Number of projectile hits credited to the player.</param>
/// <param name="QualifyingActionCount">Number of accepted moves, actual rotations, and shots.</param>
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

/// <summary>Point-in-time public state of an active projectile.</summary>
/// <param name="Id">Match-local projectile identifier.</param>
/// <param name="OwnerPlayerId">Identifier of the player who fired it.</param>
/// <param name="Position">Continuous position in grid-cell units.</param>
/// <param name="Direction">Direction of travel.</param>
/// <param name="Speed">Speed in cells per second.</param>
public sealed record ProjectileSnapshot(
    long Id,
    string OwnerPlayerId,
    WorldPosition Position,
    Direction Direction,
    double Speed);

/// <summary>One player's elimination in a completed or ongoing match.</summary>
/// <param name="Order">One-based elimination order.</param>
/// <param name="PlayerId">Identifier of the eliminated player.</param>
/// <param name="DisplayName">Display name at elimination.</param>
/// <param name="Reason">Reason for elimination.</param>
/// <param name="At">Elapsed match time at elimination, not time since that player joined.</param>
public sealed record EliminationEvent(
    int Order,
    string PlayerId,
    string DisplayName,
    EliminationReason Reason,
    TimeSpan At);

/// <summary>Final match result and elimination history.</summary>
/// <param name="WinnerPlayerId">Winning player or team representative, if any.</param>
/// <param name="WinningTeamId">Winning team, if applicable.</param>
/// <param name="Reason">Why the match ended.</param>
/// <param name="Duration">Elapsed simulation time when the match ended.</param>
/// <param name="Eliminations">Eliminations in order.</param>
public sealed record MatchOutcome(
    string? WinnerPlayerId,
    string? WinningTeamId,
    MatchEndReason Reason,
    TimeSpan Duration,
    IReadOnlyList<EliminationEvent> Eliminations);

/// <summary>Immutable point-in-time state of the authoritative match.</summary>
/// <param name="Version">Version incremented as simulation state changes.</param>
/// <param name="Tick">Number of simulation advances.</param>
/// <param name="Status">Match simulation status at the time of the snapshot.</param>
/// <param name="GameMode">Mode used by this match.</param>
/// <param name="RemainingTime">Remaining configured match time.</param>
/// <param name="Players">Players in stable identifier order, including eliminated players.</param>
/// <param name="Projectiles">Active projectiles in identifier order.</param>
/// <param name="Outcome">Final result, or null before the match finishes.</param>
public sealed record GameSnapshot(
    long Version,
    long Tick,
    MatchStatus Status,
    GameMode GameMode,
    TimeSpan RemainingTime,
    IReadOnlyList<PlayerSnapshot> Players,
    IReadOnlyList<ProjectileSnapshot> Projectiles,
    MatchOutcome? Outcome);

/// <summary>Indicates that match participants or a late joiner violate match requirements.</summary>
/// <param name="message">Description of the invalid participant configuration.</param>
public sealed class MatchParticipantException(string message) : InvalidOperationException(message);
