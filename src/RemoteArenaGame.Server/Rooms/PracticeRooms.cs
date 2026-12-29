using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RemoteArenaGame.Core;

namespace RemoteArenaGame.Server.Rooms;

public sealed partial class RoomService
{
    // Serialize first opens from multiple tabs. A filtered unique index also protects the stored room.
    private readonly SemaphoreSlim practiceCreation = new(1, 1);

    public async Task<RoomView> OpenPracticeAsync(
        string studentId, string displayName, CancellationToken cancellationToken)
    {
        await practiceCreation.WaitAsync(cancellationToken);
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var id = await db.Rooms
                .Where(r => r.HostStudentId == studentId && r.PracticeLevel != null)
                .Select(r => r.Id).SingleOrDefaultAsync(cancellationToken);
            if (id is not null)
                return await GetRoomAsync(id, cancellationToken, studentId);

            const PracticeLevel level = PracticeLevel.FixedTarget;
            return await CreateRoomAsync(studentId, new CreateRoomRequest(
                "My practice", displayName, ArenaMatch.PracticeConfiguration, PracticeMap(level)),
                level, cancellationToken);
        }
        finally
        {
            practiceCreation.Release();
        }
    }

    public async Task<RoomStateView> SelectPracticeAsync(
        string roomId, string studentId, PracticeLevel level, CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(roomId, cancellationToken);
        await EnterRoomAsync(runtime, cancellationToken);
        try
        {
            EnsurePracticeOwner(runtime, studentId);
            EnsureEditable(runtime);
            if (runtime.CountdownStartedAt.HasValue)
                throw new RoomOperationException(409, "countdown_started", "Cancel the countdown before changing levels.");
            if (!Enum.IsDefined(level))
                throw new RoomOperationException(400, "invalid_level", "Choose an available practice level.");
            if (runtime.Record.PracticeLevel != level)
                await PreparePracticeAsync(runtime, level, cancellationToken);
            return new RoomStateView(CreateRoomView(runtime),
                runtime.Match?.GetSnapshot() ?? runtime.RestoredBoard, clock.GetUtcNow());
        }
        finally
        {
            runtime.Gate.Release();
        }
    }

    public async Task<IReadOnlyList<PracticeProgress>> GetPracticeProgressAsync(
        string studentId, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var wins = await db.Matches
            .Where(m => m.PracticeLevel != null && m.WinnerStudentId == studentId && m.CompletedAt != null)
            .GroupBy(m => m.PracticeLevel!.Value)
            .Select(g => new { Level = g.Key, Count = g.Count(), Best = g.Min(m => m.DurationTicks) })
            .ToListAsync(cancellationToken);
        return wins.Select(win => new PracticeProgress(
            win.Level, win.Count, TimeSpan.FromTicks(win.Best).TotalSeconds)).ToArray();
    }

    private async Task PreparePracticeAsync(RoomRuntime runtime, PracticeLevel level, CancellationToken cancellationToken)
    {
        // Choose once per attempt so the preview, SDK map and actual spawns always agree.
        var map = PracticeMap(level, runtime.Map.SpawnPoints[1]);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var stored = await db.Rooms.SingleAsync(r => r.Id == runtime.Record.Id, cancellationToken);
        stored.PracticeLevel = level;
        stored.MapJson = JsonSerializer.Serialize(map, JsonOptions);
        stored.Status = "Waiting";
        stored.PracticeResultJson = null;
        await db.SaveChangesAsync(cancellationToken);

        runtime.Record.PracticeLevel = level;
        runtime.Record.MapJson = stored.MapJson;
        runtime.Record.Status = stored.Status;
        runtime.Record.PracticeResultJson = null;
        runtime.Map = map.ToMap();
        runtime.Match = CreatePracticeMatch(runtime, level);
        runtime.RestoredBoard = null;
        runtime.ActiveMatch = null;
        ResetReadiness(runtime);
    }

    private static ArenaMatch CreatePracticeMatch(RoomRuntime runtime, PracticeLevel level)
    {
        var owner = runtime.Record.Members.Single();
        return ArenaMatch.CreatePractice(runtime.Map, new MatchParticipant(owner.StudentId, owner.DisplayName), level);
    }

    private static MapDefinition PracticeMap(PracticeLevel level, GridPosition? previous = null)
    {
        var student = new GridPosition(1, 5);
        var target = level switch
        {
            PracticeLevel.FixedTarget => new GridPosition(7, 2),
            PracticeLevel.Turret => new GridPosition(7, 5),
            PracticeLevel.Patrol or PracticeLevel.ShootingPatrol => new GridPosition(7, 1),
            PracticeLevel.RandomTarget => RandomTarget(),
            _ => throw new ArgumentOutOfRangeException(nameof(level))
        };
        return new MapDefinition(10, 10, [], [student, target]);

        GridPosition RandomTarget()
        {
            GridPosition position;
            do
            {
                position = new GridPosition(Random.Shared.Next(10), Random.Shared.Next(10));
            } while (position == student || position == previous);
            return position;
        }
    }

    private static RoomView CreateViewerRoom(RoomRuntime runtime, string? viewerId)
    {
        var room = CreateRoomView(runtime);
        return room.PracticeLevel.HasValue && viewerId != room.HostStudentId ? room with { JoinCode = "" } : room;
    }

    private static void EnsurePracticeOwner(RoomRuntime runtime, string studentId)
    {
        EnsureHost(runtime, studentId);
        if (!runtime.Record.PracticeLevel.HasValue)
            throw new RoomOperationException(409, "practice_required", "This action requires a personal practice room.");
    }

    private static void EnsureCustomRoom(RoomRuntime runtime)
    {
        if (runtime.Record.PracticeLevel.HasValue)
            throw new RoomOperationException(409, "fixed_practice_rules", "Practice levels have fixed maps and rules.");
    }
}
