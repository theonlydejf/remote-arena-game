using RemoteArenaGame.Core;

namespace RemoteArenaGame.Core.Tests;

public sealed class ArenaMatchTests
{
    [Theory]
    [InlineData(Direction.Up, 0, -1)]
    [InlineData(Direction.Right, 1, 0)]
    [InlineData(Direction.Down, 0, 1)]
    [InlineData(Direction.Left, -1, 0)]
    public void Movement_uses_cardinal_delta_independent_of_facing(Direction direction, int dx, int dy)
    {
        var match = CreateMatch();
        match.Start();

        if (direction != Direction.Up)
            Assert.True(match.Rotate("alpha", direction).Success);
        Assert.True(match.Move("alpha", new GridPosition(dx, dy)).Success);
        var alpha = match.GetSnapshot().Players.Single(p => p.Id == "alpha");
        Assert.Equal(new GridPosition(1 + dx, 1 + dy), alpha.Position);
        Assert.Equal(direction, alpha.Facing);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    [InlineData(0, -2)]
    public void Movement_rejects_non_unit_or_non_cardinal_vectors(int dx, int dy)
    {
        var match = CreateMatch();
        match.Start();

        var result = match.Move("alpha", new GridPosition(dx, dy));

        Assert.Equal(ActionFailureReason.InvalidMovement, result.FailureReason);
        Assert.Equal(new GridPosition(1, 1), match.GetSnapshot().Players.Single(p => p.Id == "alpha").Position);
    }

    [Fact]
    public void Movement_rejects_map_boundaries_obstacles_and_occupied_cells()
    {
        var map = new ArenaMap(
            6, 6,
            [new GridPosition(2, 1)],
            [new GridPosition(1, 1), new GridPosition(3, 1)]);
        var match = CreateMatch(map);
        match.Start();

        Assert.Equal(ActionFailureReason.Obstructed, match.Move("alpha", new GridPosition(1, 0)).FailureReason);

        var occupiedMatch = CreateMatch(new ArenaMap(
            6, 6, [], [new GridPosition(1, 1), new GridPosition(2, 1)]));
        occupiedMatch.Start();
        Assert.Equal(ActionFailureReason.Occupied, occupiedMatch.Move("beta", new GridPosition(-1, 0)).FailureReason);

        var edgeMatch = CreateMatch(new ArenaMap(
            6, 6, [], [new GridPosition(0, 0), new GridPosition(5, 5)]));
        edgeMatch.Start();
        Assert.Equal(ActionFailureReason.OutsideArena, edgeMatch.Move("alpha", new GridPosition(-1, 0)).FailureReason);
    }

    [Fact]
    public void Rotation_changes_orientation_without_moving_and_noop_does_not_count_as_activity()
    {
        var match = CreateMatch(configuration: new MatchConfiguration { IdleTimeout = TimeSpan.FromSeconds(2) });
        match.Start();

        Assert.Equal(ActionFailureReason.NoChange, match.Rotate("alpha", Direction.Up).FailureReason);
        Assert.True(match.Rotate("alpha", Direction.Right).Success);
        var alpha = match.GetSnapshot().Players.Single(p => p.Id == "alpha");
        Assert.Equal(new GridPosition(1, 1), alpha.Position);
        Assert.Equal(Direction.Right, alpha.Facing);
        Assert.Equal(1, alpha.QualifyingActionCount);
    }

    [Fact]
    public void Cooldowns_use_simulation_time_and_rejected_actions_do_not_reset_idle_timer()
    {
        var match = CreateMatch(configuration: new MatchConfiguration
        {
            MovementCooldown = TimeSpan.FromMilliseconds(200),
            IdleTimeout = TimeSpan.FromSeconds(2)
        });
        match.Start();
        Assert.True(match.Move("alpha", new GridPosition(0, 1)).Success);
        Assert.Equal(ActionFailureReason.Cooldown, match.Move("alpha", new GridPosition(1, 0)).FailureReason);

        match.Advance(TimeSpan.FromMilliseconds(199));
        Assert.Equal(ActionFailureReason.Cooldown, match.Move("alpha", new GridPosition(1, 0)).FailureReason);
        match.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(match.Move("alpha", new GridPosition(1, 0)).Success);
        Assert.Equal(MatchStatus.Running, match.GetSnapshot().Status);
    }

    [Fact]
    public void Command_retry_is_idempotent()
    {
        var match = CreateMatch();
        match.Start();

        var first = match.Move("alpha", new GridPosition(1, 0), "same-command");
        var retry = match.Move("alpha", new GridPosition(1, 0), "same-command");

        Assert.Equal(first, retry);
        Assert.Equal(new GridPosition(2, 1), match.GetSnapshot().Players.Single(p => p.Id == "alpha").Position);
    }

    [Fact]
    public void Swept_projectile_collision_hits_agent_between_tick_endpoints()
    {
        var match = CreateMatch();
        match.Start();
        Assert.True(match.Rotate("alpha", Direction.Right).Success);
        Assert.True(match.Shoot("alpha").Success);

        match.Advance(TimeSpan.FromSeconds(1));

        var snapshot = match.GetSnapshot();
        Assert.Equal(MatchStatus.Finished, snapshot.Status);
        Assert.Equal("alpha", snapshot.Outcome!.WinnerPlayerId);
        Assert.Equal(EliminationReason.ProjectileHit,
            snapshot.Players.Single(p => p.Id == "beta").EliminationReason);
        Assert.Equal(1, snapshot.Players.Single(p => p.Id == "alpha").Hits);
        Assert.Empty(snapshot.Projectiles);
    }

    [Fact]
    public void Projectile_stops_at_wall_before_reaching_agent()
    {
        var map = new ArenaMap(8, 6, [new GridPosition(3, 1)],
            [new GridPosition(1, 1), new GridPosition(4, 1)]);
        var match = CreateMatch(map);
        match.Start();
        match.Rotate("alpha", Direction.Right);
        match.Shoot("alpha");
        match.Advance(TimeSpan.FromSeconds(1));

        Assert.All(match.GetSnapshot().Players, p => Assert.True(p.IsAlive));
        Assert.Empty(match.GetSnapshot().Projectiles);
    }

    [Fact]
    public void Friendly_fire_is_disabled_by_default_but_configurable()
    {
        var participants = new[]
        {
            new MatchParticipant("alpha", "Alpha", "red"),
            new MatchParticipant("beta", "Beta", "red"),
            new MatchParticipant("gamma", "Gamma", "blue")
        };
        var map = new ArenaMap(8, 6, [],
            [new GridPosition(1, 1), new GridPosition(4, 1), new GridPosition(7, 4)]);
        var friendlyDisabled = new ArenaMatch(map, new MatchConfiguration
        {
            GameMode = GameMode.Teams,
            ShootingCooldown = TimeSpan.Zero
        }, participants);
        friendlyDisabled.Start();
        friendlyDisabled.Rotate("alpha", Direction.Right);
        friendlyDisabled.Shoot("alpha");
        friendlyDisabled.Advance(TimeSpan.FromSeconds(1));
        Assert.True(friendlyDisabled.GetSnapshot().Players.Single(p => p.Id == "beta").IsAlive);

        var friendlyEnabled = new ArenaMatch(map, new MatchConfiguration
        {
            GameMode = GameMode.Teams,
            FriendlyFire = true,
            ShootingCooldown = TimeSpan.Zero
        }, participants);
        friendlyEnabled.Start();
        friendlyEnabled.Rotate("alpha", Direction.Right);
        friendlyEnabled.Shoot("alpha");
        friendlyEnabled.Advance(TimeSpan.FromSeconds(1));
        Assert.False(friendlyEnabled.GetSnapshot().Players.Single(p => p.Id == "beta").IsAlive);
    }

    [Fact]
    public void Idle_expiration_is_exact_and_polling_does_not_keep_agents_alive()
    {
        var match = CreateMatch(configuration: new MatchConfiguration { IdleTimeout = TimeSpan.FromSeconds(10) });
        match.Start();
        match.GetSnapshot();
        match.Advance(TimeSpan.FromMilliseconds(9999));
        match.GetSnapshot();
        Assert.Equal(ActionFailureReason.InvalidMovement,
            match.Move("alpha", new GridPosition(1, 1)).FailureReason);
        Assert.Equal(MatchStatus.Running, match.GetSnapshot().Status);

        match.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(MatchEndReason.IdleElimination, match.GetSnapshot().Outcome!.Reason);
        Assert.All(match.GetSnapshot().Players, p => Assert.Equal(EliminationReason.IdleTimeout, p.EliminationReason));
    }

    [Fact]
    public void Time_limit_uses_latest_qualifying_action_with_deterministic_tie_break()
    {
        var match = CreateMatch(configuration: new MatchConfiguration
        {
            MatchTimeLimit = TimeSpan.FromSeconds(10),
            IdleTimeout = TimeSpan.FromSeconds(20),
            MovementCooldown = TimeSpan.Zero
        });
        match.Start();
        match.Move("beta", new GridPosition(0, 1));
        match.Advance(TimeSpan.FromSeconds(9));
        match.Rotate("alpha", Direction.Right);
        match.Advance(TimeSpan.FromSeconds(1));

        var outcome = match.GetSnapshot().Outcome!;
        Assert.Equal("alpha", outcome.WinnerPlayerId);
        Assert.Equal(MatchEndReason.TimeLimit, outcome.Reason);
    }

    [Fact]
    public void Dead_agents_cannot_act()
    {
        var map = new ArenaMap(8, 6, [],
            [new GridPosition(1, 1), new GridPosition(4, 1), new GridPosition(7, 4)]);
        var match = new ArenaMatch(map, new MatchConfiguration(),
        [
            new MatchParticipant("alpha", "Alpha"),
            new MatchParticipant("beta", "Beta"),
            new MatchParticipant("gamma", "Gamma")
        ]);
        match.Start();
        match.EliminatePlayer("beta", EliminationReason.AdministrativeElimination);

        Assert.Equal(ActionFailureReason.AgentNotAlive,
            match.Move("beta", new GridPosition(1, 0)).FailureReason);
    }

    [Fact]
    public void Invalid_maps_are_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            new ArenaMap(6, 6, [new GridPosition(2, 2)], [new GridPosition(2, 2)]));
        Assert.Throws<ArgumentException>(() =>
            new ArenaMap(6, 6, [], [new GridPosition(1, 1), new GridPosition(1, 1)]));
    }

    [Fact]
    public void Time_limit_tie_break_excludes_eliminated_players()
    {
        var map = new ArenaMap(8, 6, [],
            [new GridPosition(1, 1), new GridPosition(4, 1), new GridPosition(7, 4)]);
        var match = new ArenaMatch(map, new MatchConfiguration
        {
            MatchTimeLimit = TimeSpan.FromSeconds(10),
            IdleTimeout = TimeSpan.FromSeconds(20),
            MovementCooldown = TimeSpan.Zero,
            RotationCooldown = TimeSpan.Zero
        },
        [
            new MatchParticipant("alpha", "Alpha"),
            new MatchParticipant("beta", "Beta"),
            new MatchParticipant("gamma", "Gamma")
        ]);
        match.Start();
        match.Rotate("alpha", Direction.Right);
        match.Rotate("gamma", Direction.Down);
        match.EliminatePlayer("gamma", EliminationReason.AdministrativeElimination);
        match.Advance(TimeSpan.FromSeconds(10));

        var outcome = match.GetSnapshot().Outcome!;
        Assert.Equal("alpha", outcome.WinnerPlayerId);
        Assert.Equal(MatchEndReason.TimeLimit, outcome.Reason);
    }

    [Fact]
    public void Shooting_at_arena_boundary_spawns_projectile_inside_map()
    {
        var map = new ArenaMap(6, 6, [], [new GridPosition(0, 0), new GridPosition(5, 5)]);
        var match = CreateMatch(map);
        match.Start();
        Assert.True(match.Shoot("alpha").Success);

        var projectile = Assert.Single(match.GetSnapshot().Projectiles);
        Assert.InRange(projectile.Position.X, 0, map.Width);
        Assert.InRange(projectile.Position.Y, 0, map.Height);
    }

    [Fact]
    public void Command_cache_evicts_oldest_entries_instead_of_locking_out_player()
    {
        var match = CreateMatch(configuration: new MatchConfiguration
        {
            RotationCooldown = TimeSpan.Zero
        });
        match.Start();

        for (var i = 0; i < 10_005; i++)
        {
            var direction = i % 2 == 0 ? Direction.Right : Direction.Left;
            var result = match.Rotate("alpha", direction, $"cmd-{i}");
            Assert.True(result.Success);
        }
    }

    [Fact]
    public void Simultaneous_projectile_hits_resolve_by_earliest_impact_time()
    {
        var map = new ArenaMap(10, 6, [],
            [new GridPosition(0, 0), new GridPosition(4, 0), new GridPosition(0, 2), new GridPosition(1, 2)]);
        var match = new ArenaMatch(map, new MatchConfiguration
        {
            ShootingCooldown = TimeSpan.Zero,
            RotationCooldown = TimeSpan.Zero,
            ProjectileSpeed = 5
        },
        [
            new MatchParticipant("alpha", "Alpha"),
            new MatchParticipant("beta", "Beta"),
            new MatchParticipant("gamma", "Gamma"),
            new MatchParticipant("zeta", "Zeta")
        ]);
        match.Start();
        match.Rotate("alpha", Direction.Right);
        match.Rotate("gamma", Direction.Right);
        match.Shoot("alpha");
        match.Shoot("gamma");
        match.Advance(TimeSpan.FromSeconds(1));

        var snapshot = match.GetSnapshot();
        Assert.False(snapshot.Players.Single(p => p.Id == "zeta").IsAlive);
        Assert.False(snapshot.Players.Single(p => p.Id == "beta").IsAlive);
        match.Terminate();
        var eliminations = match.GetSnapshot().Outcome!.Eliminations;
        Assert.Equal("zeta", eliminations[0].PlayerId);
        Assert.Equal("beta", eliminations[1].PlayerId);
    }

    private static ArenaMatch CreateMatch(ArenaMap? map = null, MatchConfiguration? configuration = null)
    {
        map ??= new ArenaMap(8, 6, [], [new GridPosition(1, 1), new GridPosition(4, 1)]);
        return new ArenaMatch(
            map,
            configuration ?? new MatchConfiguration(),
            [new MatchParticipant("alpha", "Alpha"), new MatchParticipant("beta", "Beta")]);
    }
}
