using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RemoteArenaGame.Core;
using RemoteArenaGame.Server;
using RemoteArenaGame.Server.Persistence;
using RemoteArenaGame.Server.Rooms;
using RemoteArenaGame.Server.Security;

namespace RemoteArenaGame.Core.Tests;

public sealed class RoomServiceTests
{
    [Fact]
    public async Task Student_codes_are_hashed_revoke_and_replace_invalidate_sessions()
    {
        await using var fixture = await Fixture.CreateAsync();
        var issued = await fixture.Identity.CreateCodeAsync("Learner", CancellationToken.None);
        var authenticated = await fixture.Identity.AuthenticateAsync(issued.Code, CancellationToken.None);

        Assert.NotNull(authenticated);
        Assert.True(fixture.Identity.TryResolve(authenticated.Value.Token, out var studentId));
        Assert.Equal(issued.StudentId, studentId);
        await using (var db = await fixture.ContextFactory.CreateDbContextAsync())
        {
            var credential = await db.StudentCredentials.SingleAsync();
            Assert.NotEqual(issued.Code, credential.CodeHash);
            Assert.Equal(64, credential.CodeHash.Length);
        }

        var replacement = await fixture.Identity.ReplaceCodeAsync(issued.StudentId, CancellationToken.None);
        Assert.False(fixture.Identity.TryResolve(authenticated.Value.Token, out _));
        Assert.Null(await fixture.Identity.AuthenticateAsync(issued.Code, CancellationToken.None));
        Assert.NotNull(await fixture.Identity.AuthenticateAsync(replacement, CancellationToken.None));
        Assert.True(await fixture.Identity.RevokeAsync(issued.StudentId, CancellationToken.None));
        Assert.Null(await fixture.Identity.AuthenticateAsync(replacement, CancellationToken.None));
    }

    [Fact]
    public async Task Room_join_is_idempotent_host_is_authorized_and_completed_match_persists()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Test room",
            "Host name",
            new MatchConfiguration
            {
                MaximumPlayers = 2,
                MovementCooldown = TimeSpan.Zero,
                RotationCooldown = TimeSpan.Zero,
                ShootingCooldown = TimeSpan.Zero,
                IdleTimeout = TimeSpan.FromSeconds(10),
                ProjectileSpeed = 5
            },
            new MapDefinition(8, 6, [], [new GridPosition(1, 1), new GridPosition(2, 1)])), CancellationToken.None);

        var joined = await fixture.Rooms.JoinRoomAsync(
            guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest name"), CancellationToken.None);
        var reconnected = await fixture.Rooms.JoinRoomAsync(
            guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest again"), CancellationToken.None);
        Assert.Equal(2, reconnected.Players.Count);
        Assert.Equal("Guest again", reconnected.Players.Single(p => p.StudentId == guest.StudentId).DisplayName);

        var forbidden = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.StartMatchAsync(room.RoomId, guest.StudentId, CancellationToken.None));
        Assert.Equal(403, forbidden.StatusCode);

        await fixture.Rooms.StartMatchAsync(room.RoomId, host.StudentId, CancellationToken.None);
        var beforeShot = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        var hostPosition = beforeShot.State!.Players.Single(player => player.Id == host.StudentId).Position;
        var guestPosition = beforeShot.State.Players.Single(player => player.Id == guest.StudentId).Position;
        var facing = hostPosition.X < guestPosition.X ? Direction.Right : Direction.Left;
        Assert.True((await fixture.Rooms.RotateAsync(
            room.RoomId, host.StudentId, facing, "rotate-1", CancellationToken.None)).Success);
        Assert.True((await fixture.Rooms.ShootAsync(
            room.RoomId, host.StudentId, "shoot-1", CancellationToken.None)).Success);
        Assert.True((await fixture.Rooms.ShootAsync(
            room.RoomId, host.StudentId, "shoot-1", CancellationToken.None)).Success);
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.FromSeconds(1), CancellationToken.None);

        var finalState = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal("Finished", finalState.Room.Status);
        Assert.Equal(MatchStatus.Finished, finalState.State!.Status);
        Assert.Equal(host.StudentId, finalState.State.Outcome!.WinnerPlayerId);
        Assert.NotEqual(default, finalState.ServerTimestamp);

        await using var db = await fixture.ContextFactory.CreateDbContextAsync();
        var storedMatch = await db.Matches.Include(match => match.Participants).SingleAsync();
        Assert.NotNull(storedMatch.CompletedAt);
        Assert.Equal(MatchEndReason.LastSurvivor.ToString(), storedMatch.EndReason);
        Assert.Equal(1, storedMatch.Participants.Single(player => player.StudentId == host.StudentId).ShotsFired);
        Assert.Equal(EliminationReason.ProjectileHit.ToString(),
            storedMatch.Participants.Single(player => player.StudentId == guest.StudentId).EliminationReason);
        Assert.True(joined.RoomId == room.RoomId);
    }

    [Fact]
    public async Task Joining_a_running_room_is_rejected()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Test",
            "Host",
            new MatchConfiguration { MaximumPlayers = 2 },
            new MapDefinition(8, 6, [], [new GridPosition(1, 1), new GridPosition(6, 4)])), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(
            guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest"), CancellationToken.None);
        await fixture.Rooms.StartMatchAsync(room.RoomId, host.StudentId, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.JoinRoomAsync(
                host.StudentId, new JoinRoomRequest(room.JoinCode, "Host"), CancellationToken.None));

        Assert.Equal("match_running", exception.Code);
    }

    [Fact]
    public async Task Trimmed_student_code_authenticates_and_db_revocation_invalidates_active_session()
    {
        await using var fixture = await Fixture.CreateAsync();
        var issued = await fixture.Identity.CreateCodeAsync("Learner", CancellationToken.None);
        var authenticated = await fixture.Identity.AuthenticateAsync($"  {issued.Code}  ", CancellationToken.None);

        Assert.NotNull(authenticated);
        var active = await fixture.Identity.ResolveActiveAsync(authenticated.Value.Token, CancellationToken.None);
        Assert.Equal(issued.StudentId, active);

        await using (var db = await fixture.ContextFactory.CreateDbContextAsync())
        {
            var credential = await db.StudentCredentials.SingleAsync();
            credential.RevokedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        var revoked = await fixture.Identity.ResolveActiveAsync(authenticated.Value.Token, CancellationToken.None);
        Assert.Null(revoked);
    }

    [Fact]
    public async Task Team_validation_rejects_untrimmed_duplicates_and_blank_team_ids()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Team room", "Host"), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(
            guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest"), CancellationToken.None);

        var duplicate = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.UpdateTeamsAsync(room.RoomId, host.StudentId,
                new AssignTeamsRequest(new Dictionary<string, string>
                {
                    [host.StudentId] = "A",
                    [guest.StudentId] = " A "
                }), CancellationToken.None));
        Assert.Equal(400, duplicate.StatusCode);

        var blank = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.UpdateTeamsAsync(room.RoomId, host.StudentId,
                new AssignTeamsRequest(new Dictionary<string, string>
                {
                    [host.StudentId] = "A",
                    [guest.StudentId] = "   "
                }), CancellationToken.None));
        Assert.Equal(400, blank.StatusCode);
    }

    [Fact]
    public async Task Newly_joined_player_between_rounds_receives_match_not_running_and_finished_room_is_broadcast()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var latecomer = await fixture.Identity.CreateCodeAsync("Late", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Test room",
            "Host",
            new MatchConfiguration
            {
                MaximumPlayers = 4,
                MovementCooldown = TimeSpan.Zero,
                RotationCooldown = TimeSpan.Zero,
                ShootingCooldown = TimeSpan.Zero,
                IdleTimeout = TimeSpan.FromSeconds(1)
            },
            new MapDefinition(8, 6, [], [
                new GridPosition(1, 1),
                new GridPosition(2, 1),
                new GridPosition(3, 1),
                new GridPosition(4, 1)
            ])), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(
            guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest"), CancellationToken.None);
        await fixture.Rooms.StartMatchAsync(room.RoomId, host.StudentId, CancellationToken.None);
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.FromSeconds(2), CancellationToken.None);

        Assert.Contains(room.RoomId, fixture.Rooms.GetBroadcastRoomIds());
        fixture.Rooms.MarkFinalSnapshotBroadcast(room.RoomId);
        Assert.DoesNotContain(room.RoomId, fixture.Rooms.GetBroadcastRoomIds());

        await fixture.Rooms.JoinRoomAsync(
            latecomer.StudentId, new JoinRoomRequest(room.JoinCode, "Late"), CancellationToken.None);
        var actionResult = await fixture.Rooms.MoveAsync(
            room.RoomId, latecomer.StudentId, Direction.Up, "late-move-1", CancellationToken.None);
        Assert.False(actionResult.Success);
        Assert.Equal(ActionFailureReason.MatchNotRunning, actionResult.FailureReason);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        private readonly DbContextOptions<ArenaDbContext> options;

        public IDbContextFactory<ArenaDbContext> ContextFactory { get; }
        public StudentIdentityService Identity { get; }
        public RoomService Rooms { get; }

        private Fixture(SqliteConnection connection)
        {
            this.connection = connection;
            options = new DbContextOptionsBuilder<ArenaDbContext>().UseSqlite(connection).Options;
            ContextFactory = new TestContextFactory(options);
            Identity = new StudentIdentityService(ContextFactory);
            Rooms = new RoomService(ContextFactory, NullLogger<RoomService>.Instance);
        }

        public static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var fixture = new Fixture(connection);
            await using var db = await fixture.ContextFactory.CreateDbContextAsync();
            await db.Database.MigrateAsync();
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            await connection.DisposeAsync();
        }

        private sealed class TestContextFactory(DbContextOptions<ArenaDbContext> options)
            : IDbContextFactory<ArenaDbContext>
        {
            public ArenaDbContext CreateDbContext() => new(options);

            public Task<ArenaDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(CreateDbContext());
            }
        }
    }
}
