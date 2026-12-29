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
        await fixture.Rooms.SetReadyAsync(room.RoomId, guest.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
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

        await fixture.Rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, guest.StudentId, true, CancellationToken.None);
        var betweenRounds = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal("Finished", betweenRounds.Room.Status);
        Assert.Equal(MatchStatus.Finished, betweenRounds.State!.Status);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        var nextRound = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal("Running", nextRound.Room.Status);
        Assert.Equal(MatchStatus.Running, nextRound.State!.Status);
        Assert.NotEqual(finalState.Room.ActiveMatchId, nextRound.Room.ActiveMatchId);
    }

    [Fact]
    public async Task Only_host_can_stop_a_running_match_and_players_can_start_another_round()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var first = await fixture.Identity.CreateCodeAsync("First", CancellationToken.None);
        var second = await fixture.Identity.CreateCodeAsync("Second", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Test room", Configuration: new MatchConfiguration { MaximumPlayers = 2 }, JoinAsPlayer: false),
            CancellationToken.None);
        var waiting = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.StopMatchAsync(room.RoomId, host.StudentId, CancellationToken.None));
        Assert.Equal(409, waiting.StatusCode);

        await fixture.Rooms.JoinRoomAsync(first.StudentId, new JoinRoomRequest(room.JoinCode, "First"), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(second.StudentId, new JoinRoomRequest(room.JoinCode, "Second"), CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, first.StudentId, true, CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, second.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);

        var forbidden = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.StopMatchAsync(room.RoomId, first.StudentId, CancellationToken.None));
        Assert.Equal(403, forbidden.StatusCode);
        Assert.Equal("Running", (await fixture.Rooms.GetRoomAsync(room.RoomId, CancellationToken.None)).Status);

        var stopped = await fixture.Rooms.StopMatchAsync(room.RoomId, host.StudentId, CancellationToken.None);
        Assert.Equal("Finished", stopped.Room.Status);
        Assert.Equal(MatchStatus.Finished, stopped.State!.Status);
        Assert.Equal(MatchEndReason.AdministrativeTermination, stopped.State.Outcome!.Reason);
        Assert.Null(stopped.State.Outcome.WinnerPlayerId);
        Assert.Null(stopped.State.Outcome.WinningTeamId);
        Assert.All(stopped.Room.Players, player => Assert.False(player.IsReady));
        await using (var db = await fixture.ContextFactory.CreateDbContextAsync())
        {
            var stored = await db.Matches.SingleAsync();
            Assert.NotNull(stored.CompletedAt);
            Assert.Equal(MatchEndReason.AdministrativeTermination.ToString(), stored.EndReason);
            Assert.Equal("Finished", (await db.Rooms.SingleAsync()).Status);
        }

        await fixture.Rooms.SetReadyAsync(room.RoomId, first.StudentId, true, CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, second.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        var next = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal("Running", next.Room.Status);
        Assert.NotEqual(stopped.Room.ActiveMatchId, next.Room.ActiveMatchId);
    }

    [Fact]
    public async Task Startup_recovers_an_interrupted_match_and_preserves_student_access()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Practice", "Host", new MatchConfiguration { MaximumPlayers = 1 }), CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.Equal("Running", (await fixture.Rooms.GetRoomAsync(room.RoomId, CancellationToken.None)).Status);

        var restartedRooms = new RoomService(fixture.ContextFactory, NullLogger<RoomService>.Instance);
        await restartedRooms.InitializeAsync(CancellationToken.None);

        Assert.Equal("Finished", (await restartedRooms.GetRoomAsync(room.RoomId, CancellationToken.None)).Status);
        await using var db = await fixture.ContextFactory.CreateDbContextAsync();
        Assert.Equal("Finished", (await db.Rooms.SingleAsync()).Status);
        var recoveredMatch = await db.Matches.SingleAsync();
        Assert.NotNull(recoveredMatch.CompletedAt);
        Assert.Equal(MatchEndReason.AdministrativeTermination.ToString(), recoveredMatch.EndReason);

        var restartedIdentity = new StudentIdentityService(fixture.ContextFactory);
        var authenticated = await restartedIdentity.AuthenticateAsync(host.Code, CancellationToken.None);
        Assert.NotNull(authenticated);
        Assert.Equal(host.StudentId, authenticated.Value.StudentId);
    }

    [Fact]
    public async Task Solo_practice_accepts_one_player_and_runs_until_the_time_limit_without_a_winner()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Practice", "Host",
            new MatchConfiguration { MaximumPlayers = 1, IdleTimeout = TimeSpan.FromSeconds(1), MatchTimeLimit = TimeSpan.FromSeconds(10) },
            new MapDefinition(8, 6, [], [new(1, 1)])), CancellationToken.None);

        var ready = await fixture.Rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        Assert.NotNull(ready.CountdownEndsAt);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        var state = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal(MatchStatus.Running, state.State!.Status);
        Assert.True(Assert.Single(state.State.Players).IsAlive);

        var occupied = await Assert.ThrowsAsync<RoomOperationException>(() => fixture.Rooms.JoinRoomAsync(
            guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest"), CancellationToken.None));
        Assert.Equal("room_full", occupied.Code);
        Assert.True((await fixture.Rooms.MoveAsync(room.RoomId, host.StudentId, Direction.Right, "move", CancellationToken.None)).Success);
        Assert.True((await fixture.Rooms.RotateAsync(room.RoomId, host.StudentId, Direction.Right, "rotate", CancellationToken.None)).Success);
        Assert.True((await fixture.Rooms.ShootAsync(room.RoomId, host.StudentId, "shoot", CancellationToken.None)).Success);

        await fixture.Rooms.AdvanceAllAsync(TimeSpan.FromSeconds(8), CancellationToken.None);
        var finished = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal(MatchStatus.Finished, finished.State!.Status);
        Assert.Equal(MatchEndReason.TimeLimit, finished.State.Outcome!.Reason);
        Assert.Null(finished.State.Outcome.WinnerPlayerId);
        Assert.Empty(finished.State.Outcome.Eliminations);
    }

    [Fact]
    public async Task Countdown_requires_all_ready_and_is_cancelled_by_unready_or_join()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var third = await fixture.Identity.CreateCodeAsync("Third", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Test",
            "Host",
            new MatchConfiguration { MaximumPlayers = 3 },
            new MapDefinition(8, 6, [], [new GridPosition(1, 1), new GridPosition(6, 4), new GridPosition(3, 3)])), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(
            guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest"), CancellationToken.None);
        var first = await fixture.Rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        Assert.Null(first.CountdownEndsAt);
        var ready = await fixture.Rooms.SetReadyAsync(room.RoomId, guest.StudentId, true, CancellationToken.None);
        Assert.Equal(fixture.Clock.GetUtcNow() + TimeSpan.FromSeconds(3), ready.CountdownEndsAt);
        fixture.Clock.Advance(TimeSpan.FromMilliseconds(2999));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.Equal("Waiting", (await fixture.Rooms.GetRoomAsync(room.RoomId, CancellationToken.None)).Status);

        var unready = await fixture.Rooms.SetReadyAsync(room.RoomId, guest.StudentId, false, CancellationToken.None);
        Assert.Null(unready.CountdownEndsAt);
        await fixture.Rooms.SetReadyAsync(room.RoomId, guest.StudentId, true, CancellationToken.None);
        var joined = await fixture.Rooms.JoinRoomAsync(
            third.StudentId, new JoinRoomRequest(room.JoinCode, "Third"), CancellationToken.None);
        Assert.Null(joined.CountdownEndsAt);
        Assert.False(joined.Players.Single(p => p.StudentId == third.StudentId).IsReady);
        fixture.Clock.Advance(TimeSpan.FromSeconds(4));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.Equal("Waiting", (await fixture.Rooms.GetRoomAsync(room.RoomId, CancellationToken.None)).Status);

        await fixture.Rooms.SetReadyAsync(room.RoomId, third.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromMilliseconds(2999));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.Equal("Waiting", (await fixture.Rooms.GetRoomAsync(room.RoomId, CancellationToken.None)).Status);
        fixture.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        var state = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal("Running", state.Room.Status);
        Assert.Equal(3, state.State!.Players.Count);
        Assert.All(state.Room.Players, p => Assert.False(p.IsReady));
    }

    [Fact]
    public async Task Running_match_allows_reconnect_and_late_join_and_persists_participant()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var late = await fixture.Identity.CreateCodeAsync("Late", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Test", "Host", new MatchConfiguration { MaximumPlayers = 3, IdleTimeout = TimeSpan.FromSeconds(20) },
            new MapDefinition(8, 6, [], [new(1, 1), new(6, 4), new(3, 3)])), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest"), CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, guest.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        var rejoined = await fixture.Rooms.JoinRoomAsync(host.StudentId, new JoinRoomRequest(room.JoinCode, "Host"), CancellationToken.None);
        Assert.Equal(2, rejoined.Players.Count);
        await fixture.Rooms.JoinRoomAsync(late.StudentId, new JoinRoomRequest(room.JoinCode, "Late"), CancellationToken.None);
        var running = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal(3, running.State!.Players.Count);
        Assert.Equal(3, running.State.Players.Select(p => p.Position).Distinct().Count());
        Assert.True((await fixture.Rooms.MoveAsync(room.RoomId, late.StudentId, Direction.Up, "late-move", CancellationToken.None)).Success);
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.FromSeconds(20), CancellationToken.None);
        var final = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal("Finished", final.Room.Status);
        await using var db = await fixture.ContextFactory.CreateDbContextAsync();
        var participant = await db.MatchParticipants.SingleAsync(p => p.StudentId == late.StudentId);
        Assert.Equal(TimeSpan.FromSeconds(20).Ticks, participant.SurvivalTicks);
    }

    [Fact]
    public async Task Settings_changes_clear_ready_and_only_members_can_confirm()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var outsider = await fixture.Identity.CreateCodeAsync("Outsider", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId,
            new CreateRoomRequest("Test", "Host"), CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        var denied = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.SetReadyAsync(room.RoomId, outsider.StudentId, true, CancellationToken.None));
        Assert.Equal("membership_required", denied.Code);
        var updated = await fixture.Rooms.UpdateSettingsAsync(room.RoomId, host.StudentId,
            new UpdateRoomSettingsRequest(room.Configuration), CancellationToken.None);
        Assert.False(updated.Players.Single().IsReady);
    }

    [Fact]
    public async Task Only_the_host_can_enable_tile_sharing_and_the_rule_survives_a_room_reload()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Teams", "Host", new MatchConfiguration { MaximumPlayers = 2, GameMode = GameMode.Teams },
            new MapDefinition(6, 6, [], [new(1, 1), new(2, 1)]), "A"), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest", "B"), CancellationToken.None);
        Assert.False(room.Configuration.AllowTileSharing);
        var settings = new UpdateRoomSettingsRequest(room.Configuration with { AllowTileSharing = true });
        var denied = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.UpdateSettingsAsync(room.RoomId, guest.StudentId, settings, CancellationToken.None));
        Assert.Equal(403, denied.StatusCode);
        await fixture.Rooms.UpdateSettingsAsync(room.RoomId, host.StudentId, settings, CancellationToken.None);

        var rooms = new RoomService(fixture.ContextFactory, NullLogger<RoomService>.Instance, fixture.Clock);
        await rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        await rooms.SetReadyAsync(room.RoomId, guest.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);
        var state = await rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.True(state.Room.Configuration.AllowTileSharing);
        var left = state.State!.Players.Single(p => p.Position.X == 1);
        Assert.True((await rooms.MoveAsync(room.RoomId, left.Id, Direction.Right, "share", CancellationToken.None)).Success);
        var shared = await rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.All(shared.State!.Players, p => Assert.Equal(new GridPosition(2, 1), p.Position));
    }

    [Fact]
    public async Task Late_team_player_must_select_an_existing_team_without_partial_membership()
    {
        await using var fixture = await Fixture.CreateAsync();
        var host = await fixture.Identity.CreateCodeAsync("Host", CancellationToken.None);
        var guest = await fixture.Identity.CreateCodeAsync("Guest", CancellationToken.None);
        var late = await fixture.Identity.CreateCodeAsync("Late", CancellationToken.None);
        var room = await fixture.Rooms.CreateRoomAsync(host.StudentId, new CreateRoomRequest(
            "Teams", "Host", new MatchConfiguration { MaximumPlayers = 3, GameMode = GameMode.Teams },
            new MapDefinition(8, 6, [], [new(1, 1), new(6, 4), new(3, 3)]), "A"), CancellationToken.None);
        await fixture.Rooms.JoinRoomAsync(guest.StudentId, new JoinRoomRequest(room.JoinCode, "Guest", "B"), CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, host.StudentId, true, CancellationToken.None);
        await fixture.Rooms.SetReadyAsync(room.RoomId, guest.StudentId, true, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await fixture.Rooms.AdvanceAllAsync(TimeSpan.Zero, CancellationToken.None);

        var error = await Assert.ThrowsAsync<RoomOperationException>(() =>
            fixture.Rooms.JoinRoomAsync(late.StudentId, new JoinRoomRequest(room.JoinCode, "Late", "C"), CancellationToken.None));
        Assert.Equal("cannot_join_match", error.Code);
        Assert.Equal(2, (await fixture.Rooms.GetRoomAsync(room.RoomId, CancellationToken.None)).Players.Count);
        await fixture.Rooms.JoinRoomAsync(late.StudentId, new JoinRoomRequest(room.JoinCode, "Late", "B"), CancellationToken.None);
        var state = await fixture.Rooms.GetStateAsync(room.RoomId, CancellationToken.None);
        Assert.Equal("B", state.State!.Players.Single(p => p.Id == late.StudentId).TeamId);
    }

    [Fact]
    public async Task Practice_room_is_permanent_and_only_the_owner_can_play_or_change_levels()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ct = CancellationToken.None;
        var owner = (await fixture.Identity.CreateCodeAsync("Alice", ct)).StudentId;
        var other = (await fixture.Identity.CreateCodeAsync("Bob", ct)).StudentId;
        var rooms = fixture.Rooms;
        var room = await rooms.OpenPracticeAsync(owner, "Alice", ct);
        var id = room.RoomId;
        Assert.Equal(room.JoinCode, (await rooms.OpenPracticeAsync(owner, "Alice", ct)).JoinCode);
        Assert.NotEqual(id, (await rooms.OpenPracticeAsync(other, "Bob", ct)).RoomId);
        Assert.Equal(id, (await rooms.JoinRoomAsync(owner, new(room.JoinCode, "Code"), ct)).RoomId);
        Assert.Null(await rooms.GetRoomByJoinCodeAsync(room.JoinCode, ct));
        Assert.Empty((await rooms.GetStateAsync(id, ct, other)).Room.JoinCode);
        Assert.Equal(room.JoinCode, (await rooms.GetStateAsync(id, ct, owner)).Room.JoinCode);
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.JoinRoomAsync(other, new(room.JoinCode, "Bob"), ct));
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.SelectPracticeAsync(id, other, PracticeLevel.Patrol, ct));
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.SetReadyAsync(id, other, true, ct));
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.UpdateSettingsAsync(id, owner, new(new()), ct));
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.UpdateTeamsAsync(id, owner, new(new Dictionary<string, string>()), ct));

        var preview = await rooms.SelectPracticeAsync(id, owner, PracticeLevel.RandomTarget, ct);
        var position = preview.State!.Players.Single(p => p.Id != owner).Position;
        Assert.Equal(MatchStatus.Waiting, preview.State.Status);
        Assert.NotEqual(new GridPosition(1, 5), position);
        var countdown = await rooms.StartMatchAsync(id, owner, ct);
        Assert.Equal(fixture.Clock.GetUtcNow().AddSeconds(3), countdown.CountdownEndsAt);
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.SelectPracticeAsync(id, owner, PracticeLevel.Patrol, ct));
        fixture.Clock.Advance(TimeSpan.FromSeconds(3));
        await rooms.AdvanceAllAsync(TimeSpan.Zero, ct);
        var running = await rooms.GetStateAsync(id, ct);
        Assert.Equal(MatchStatus.Running, running.State!.Status);
        Assert.Equal(position, running.State.Players.Single(p => p.Id != owner).Position);
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.ShootAsync(id, other, "shot", ct));
        await Assert.ThrowsAsync<RoomOperationException>(() => rooms.StopMatchAsync(id, other, ct));
        await rooms.SetReadyAsync(id, owner, true, ct, retryPractice: true);
        var retry = await rooms.GetStateAsync(id, ct);
        Assert.NotNull(retry.Room.CountdownEndsAt);
        Assert.NotEqual(position, retry.State!.Players.Single(p => p.Id != owner).Position);
        Assert.Null((await rooms.StopMatchAsync(id, owner, ct)).Room.CountdownEndsAt);
        Assert.Empty(await rooms.GetPracticeProgressAsync(owner, ct));
    }

    [Fact]
    public async Task Practice_wins_save_private_bests_and_restore_the_final_board_until_retry()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ct = CancellationToken.None;
        var owner = (await fixture.Identity.CreateCodeAsync("Student", ct)).StudentId;
        var rooms = fixture.Rooms;
        var room = await rooms.OpenPracticeAsync(owner, "Student", ct);
        var id = room.RoomId;
        Assert.Equal(PracticeLevel.FixedTarget, room.PracticeLevel);
        Assert.False(room.Configuration.AllowTileSharing);
        var map = await rooms.GetMapAsync(id, ct);
        Assert.Equal(new GridPosition(1, 5), map.SpawnPoints[0]);
        Assert.Equal(new GridPosition(7, 2), map.SpawnPoints[1]);
        foreach (var delay in new[] { 0, 15 })
        {
            await rooms.SetReadyAsync(id, owner, true, ct);
            fixture.Clock.Advance(TimeSpan.FromSeconds(3));
            await rooms.AdvanceAllAsync(TimeSpan.Zero, ct);
            await rooms.AdvanceAllAsync(TimeSpan.FromSeconds(delay), ct);
            for (var i = 0; i < 3; i++)
            {
                Assert.True((await rooms.MoveAsync(id, owner, Direction.Up, $"move-{i}", ct)).Success);
                await rooms.AdvanceAllAsync(TimeSpan.FromMilliseconds(200), ct);
            }
            await rooms.RotateAsync(id, owner, Direction.Right, "turn", ct);
            await rooms.ShootAsync(id, owner, "shot", ct);
            await rooms.AdvanceAllAsync(TimeSpan.FromSeconds(1), ct);
            Assert.Equal(owner, (await rooms.GetStateAsync(id, ct)).State!.Outcome!.WinnerPlayerId);
        }

        var restored = new RoomService(fixture.ContextFactory, NullLogger<RoomService>.Instance, fixture.Clock);
        await restored.InitializeAsync(ct);
        Assert.Equal(room.JoinCode, (await restored.OpenPracticeAsync(owner, "Student", ct)).JoinCode);
        var final = await restored.GetStateAsync(id, ct);
        Assert.Equal(owner, final.State!.Outcome!.WinnerPlayerId);
        Assert.Equal(MatchStatus.Finished, final.State.Status);
        Assert.Equal(new PracticeProgress(PracticeLevel.FixedTarget, 2, 1.6),
            Assert.Single(await restored.GetPracticeProgressAsync(owner, ct)));
        Assert.Empty(await restored.GetPracticeProgressAsync("someone-else", ct));
        await restored.StartMatchAsync(id, owner, ct);
        Assert.Equal(MatchStatus.Waiting, (await restored.GetStateAsync(id, ct)).State!.Status);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        private readonly DbContextOptions<ArenaDbContext> options;

        public IDbContextFactory<ArenaDbContext> ContextFactory { get; }
        public StudentIdentityService Identity { get; }
        public RoomService Rooms { get; }
        public FakeClock Clock { get; } = new();

        private Fixture(SqliteConnection connection)
        {
            this.connection = connection;
            options = new DbContextOptionsBuilder<ArenaDbContext>().UseSqlite(connection).Options;
            ContextFactory = new TestContextFactory(options);
            Identity = new StudentIdentityService(ContextFactory);
            Rooms = new RoomService(ContextFactory, NullLogger<RoomService>.Instance, Clock);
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

    private sealed class FakeClock : TimeProvider
    {
        private TimeSpan elapsed;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => elapsed.Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + elapsed;
        public void Advance(TimeSpan amount) => elapsed += amount;
    }
}
