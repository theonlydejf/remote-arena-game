namespace RemoteArenaGame.Core;

/// <summary>
/// Single-threaded authoritative simulation. Callers serialize commands and ticks;
/// all elapsed time is supplied explicitly so the engine is deterministic and testable.
/// </summary>
public sealed partial class ArenaMatch
{
    private readonly ArenaMap map;
    private readonly MatchConfiguration configuration;
    private readonly Dictionary<string, PlayerState> players;
    private readonly List<ProjectileState> projectiles = [];
    private readonly Dictionary<string, Dictionary<string, ActionResult>> commandResults = new(StringComparer.Ordinal);
    private readonly List<EliminationEvent> eliminations = [];
    private TimeSpan elapsed;
    private long version;
    private long tick;
    private long activitySequence;
    private long nextProjectileId;
    private bool started;
    private const int MaximumRememberedCommandsPerPlayer = 10_000;

    /// <summary>Current lifecycle state of the simulation.</summary>
    public MatchStatus Status { get; private set; } = MatchStatus.Waiting;
    /// <summary>Final match result, or null until the match finishes.</summary>
    public MatchOutcome? Outcome { get; private set; }

    /// <summary>Creates a waiting match with validated settings, map, and participants.</summary>
    /// <param name="map">Arena map with enough spawn points.</param>
    /// <param name="configuration">Rules and capacity for the match.</param>
    /// <param name="participants">Unique participants; team matches require at least two assigned teams.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A configuration value is outside its allowed range.</exception>
    /// <exception cref="MatchParticipantException">The participants or available spawns do not satisfy the match requirements.</exception>
    public ArenaMatch(
        ArenaMap map,
        MatchConfiguration configuration,
        IEnumerable<MatchParticipant> participants)
        : this(map, configuration, participants, null) { }

    private ArenaMatch(ArenaMap map, MatchConfiguration configuration,
        IEnumerable<MatchParticipant> participants, PracticeLevel? level)
    {
        this.map = map ?? throw new ArgumentNullException(nameof(map));
        this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        ArgumentNullException.ThrowIfNull(participants);
        configuration.Validate();

        practiceLevel = level;
        // Practice maps assign their first spawn to the student, independent of IDs or coordinates.
        var participantList = level.HasValue
            ? participants.ToArray()
            : participants.OrderBy(p => p.PlayerId, StringComparer.Ordinal).ToArray();
        if (participantList.Length < configuration.MinimumPlayers || participantList.Length > configuration.MaximumPlayers)
            throw new MatchParticipantException("The participant count does not meet the configured player limits.");
        if (participantList.Any(p => string.IsNullOrWhiteSpace(p.PlayerId) || string.IsNullOrWhiteSpace(p.DisplayName)))
            throw new MatchParticipantException("Player IDs and display names must not be empty.");
        if (participantList.Select(p => p.PlayerId).Distinct(StringComparer.Ordinal).Count() != participantList.Length)
            throw new MatchParticipantException("A player may appear only once in a match.");
        if (!map.CanFitPlayers(participantList.Length))
            throw new MatchParticipantException("The map does not have enough spawn points for all players.");
        if (configuration.GameMode == GameMode.Teams &&
            (participantList.Any(p => string.IsNullOrWhiteSpace(p.TeamId)) ||
             participantList.Select(p => p.TeamId).Distinct(StringComparer.Ordinal).Count() < 2))
            throw new MatchParticipantException("Team matches require at least two teams and a team for every player.");

        var spawns = level.HasValue ? map.SpawnPoints : map.SpawnPoints.OrderBy(p => p.Y).ThenBy(p => p.X).ToArray();
        players = new Dictionary<string, PlayerState>(StringComparer.Ordinal);
        for (var index = 0; index < participantList.Length; index++)
        {
            var participant = participantList[index];
            players.Add(participant.PlayerId, new PlayerState(participant, spawns[index]));
            commandResults.Add(participant.PlayerId, new Dictionary<string, ActionResult>(StringComparer.Ordinal));
        }
    }

    /// <summary>Starts this match. A match can be started only once.</summary>
    /// <exception cref="InvalidOperationException">The match has already been started.</exception>
    public void Start()
    {
        if (started)
            throw new InvalidOperationException("A match can only be started once.");
        started = true;
        Status = MatchStatus.Running;
        version++;
    }

    /// <summary>Finds a free spawn for a participant joining a running match.</summary>
    /// <param name="participant">New participant, including an existing team in team mode.</param>
    /// <returns>The first unoccupied spawn in row-then-column order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="participant"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The match is not running.</exception>
    /// <exception cref="MatchParticipantException">The participant is invalid, the match is full, or no spawn is free.</exception>
    public GridPosition GetJoinSpawn(MatchParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        if (Status != MatchStatus.Running)
            throw new InvalidOperationException("Players can only join a running match.");
        if (string.IsNullOrWhiteSpace(participant.PlayerId) || string.IsNullOrWhiteSpace(participant.DisplayName))
            throw new MatchParticipantException("Player IDs and display names must not be empty.");
        if (players.ContainsKey(participant.PlayerId) || players.Count >= configuration.MaximumPlayers)
            throw new MatchParticipantException("The player is already in the match or the match is full.");
        if (configuration.GameMode == GameMode.Teams &&
            (string.IsNullOrWhiteSpace(participant.TeamId) ||
             !players.Values.Any(p => p.Participant.TeamId == participant.TeamId)))
            throw new MatchParticipantException("A joining player must select an existing team.");

        foreach (var spawn in map.SpawnPoints.OrderBy(p => p.Y).ThenBy(p => p.X))
            if (!players.Values.Any(p => p.IsAlive && p.Position == spawn))
                return spawn;
        throw new MatchParticipantException("No spawn point is currently free.");
    }

    /// <summary>Adds a participant to the running match at an available spawn.</summary>
    /// <param name="participant">New participant, including an existing team in team mode.</param>
    /// <remarks>The new player's inactivity timer starts at the current simulation time.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="participant"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The match is not running.</exception>
    /// <exception cref="MatchParticipantException">The participant is invalid, the match is full, or no spawn is free.</exception>
    public void AddParticipant(MatchParticipant participant)
    {
        var spawn = GetJoinSpawn(participant);
        players.Add(participant.PlayerId, new PlayerState(participant, spawn)
        {
            JoinedAt = elapsed,
            LastQualifyingActionAt = elapsed
        });
        commandResults.Add(participant.PlayerId, new Dictionary<string, ActionResult>(StringComparer.Ordinal));
        version++;
    }

    /// <summary>Returns the time a participant actually spent alive in this match.</summary>
    /// <param name="playerId">Participant identifier.</param>
    /// <returns>Time from joining until elimination or the current simulation time.</returns>
    /// <exception cref="KeyNotFoundException">The player is not in this match.</exception>
    public TimeSpan GetSurvivalDuration(string playerId)
    {
        if (!players.TryGetValue(playerId, out var player))
            throw new KeyNotFoundException($"Unknown player '{playerId}'.");
        return player.IsAlive ? elapsed - player.JoinedAt : player.SurvivalDuration;
    }

    /// <summary>Attempts to move a living player one orthogonal grid cell.</summary>
    /// <param name="playerId">Participant identifier.</param>
    /// <param name="delta">One-cell horizontal or vertical offset; movement does not change facing.</param>
    /// <param name="commandId">Optional per-player idempotency key. Reusing it returns the first result.</param>
    /// <returns>An accepted result or a game-rule rejection.</returns>
    /// <exception cref="ArgumentException"><paramref name="playerId"/> is empty or whitespace.</exception>
    /// <exception cref="KeyNotFoundException">The player is not in this match.</exception>
    public ActionResult Move(string playerId, GridPosition delta, string? commandId = null) =>
        Execute(playerId, commandId, player =>
        {
            if (Status != MatchStatus.Running)
                return ActionResult.Rejected(ActionFailureReason.MatchNotRunning);
            if (!player.IsAlive)
                return ActionResult.Rejected(ActionFailureReason.AgentNotAlive);
            if (Math.Abs(delta.X) + Math.Abs(delta.Y) != 1)
                return ActionResult.Rejected(ActionFailureReason.InvalidMovement);
            if (IsOnCooldown(player.LastMoveAt, configuration.MovementCooldown))
                return ActionResult.Rejected(ActionFailureReason.Cooldown);

            var destination = player.Position + delta;
            if (!map.Contains(destination))
                return ActionResult.Rejected(ActionFailureReason.OutsideArena);
            if (map.IsObstacle(destination))
                return ActionResult.Rejected(ActionFailureReason.Obstructed);
            if (!configuration.AllowTileSharing &&
                players.Values.Any(other => other.IsAlive && other.Position == destination))
                return ActionResult.Rejected(ActionFailureReason.Occupied);

            player.Position = destination;
            player.LastMoveAt = elapsed;
            RecordQualifyingAction(player);
            version++;
            return ActionResult.Accepted;
        });

    /// <summary>Attempts to change a living player's facing without moving.</summary>
    /// <param name="playerId">Participant identifier.</param>
    /// <param name="direction">New cardinal facing.</param>
    /// <param name="commandId">Optional per-player idempotency key. Reusing it returns the first result.</param>
    /// <returns>An accepted result or a game-rule rejection.</returns>
    /// <exception cref="ArgumentException"><paramref name="playerId"/> is empty or whitespace.</exception>
    /// <exception cref="KeyNotFoundException">The player is not in this match.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="direction"/> is not defined.</exception>
    public ActionResult Rotate(string playerId, Direction direction, string? commandId = null) =>
        Execute(playerId, commandId, player =>
        {
            if (Status != MatchStatus.Running)
                return ActionResult.Rejected(ActionFailureReason.MatchNotRunning);
            if (!player.IsAlive)
                return ActionResult.Rejected(ActionFailureReason.AgentNotAlive);
            if (!Enum.IsDefined(direction))
                throw new ArgumentOutOfRangeException(nameof(direction));
            if (player.Facing == direction)
                return ActionResult.Rejected(ActionFailureReason.NoChange);
            if (IsOnCooldown(player.LastRotationAt, configuration.RotationCooldown))
                return ActionResult.Rejected(ActionFailureReason.Cooldown);

            player.Facing = direction;
            player.LastRotationAt = elapsed;
            RecordQualifyingAction(player);
            version++;
            return ActionResult.Accepted;
        });

    /// <summary>Attempts to fire a projectile in the player's current facing direction.</summary>
    /// <param name="playerId">Participant identifier.</param>
    /// <param name="commandId">Optional per-player idempotency key. Reusing it returns the first result.</param>
    /// <returns>An accepted result or a game-rule rejection.</returns>
    /// <exception cref="ArgumentException"><paramref name="playerId"/> is empty or whitespace.</exception>
    /// <exception cref="KeyNotFoundException">The player is not in this match.</exception>
    public ActionResult Shoot(string playerId, string? commandId = null) =>
        Execute(playerId, commandId, player =>
        {
            if (Status != MatchStatus.Running)
                return ActionResult.Rejected(ActionFailureReason.MatchNotRunning);
            if (!player.IsAlive)
                return ActionResult.Rejected(ActionFailureReason.AgentNotAlive);
            if (IsOnCooldown(player.LastShotAt, configuration.ShootingCooldown))
                return ActionResult.Rejected(ActionFailureReason.Cooldown);

            var direction = player.Facing.ToWorldOffset();
            projectiles.Add(new ProjectileState(
                ++nextProjectileId,
                playerId,
                new WorldPosition(player.Position.X + 0.5 + direction.X * 0.51,
                                  player.Position.Y + 0.5 + direction.Y * 0.51),
                player.Facing,
                configuration.ProjectileSpeed));
            player.LastShotAt = elapsed;
            player.ShotsFired++;
            RecordQualifyingAction(player);
            version++;
            return ActionResult.Accepted;
        });

    /// <summary>Advances all simulation systems by a deterministic elapsed interval.</summary>
    /// <param name="delta">Nonnegative elapsed time; ignored if the match is not running.</param>
    /// <remarks>Advances are capped at the match time limit. A zero interval does not increment the tick.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative.</exception>
    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(delta), "Simulation time cannot move backwards.");
        if (Status != MatchStatus.Running || delta == TimeSpan.Zero)
            return;

        var remaining = configuration.MatchTimeLimit - elapsed;
        var end = delta < remaining ? elapsed + delta : configuration.MatchTimeLimit;
        // Apply scheduled bot actions at their actual simulation times, even on a delayed tick.
        while (Status == MatchStatus.Running && nextBotAction <= end)
        {
            AdvanceStep(nextBotAction - elapsed);
            if (Status == MatchStatus.Running)
                ActAsBot();
        }
        if (Status == MatchStatus.Running && elapsed < end)
            AdvanceStep(end - elapsed);
    }

    private void AdvanceStep(TimeSpan step)
    {
        elapsed += step;
        tick++;
        version++;

        AdvanceProjectiles(step);
        if (Status != MatchStatus.Running)
            return;

        if (configuration.IsSoloPractice || practiceLevel.HasValue)
        {
            if (elapsed >= configuration.MatchTimeLimit)
                Finish(null, null, MatchEndReason.TimeLimit);
            return;
        }

        var inactivePlayers = players.Values
            .Where(p => p.IsAlive && elapsed - p.LastQualifyingActionAt >= configuration.IdleTimeout)
            .OrderBy(p => p.Participant.PlayerId, StringComparer.Ordinal)
            .ToArray();
        foreach (var player in inactivePlayers)
        {
            Eliminate(player, EliminationReason.IdleTimeout, evaluate: false);
        }

        if (inactivePlayers.Length > 0)
            EvaluateSurvivors(EliminationReason.IdleTimeout);
        if (Status != MatchStatus.Running)
            return;

        if (elapsed >= configuration.MatchTimeLimit)
            FinishByTieBreak(MatchEndReason.TimeLimit);
    }

    /// <summary>Eliminates a player and evaluates whether the match has ended.</summary>
    /// <param name="playerId">Participant identifier.</param>
    /// <param name="reason">Reason recorded in the elimination event.</param>
    /// <exception cref="InvalidOperationException">The match is not running.</exception>
    /// <exception cref="KeyNotFoundException">The player is not in this match.</exception>
    public void EliminatePlayer(string playerId, EliminationReason reason)
    {
        if (Status != MatchStatus.Running)
            throw new InvalidOperationException("Players can only be eliminated during a running match.");
        if (!players.TryGetValue(playerId, out var player))
            throw new KeyNotFoundException($"Unknown player '{playerId}'.");
        if (player.IsAlive)
        {
            Eliminate(player, reason);
            version++;
        }
    }

    /// <summary>Ends a running match administratively without selecting a winner.</summary>
    /// <exception cref="InvalidOperationException">The match is not running.</exception>
    public void Terminate()
    {
        if (Status != MatchStatus.Running)
            throw new InvalidOperationException("Only a running match can be terminated.");
        Status = MatchStatus.Finished;
        projectiles.Clear();
        Outcome = new MatchOutcome(null, null, MatchEndReason.AdministrativeTermination, elapsed, SnapshotEliminations());
        version++;
    }

    /// <summary>Captures an immutable view of the current simulation state.</summary>
    /// <returns>A snapshot that does not change when the simulation advances.</returns>
    public GameSnapshot GetSnapshot()
    {
        var playerSnapshots = players.Values
            .OrderBy(p => p.Participant.PlayerId, StringComparer.Ordinal)
            .Select(p => new PlayerSnapshot(
                p.Participant.PlayerId,
                p.Participant.DisplayName,
                p.Participant.TeamId,
                p.Position,
                p.Facing,
                p.IsAlive,
                p.EliminationReason,
                p.ShotsFired,
                p.Hits,
                p.QualifyingActionCount))
            .ToArray();
        var projectileSnapshots = projectiles
            .OrderBy(p => p.Id)
            .Select(p => new ProjectileSnapshot(p.Id, p.OwnerPlayerId, p.Position, p.Direction, p.Speed))
            .ToArray();

        return new GameSnapshot(
            version,
            tick,
            Status,
            configuration.GameMode,
            TimeSpan.FromTicks(Math.Max(0, configuration.MatchTimeLimit.Ticks - elapsed.Ticks)),
            Array.AsReadOnly(playerSnapshots),
            Array.AsReadOnly(projectileSnapshots),
            Outcome);
    }

    private ActionResult Execute(string playerId, string? commandId, Func<PlayerState, ActionResult> action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
        if (!players.TryGetValue(playerId, out var player))
            throw new KeyNotFoundException($"Unknown player '{playerId}'.");

        var cache = commandResults[playerId];
        if (!string.IsNullOrWhiteSpace(commandId) && cache.TryGetValue(commandId, out var previous))
            return previous;
        if (!string.IsNullOrWhiteSpace(commandId) && cache.Count >= MaximumRememberedCommandsPerPlayer)
            return ActionResult.Rejected(ActionFailureReason.CommandLimitReached);

        var result = action(player);
        if (!string.IsNullOrWhiteSpace(commandId))
        {
            cache[commandId] = result;
        }
        return result;
    }

    private void RecordQualifyingAction(PlayerState player)
    {
        player.LastQualifyingActionAt = elapsed;
        player.LastActivitySequence = ++activitySequence;
        player.QualifyingActionCount++;
    }

    private void AdvanceProjectiles(TimeSpan delta)
    {
        if (projectiles.Count == 0)
            return;

        var survivors = new List<ProjectileState>(projectiles.Count);
        var seconds = delta.TotalSeconds;
        foreach (var projectile in projectiles.OrderBy(p => p.Id).ToArray())
        {
            var direction = projectile.Direction.ToWorldOffset();
            var start = projectile.Position;
            var end = new WorldPosition(
                start.X + direction.X * projectile.Speed * seconds,
                start.Y + direction.Y * projectile.Speed * seconds);
            var collision = FindCollision(projectile, start, end);

            if (collision is { } hit)
            {
                if (hit.Player is not null && hit.Player.IsAlive)
                {
                    hit.Player.HitsReceived++;
                    if (players.TryGetValue(projectile.OwnerPlayerId, out var owner))
                        owner.Hits++;
                    Eliminate(hit.Player, EliminationReason.ProjectileHit);
                    if (Status != MatchStatus.Running)
                        break;
                }
                continue;
            }

            projectile.Position = end;
            if (end.X >= 0 && end.X <= map.Width && end.Y >= 0 && end.Y <= map.Height)
                survivors.Add(projectile);
        }

        projectiles.Clear();
        if (Status == MatchStatus.Finished)
            return;
        projectiles.AddRange(survivors);
    }

    private Collision? FindCollision(ProjectileState projectile, WorldPosition start, WorldPosition end)
    {
        Collision? nearest = null;
        foreach (var obstacle in map.Obstacles)
        {
            if (TrySegmentEntry(start, end, obstacle.X, obstacle.Y, obstacle.X + 1, obstacle.Y + 1, out var time))
                Consider(new Collision(time, 0, null, obstacle));
        }

        foreach (var player in players.Values
                     .Where(p => p.IsAlive && p.Participant.PlayerId != projectile.OwnerPlayerId)
                     .Where(p => configuration.FriendlyFire ||
                                 configuration.GameMode != GameMode.Teams ||
                                 p.Participant.TeamId != players[projectile.OwnerPlayerId].Participant.TeamId)
                     .OrderBy(p => p.Participant.PlayerId, StringComparer.Ordinal))
        {
            if (TrySegmentEntry(start, end, player.Position.X, player.Position.Y,
                               player.Position.X + 1, player.Position.Y + 1, out var time))
                Consider(new Collision(time, 1, player, default));
        }

        var exitTime = GetArenaExitTime(start, end);
        if (exitTime is { } exit)
            Consider(new Collision(exit, 2, null, default));

        return nearest;

        void Consider(Collision candidate)
        {
            if (nearest is null ||
                candidate.Time < nearest.Value.Time - 1e-10 ||
                (Math.Abs(candidate.Time - nearest.Value.Time) <= 1e-10 &&
                 (candidate.Priority < nearest.Value.Priority ||
                  (candidate.Priority == nearest.Value.Priority &&
                   string.CompareOrdinal(candidate.Player?.Participant.PlayerId, nearest.Value.Player?.Participant.PlayerId) < 0))))
                nearest = candidate;
        }
    }

    private void Eliminate(PlayerState player, EliminationReason reason, bool evaluate = true)
    {
        if (!player.IsAlive)
            return;
        player.IsAlive = false;
        player.EliminationReason = reason;
        player.SurvivalDuration = elapsed - player.JoinedAt;
        eliminations.Add(new EliminationEvent(
            eliminations.Count + 1,
            player.Participant.PlayerId,
            player.Participant.DisplayName,
            reason,
            elapsed));
        version++;
        if (evaluate)
            EvaluateSurvivors(reason);
    }

    private void EvaluateSurvivors(EliminationReason lastEliminationReason)
    {
        if (Status != MatchStatus.Running)
            return;

        if (configuration.GameMode == GameMode.FreeForAll)
        {
            var living = players.Values.Where(p => p.IsAlive).ToArray();
            if (living.Length == 1)
                Finish(living[0].Participant.PlayerId, null,
                    lastEliminationReason == EliminationReason.IdleTimeout
                        ? MatchEndReason.IdleElimination
                        : MatchEndReason.LastSurvivor);
            else if (living.Length == 0)
                FinishByTieBreak(lastEliminationReason == EliminationReason.IdleTimeout
                    ? MatchEndReason.IdleElimination
                    : MatchEndReason.LastSurvivor);
            return;
        }

        var survivingTeams = players.Values
            .Where(p => p.IsAlive)
            .Select(p => p.Participant.TeamId!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (survivingTeams.Length == 1)
        {
            var teamId = survivingTeams[0];
            var winner = BestActivity(players.Values.Where(p => p.Participant.TeamId == teamId));
            Finish(winner.Participant.PlayerId, teamId,
                lastEliminationReason == EliminationReason.IdleTimeout
                    ? MatchEndReason.IdleElimination
                    : MatchEndReason.LastSurvivor);
        }
        else if (survivingTeams.Length == 0)
        {
            FinishByTieBreak(lastEliminationReason == EliminationReason.IdleTimeout
                ? MatchEndReason.IdleElimination
                : MatchEndReason.LastSurvivor);
        }
    }

    private void FinishByTieBreak(MatchEndReason reason)
    {
        if (configuration.IsSoloPractice)
        {
            Finish(null, null, reason);
        }
        else if (configuration.GameMode == GameMode.Teams)
        {
            var selected = BestActivity(players.Values);
            var teamId = selected.Participant.TeamId;
            var teamRepresentative = BestActivity(players.Values.Where(p => p.Participant.TeamId == teamId));
            Finish(teamRepresentative.Participant.PlayerId, teamId, reason);
        }
        else
        {
            var winner = BestActivity(players.Values);
            Finish(winner.Participant.PlayerId, null, reason);
        }
    }

    private static PlayerState BestActivity(IEnumerable<PlayerState> candidates) =>
        candidates.OrderByDescending(p => p.LastActivitySequence)
            .ThenBy(p => p.Participant.PlayerId, StringComparer.Ordinal)
            .First();

    private void Finish(string? winnerId, string? winningTeamId, MatchEndReason reason)
    {
        if (Status != MatchStatus.Running)
            return;
        Status = MatchStatus.Finished;
        projectiles.Clear();
        Outcome = new MatchOutcome(winnerId, winningTeamId, reason, elapsed, SnapshotEliminations());
        version++;
    }

    private IReadOnlyList<EliminationEvent> SnapshotEliminations() =>
        Array.AsReadOnly(eliminations.ToArray());

    private static bool TrySegmentEntry(
        WorldPosition start,
        WorldPosition end,
        double minX,
        double minY,
        double maxX,
        double maxY,
        out double entry)
    {
        var lower = 0d;
        var upper = 1d;
        if (!Clip(start.X, end.X - start.X, minX, maxX, ref lower, ref upper) ||
            !Clip(start.Y, end.Y - start.Y, minY, maxY, ref lower, ref upper))
        {
            entry = 0;
            return false;
        }

        entry = lower;
        return true;
    }

    private static bool Clip(double origin, double delta, double minimum, double maximum, ref double lower, ref double upper)
    {
        if (Math.Abs(delta) < 1e-12)
            return origin >= minimum && origin <= maximum;

        var first = (minimum - origin) / delta;
        var second = (maximum - origin) / delta;
        if (first > second)
            (first, second) = (second, first);
        lower = Math.Max(lower, first);
        upper = Math.Min(upper, second);
        return lower <= upper;
    }

    private double? GetArenaExitTime(WorldPosition start, WorldPosition end)
    {
        var times = new List<double>(2);
        if (end.X < 0 && end.X != start.X)
            times.Add((0 - start.X) / (end.X - start.X));
        else if (end.X > map.Width && end.X != start.X)
            times.Add((map.Width - start.X) / (end.X - start.X));
        if (end.Y < 0 && end.Y != start.Y)
            times.Add((0 - start.Y) / (end.Y - start.Y));
        else if (end.Y > map.Height && end.Y != start.Y)
            times.Add((map.Height - start.Y) / (end.Y - start.Y));
        return times.Count == 0 ? null : times.Min();
    }

    private bool IsOnCooldown(TimeSpan? lastActionAt, TimeSpan cooldown) =>
        lastActionAt is { } lastAction && elapsed - lastAction < cooldown;

    private sealed class PlayerState(MatchParticipant participant, GridPosition position)
    {
        public MatchParticipant Participant { get; } = participant;
        public GridPosition Position { get; set; } = position;
        public Direction Facing { get; set; } = Direction.Up;
        public bool IsAlive { get; set; } = true;
        public EliminationReason? EliminationReason { get; set; }
        public int ShotsFired { get; set; }
        public int Hits { get; set; }
        public int HitsReceived { get; set; }
        public int QualifyingActionCount { get; set; }
        public TimeSpan? LastMoveAt { get; set; }
        public TimeSpan? LastRotationAt { get; set; }
        public TimeSpan? LastShotAt { get; set; }
        public TimeSpan LastQualifyingActionAt { get; set; }
        public TimeSpan JoinedAt { get; set; }
        public TimeSpan SurvivalDuration { get; set; }
        public long LastActivitySequence { get; set; }
    }

    private sealed class ProjectileState(
        long id,
        string ownerPlayerId,
        WorldPosition position,
        Direction direction,
        double speed)
    {
        public long Id { get; } = id;
        public string OwnerPlayerId { get; } = ownerPlayerId;
        public WorldPosition Position { get; set; } = position;
        public Direction Direction { get; } = direction;
        public double Speed { get; } = speed;
    }

    private readonly record struct Collision(double Time, int Priority, PlayerState? Player, GridPosition Obstacle);
}
