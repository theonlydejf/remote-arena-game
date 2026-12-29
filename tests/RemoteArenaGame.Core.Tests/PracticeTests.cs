using RemoteArenaGame.Core;

namespace RemoteArenaGame.Core.Tests;

public sealed class PracticeTests
{
    [Theory]
    [InlineData(PracticeLevel.FixedTarget)]
    [InlineData(PracticeLevel.RandomTarget)]
    public void Targets_stay_put_and_timeout_has_no_winner(PracticeLevel level)
    {
        var match = Start(level);
        var target = Bot(match);
        match.Advance(TimeSpan.FromSeconds(179));
        Assert.Equal(target, Bot(match));
        Assert.All(match.GetSnapshot().Players, p => Assert.True(p.IsAlive));
        match.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(MatchEndReason.TimeLimit, match.Outcome!.Reason);
        Assert.Null(match.Outcome.WinnerPlayerId);
    }

    [Theory]
    [InlineData(PracticeLevel.Patrol)]
    [InlineData(PracticeLevel.ShootingPatrol)]
    public void Patrol_moves_every_half_second_then_reverses(PracticeLevel level)
    {
        var match = Start(level);
        match.Advance(TimeSpan.FromMilliseconds(499));
        Assert.Equal(1, Bot(match).Position.Y);
        match.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, Bot(match).Position.Y);
        match.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(8, Bot(match).Position.Y);
        match.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(new GridPosition(7, 7), Bot(match).Position);
        Assert.Equal(level == PracticeLevel.Patrol ? 0 : 2, Bot(match).ShotsFired);
    }

    [Fact]
    public void Turret_rotates_clockwise_after_grace_period_and_one_hit_ends_practice()
    {
        var match = Start(PracticeLevel.Turret, 5);
        match.Advance(TimeSpan.FromMilliseconds(2999));
        Assert.Equal(0, Bot(match).ShotsFired);
        match.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(Direction.Up, Assert.Single(match.GetSnapshot().Projectiles).Direction);
        foreach (var direction in new[] { Direction.Right, Direction.Down, Direction.Left })
        {
            match.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(direction, Bot(match).Facing);
            Assert.Equal(new GridPosition(7, 5), Bot(match).Position);
        }
        match.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(Bot(match).Id, match.Outcome!.WinnerPlayerId);
        Assert.Equal(MatchEndReason.LastSurvivor, match.Outcome.Reason);
    }

    private static ArenaMatch Start(PracticeLevel level, int y = 1)
    {
        var match = ArenaMatch.CreatePractice(new ArenaMap(10, 10, [], [new(1, 5), new(7, y)]),
            new MatchParticipant("student", "Learner"), level);
        match.Start();
        return match;
    }

    private static PlayerSnapshot Bot(ArenaMatch match) =>
        match.GetSnapshot().Players.Single(p => p.Id != "student");
}
