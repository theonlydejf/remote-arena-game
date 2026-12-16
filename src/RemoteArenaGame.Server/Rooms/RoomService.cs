using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RemoteArenaGame.Core;
using RemoteArenaGame.Server.Persistence;

namespace RemoteArenaGame.Server.Rooms;

public sealed class RoomService(
    IDbContextFactory<ArenaDbContext> contextFactory,
    ILogger<RoomService> logger)
{
    private const string JoinCodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private readonly ConcurrentDictionary<string, RoomRuntime> rooms = new(StringComparer.Ordinal);

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var storedRooms = await db.Rooms.Include(r => r.Members).ToListAsync(cancellationToken);
        foreach (var room in storedRooms)
        {
            if (room.Status == "Running")
            {
                room.Status = "Finished";
                var unfinished = await db.Matches
                    .Where(m => m.RoomId == room.Id && m.CompletedAt == null)
                    .OrderByDescending(m => m.StartedAt)
                    .FirstOrDefaultAsync(cancellationToken);
                if (unfinished is not null)
                {
                    unfinished.CompletedAt = DateTimeOffset.UtcNow;
                    unfinished.EndReason = MatchEndReason.AdministrativeTermination.ToString();
                }
            }

            rooms[room.Id] = CreateRuntime(room);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<RoomView> CreateRoomAsync(
        string hostStudentId,
        CreateRoomRequest request,
        CancellationToken cancellationToken)
    {
        ValidateDisplayName(request.DisplayName);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 80)
            throw new RoomOperationException(400, "invalid_room_name", "Room name must be between 1 and 80 characters.");

        var configuration = request.Configuration ?? new MatchConfiguration();
        configuration.Validate();
        var mapDefinition = request.Map ?? MapDefinition.Default();
        var map = mapDefinition.ToMap();
        if (map.SpawnPoints.Count < configuration.MaximumPlayers)
            throw new RoomOperationException(400, "insufficient_spawns", "The map must have enough unique spawns for the configured player limit.");
        ValidateTeamId(request.TeamId);

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Rooms.CountAsync(r => r.Status == "Waiting" || r.Status == "Running", cancellationToken) >= 100)
            throw new RoomOperationException(429, "room_limit_reached", "The server has reached its active room limit.");
        if (!await db.Students.AnyAsync(s => s.Id == hostStudentId, cancellationToken))
            throw new RoomOperationException(401, "invalid_student", "The authenticated student is no longer available.");

        string joinCode;
        var attempts = 0;
        do
        {
            joinCode = CreateJoinCode();
            attempts++;
            if (attempts > 20)
                throw new InvalidOperationException("Could not allocate a unique room join code.");
        }
        while (await db.Rooms.AnyAsync(r => r.JoinCode == joinCode, cancellationToken));

        var record = new RoomRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            JoinCode = joinCode,
            HostStudentId = hostStudentId,
            Name = request.Name.Trim(),
            Status = "Waiting",
            ConfigurationJson = JsonSerializer.Serialize(configuration, JsonOptions),
            MapJson = JsonSerializer.Serialize(mapDefinition, JsonOptions),
            Members =
            [
                new RoomMembershipRecord
                {
                    StudentId = hostStudentId,
                    DisplayName = request.DisplayName.Trim(),
                    TeamId = request.TeamId?.Trim()
                }
            ]
        };
        db.Rooms.Add(record);
        await db.SaveChangesAsync(cancellationToken);

        var runtime = CreateRuntime(record);
        rooms[record.Id] = runtime;
        return CreateRoomView(runtime);
    }

    public async Task<RoomView> JoinRoomAsync(
        string studentId,
        JoinRoomRequest request,
        CancellationToken cancellationToken)
    {
        ValidateDisplayName(request.DisplayName);
        ValidateTeamId(request.TeamId);
        if (string.IsNullOrWhiteSpace(request.JoinCode) || request.JoinCode.Length > 12)
            throw new RoomOperationException(404, "room_not_found", "No room matches that join code.");

        var code = request.JoinCode.Trim().ToUpperInvariant();
        await using var lookup = await contextFactory.CreateDbContextAsync(cancellationToken);
        var id = await lookup.Rooms.Where(r => r.JoinCode == code).Select(r => r.Id).SingleOrDefaultAsync(cancellationToken);
        if (id is null)
            throw new RoomOperationException(404, "room_not_found", "No room matches that join code.");
        var runtime = await GetRuntimeAsync(id, cancellationToken);

        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            if (runtime.Record.Status == "Running")
                throw new RoomOperationException(409, "match_running", "This match has already started. Join the next round or spectate.");

            var existing = runtime.Record.Members.SingleOrDefault(m => m.StudentId == studentId);
            if (existing is not null)
            {
                var updatedDisplayName = request.DisplayName.Trim();
                var updatedTeamId = request.TeamId is not null ? request.TeamId.Trim() : existing.TeamId;
                await using var updateDb = await contextFactory.CreateDbContextAsync(cancellationToken);
                await updateDb.RoomMemberships
                    .Where(m => m.RoomId == id && m.StudentId == studentId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(m => m.DisplayName, updatedDisplayName)
                        .SetProperty(m => m.TeamId, updatedTeamId), cancellationToken);
                existing.DisplayName = updatedDisplayName;
                existing.TeamId = updatedTeamId;
                return CreateRoomView(runtime);
            }

            var config = DeserializeConfiguration(runtime.Record.ConfigurationJson);
            if (runtime.Record.Members.Count >= config.MaximumPlayers)
                throw new RoomOperationException(409, "room_full", "This room has reached its player limit.");

            var membership = new RoomMembershipRecord
            {
                RoomId = id,
                StudentId = studentId,
                DisplayName = request.DisplayName.Trim(),
                TeamId = request.TeamId?.Trim()
            };
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            db.RoomMemberships.Add(membership);
            await db.SaveChangesAsync(cancellationToken);
            runtime.Record.Members.Add(membership);
            return CreateRoomView(runtime);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public async Task<RoomView> GetRoomAsync(string roomId, CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            return CreateRoomView(runtime);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public async Task<MapDefinition> GetMapAsync(string roomId, CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            return MapDefinition.FromMap(runtime.Map);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public async Task<RoomView?> GetRoomByJoinCodeAsync(
        string joinCode,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var roomId = await db.Rooms
            .Where(room => room.JoinCode == joinCode.Trim().ToUpperInvariant())
            .Select(room => room.Id)
            .SingleOrDefaultAsync(cancellationToken);
        return roomId is null ? null : await GetRoomAsync(roomId, cancellationToken);
    }

    public async Task<RoomStateView> GetStateAsync(string roomId, CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            return new RoomStateView(
                CreateRoomView(runtime),
                runtime.Match?.GetSnapshot(),
                DateTimeOffset.UtcNow);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public IReadOnlyList<string> GetRunningRoomIds() =>
        rooms.Values
            .Where(runtime => runtime.Record.Status == "Running")
            .Select(runtime => runtime.Record.Id)
            .OrderBy(roomId => roomId, StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<string> GetBroadcastRoomIds()
    {
        var ids = new List<string>();
        foreach (var runtime in rooms.Values)
        {
            if (runtime.Record.Status == "Running" ||
                (runtime.Record.Status == "Finished" && runtime.FinalSnapshotPending))
                ids.Add(runtime.Record.Id);
        }
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    public void MarkFinalSnapshotBroadcast(string roomId)
    {
        if (rooms.TryGetValue(roomId, out var runtime))
            runtime.FinalSnapshotPending = false;
    }

    public async Task<RoomView> UpdateTeamsAsync(
        string roomId,
        string studentId,
        AssignTeamsRequest request,
        CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            EnsureHost(runtime, studentId);
            EnsureEditable(runtime);
            if (request.Teams is null)
                throw new RoomOperationException(400, "invalid_teams", "Provide exactly one team assignment for every room member.");
            var members = runtime.Record.Members;
            if (request.Teams.Count != members.Count ||
                members.Any(member => !request.Teams.ContainsKey(member.StudentId)))
                throw new RoomOperationException(400, "invalid_teams", "Provide exactly one team assignment for every room member.");

            var trimmedTeams = new Dictionary<string, string>(members.Count, StringComparer.Ordinal);
            var distinctTeams = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in members)
            {
                var teamId = request.Teams[member.StudentId];
                if (string.IsNullOrWhiteSpace(teamId))
                    throw new RoomOperationException(400, "invalid_team_id", "Team IDs must contain 1–32 printable characters.");
                ValidateTeamId(teamId);
                var trimmed = teamId.Trim();
                trimmedTeams[member.StudentId] = trimmed;
                distinctTeams.Add(trimmed);
            }
            if (distinctTeams.Count < 2)
                throw new RoomOperationException(400, "insufficient_teams", "A team match requires at least two teams.");

            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var storedMembers = await db.RoomMemberships
                .Where(m => m.RoomId == roomId)
                .ToListAsync(cancellationToken);
            foreach (var stored in storedMembers)
            {
                if (trimmedTeams.TryGetValue(stored.StudentId, out var newTeam))
                    stored.TeamId = newTeam;
            }
            await db.SaveChangesAsync(cancellationToken);
            foreach (var member in members)
                member.TeamId = trimmedTeams[member.StudentId];
            return CreateRoomView(runtime);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public async Task<RoomView> UpdateSettingsAsync(
        string roomId,
        string studentId,
        UpdateRoomSettingsRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Configuration is null)
            throw new RoomOperationException(400, "invalid_configuration", "Match configuration is required.");
        request.Configuration.Validate();
        var map = request.Map?.ToMap();
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            EnsureHost(runtime, studentId);
            EnsureEditable(runtime);
            if (runtime.Record.Members.Count > request.Configuration.MaximumPlayers)
                throw new RoomOperationException(400, "player_limit_too_low", "The new maximum is below the current number of room members.");
            var selectedMap = map ?? runtime.Map;
            if (selectedMap.SpawnPoints.Count < request.Configuration.MaximumPlayers)
                throw new RoomOperationException(400, "insufficient_spawns", "The map must have enough unique spawns for the configured player limit.");

            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var stored = await db.Rooms.SingleAsync(r => r.Id == roomId, cancellationToken);
            stored.ConfigurationJson = JsonSerializer.Serialize(request.Configuration, JsonOptions);
            stored.MapJson = JsonSerializer.Serialize(MapDefinition.FromMap(selectedMap), JsonOptions);
            await db.SaveChangesAsync(cancellationToken);
            runtime.Record.ConfigurationJson = stored.ConfigurationJson;
            runtime.Record.MapJson = stored.MapJson;
            runtime.Configuration = request.Configuration;
            runtime.Map = selectedMap;
            return CreateRoomView(runtime);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public async Task<RoomView> StartMatchAsync(
        string roomId,
        string studentId,
        CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            EnsureHost(runtime, studentId);
            EnsureEditable(runtime);
            if (runtime.Record.Members.Count < 2)
                throw new RoomOperationException(409, "not_enough_players", "At least two students must join before starting.");
            if (runtime.Record.Members.Count > runtime.Configuration.MaximumPlayers)
                throw new RoomOperationException(409, "room_full", "The room exceeds the configured player limit.");
            if (!runtime.Map.CanFitPlayers(runtime.Record.Members.Count))
                throw new RoomOperationException(409, "insufficient_spawns", "The selected map has too few spawn points.");
            if (runtime.Configuration.GameMode == GameMode.Teams &&
                (runtime.Record.Members.Any(m => string.IsNullOrWhiteSpace(m.TeamId)) ||
                 runtime.Record.Members.Select(m => m.TeamId).Distinct(StringComparer.Ordinal).Count() < 2))
                throw new RoomOperationException(409, "teams_not_assigned", "Assign at least two teams before starting a team match.");

            var participants = runtime.Record.Members.Select(m =>
                new MatchParticipant(m.StudentId, m.DisplayName, m.TeamId)).ToArray();
            var match = new ArenaMatch(runtime.Map, runtime.Configuration, participants);
            match.Start();
            var matchRecord = new MatchRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                RoomId = roomId,
                StartedAt = DateTimeOffset.UtcNow,
                ConfigurationJson = JsonSerializer.Serialize(runtime.Configuration, JsonOptions),
                Participants = runtime.Record.Members.Select(m => new MatchParticipantRecord
                {
                    StudentId = m.StudentId,
                    DisplayName = m.DisplayName,
                    TeamId = m.TeamId
                }).ToList()
            };

            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var storedRoom = await db.Rooms.SingleAsync(r => r.Id == roomId, cancellationToken);
            storedRoom.Status = "Running";
            db.Matches.Add(matchRecord);
            await db.SaveChangesAsync(cancellationToken);

            runtime.Record.Status = "Running";
            runtime.Match = match;
            runtime.ActiveMatch = matchRecord;
            runtime.MatchPersisted = false;
            runtime.FinalSnapshotPending = false;
            return CreateRoomView(runtime);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public Task<ActionResult> MoveAsync(string roomId, string studentId, Direction direction, string commandId, CancellationToken cancellationToken) =>
        ExecuteActionAsync(roomId, studentId,
            match => match.Move(studentId, direction.ToGridOffset(), commandId), cancellationToken);

    public Task<ActionResult> RotateAsync(string roomId, string studentId, Direction direction, string commandId, CancellationToken cancellationToken) =>
        ExecuteActionAsync(roomId, studentId,
            match => match.Rotate(studentId, direction, commandId), cancellationToken);

    public Task<ActionResult> ShootAsync(string roomId, string studentId, string commandId, CancellationToken cancellationToken) =>
        ExecuteActionAsync(roomId, studentId,
            match => match.Shoot(studentId, commandId), cancellationToken);

    public async Task AdvanceAllAsync(TimeSpan delta, CancellationToken cancellationToken)
    {
        foreach (var runtime in rooms.Values.OrderBy(r => r.Record.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await EnterRoomAsync(runtime, cancellationToken);
                try
                {
                    if (runtime.Match is null)
                        continue;
                    if (runtime.Match.Status == MatchStatus.Running)
                        runtime.Match.Advance(delta);
                    if (runtime.Match.Status == MatchStatus.Finished && !runtime.MatchPersisted)
                        await PersistCompletedMatchAsync(runtime, cancellationToken);
                }
                finally
                {
                    runtime.Gate.Release();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Simulation advance failed for room {RoomId}", runtime.Record.Id);
            }
        }
    }

    private async Task<ActionResult> ExecuteActionAsync(
        string roomId,
        string studentId,
        Func<ArenaMatch, ActionResult> action,
        CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            if (runtime.Match is null || !runtime.Record.Members.Any(m => m.StudentId == studentId))
                throw new RoomOperationException(409, "agent_unavailable", "The student does not have an agent in this match.");
            if (runtime.Match.Status != MatchStatus.Running)
                return ActionResult.Rejected(ActionFailureReason.MatchNotRunning);
            return action(runtime.Match);
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    private async Task PersistCompletedMatchAsync(RoomRuntime runtime, CancellationToken cancellationToken)
    {
        var snapshot = runtime.Match!.GetSnapshot();
        var outcome = snapshot.Outcome ?? throw new InvalidOperationException("Finished match has no outcome.");
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var match = await db.Matches.Include(m => m.Participants)
            .SingleAsync(m => m.Id == runtime.ActiveMatch!.Id, cancellationToken);
        var room = await db.Rooms.SingleAsync(r => r.Id == runtime.Record.Id, cancellationToken);
        var eliminations = outcome.Eliminations.ToDictionary(e => e.PlayerId, StringComparer.Ordinal);
        foreach (var player in snapshot.Players)
        {
            var stored = match.Participants.Single(p => p.StudentId == player.Id);
            stored.ShotsFired = player.ShotsFired;
            stored.Hits = player.Hits;
            stored.QualifyingActions = player.QualifyingActionCount;
            stored.EliminationReason = player.EliminationReason?.ToString();
            stored.SurvivalTicks = eliminations.TryGetValue(player.Id, out var elimination)
                ? elimination.At.Ticks
                : outcome.Duration.Ticks;
            stored.EliminationOrder = eliminations.TryGetValue(player.Id, out elimination)
                ? elimination.Order
                : 0;
        }

        match.CompletedAt = DateTimeOffset.UtcNow;
        match.DurationTicks = outcome.Duration.Ticks;
        match.WinnerStudentId = outcome.WinnerPlayerId;
        match.WinningTeamId = outcome.WinningTeamId;
        match.EndReason = outcome.Reason.ToString();
        room.Status = "Finished";
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        runtime.Record.Status = "Finished";
        runtime.MatchPersisted = true;
        runtime.FinalSnapshotPending = true;
    }

    private async Task<RoomRuntime> GetRuntimeAsync(string roomId, CancellationToken cancellationToken)
    {
        if (rooms.TryGetValue(roomId, out var existing))
            return existing;

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var record = await db.Rooms.Include(r => r.Members)
            .SingleOrDefaultAsync(r => r.Id == roomId, cancellationToken);
        if (record is null)
            throw new RoomOperationException(404, "room_not_found", "No room matches that ID.");
        if (record.Status == "Running")
            throw new RoomOperationException(503, "room_recovery_pending", "This match was interrupted by a server restart.");

        return rooms.GetOrAdd(roomId, _ => CreateRuntime(record));
    }

    private static RoomRuntime CreateRuntime(RoomRecord record) =>
        new(record, DeserializeConfiguration(record.ConfigurationJson),
            (JsonSerializer.Deserialize<MapDefinition>(record.MapJson, JsonOptions)
             ?? throw new InvalidOperationException("Stored room map is invalid.")).ToMap());

    private static async Task EnterRoomAsync(RoomRuntime runtime, CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref runtime.PendingRequests) > 64)
        {
            Interlocked.Decrement(ref runtime.PendingRequests);
            throw new RoomOperationException(429, "room_busy", "This room is processing too many requests. Retry shortly.");
        }

        try
        {
            await runtime.Gate.WaitAsync(cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref runtime.PendingRequests);
        }
    }

    private static RoomView CreateRoomView(RoomRuntime runtime) =>
        new(
            runtime.Record.Id,
            runtime.Record.JoinCode,
            runtime.Record.Name,
            runtime.Record.HostStudentId,
            runtime.Record.Status,
            runtime.Configuration,
            Array.AsReadOnly(runtime.Record.Members
                .OrderBy(m => m.JoinedAt)
                .ThenBy(m => m.StudentId, StringComparer.Ordinal)
                .Select(m => new RoomPlayerView(
                    m.StudentId,
                    m.DisplayName,
                    m.TeamId,
                    m.StudentId == runtime.Record.HostStudentId))
                .ToArray()),
            runtime.ActiveMatch?.Id);

    private static MatchConfiguration DeserializeConfiguration(string json) =>
        JsonSerializer.Deserialize<MatchConfiguration>(json, JsonOptions)
        ?? throw new InvalidOperationException("Stored room configuration is invalid.");

    private static void EnsureHost(RoomRuntime runtime, string studentId)
    {
        if (runtime.Record.HostStudentId != studentId)
            throw new RoomOperationException(403, "host_required", "Only the room host can perform this operation.");
    }

    private static void EnsureEditable(RoomRuntime runtime)
    {
        if (runtime.Record.Status is not ("Waiting" or "Finished"))
            throw new RoomOperationException(409, "match_running", "Room settings cannot change during a match.");
    }

    private static void ValidateDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName) ||
            displayName.Trim().Length > 32 ||
            displayName.Any(char.IsControl))
            throw new RoomOperationException(400, "invalid_display_name", "Display name must contain 1–32 printable characters.");
    }

    private static void ValidateTeamId(string? teamId)
    {
        if (teamId is not null &&
            (string.IsNullOrWhiteSpace(teamId) || teamId.Trim().Length > 32 || teamId.Any(char.IsControl)))
            throw new RoomOperationException(400, "invalid_team_id", "Team IDs must contain 1–32 printable characters.");
    }

    private static string CreateJoinCode()
    {
        Span<char> chars = stackalloc char[6];
        for (var index = 0; index < chars.Length; index++)
            chars[index] = JoinCodeAlphabet[RandomNumberGenerator.GetInt32(JoinCodeAlphabet.Length)];
        return new string(chars);
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class RoomRuntime(RoomRecord record, MatchConfiguration configuration, ArenaMap map)
    {
        public RoomRecord Record { get; } = record;
        public MatchConfiguration Configuration { get; set; } = configuration;
        public ArenaMap Map { get; set; } = map;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int PendingRequests;
        public ArenaMatch? Match { get; set; }
        public MatchRecord? ActiveMatch { get; set; }
        public bool MatchPersisted { get; set; }
        public bool FinalSnapshotPending { get; set; }
    }
}
