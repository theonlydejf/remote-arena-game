namespace RemoteArenaGame.Core;

/// <summary>Built-in exercises for an individual student. Values identify saved results.</summary>
public enum PracticeLevel
{
    /// <summary>A stationary target off the student's starting axes.</summary>
    FixedTarget = 1,
    /// <summary>A stationary target placed afresh for each attempt.</summary>
    RandomTarget,
    /// <summary>A target that patrols a vertical line.</summary>
    Patrol,
    /// <summary>A stationary shooter that turns clockwise.</summary>
    Turret,
    /// <summary>A patrolling shooter that fires across the field.</summary>
    ShootingPatrol
}

public sealed partial class ArenaMatch
{
    private const string BotId = "practice-bot";
    private readonly PracticeLevel? practiceLevel;
    private TimeSpan nextBotAction = TimeSpan.MaxValue;
    private Direction patrolDirection = Direction.Down;
    private static readonly TimeSpan PatrolInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FirstShot = TimeSpan.FromSeconds(3);

    /// <summary>Fixed rules for personal practice rooms with an opponent.</summary>
    public static MatchConfiguration PracticeConfiguration { get; } = new() { MaximumPlayers = 2 };

    /// <summary>Creates a waiting attempt using the student and target spawns in that order.</summary>
    public static ArenaMatch CreatePractice(ArenaMap map, MatchParticipant student, PracticeLevel level)
    {
        if (!Enum.IsDefined(level))
            throw new ArgumentOutOfRangeException(nameof(level));
        var match = new ArenaMatch(map, PracticeConfiguration,
            [student, new MatchParticipant(BotId, "Practice bot")], level);
        match.nextBotAction = level switch
        {
            PracticeLevel.Patrol or PracticeLevel.ShootingPatrol => PatrolInterval,
            PracticeLevel.Turret => FirstShot,
            _ => TimeSpan.MaxValue
        };
        match.players[BotId].Facing = level switch
        {
            PracticeLevel.Patrol => Direction.Down,
            PracticeLevel.ShootingPatrol => Direction.Left,
            _ => Direction.Up
        };
        return match;
    }

    private void ActAsBot()
    {
        var bot = players[BotId];
        if (practiceLevel == PracticeLevel.Turret)
        {
            if (elapsed > FirstShot)
                Rotate(BotId, (Direction)(((int)bot.Facing + 1) % 4));
            Shoot(BotId);
            nextBotAction += TimeSpan.FromSeconds(1);
            return;
        }

        if (bot.Position.Y is 1 or 8)
            patrolDirection = bot.Position.Y == 1 ? Direction.Down : Direction.Up;
        var move = Move(BotId, patrolDirection.ToGridOffset());
        if (move.FailureReason == ActionFailureReason.Occupied)
            patrolDirection = patrolDirection == Direction.Down ? Direction.Up : Direction.Down;
        if (practiceLevel == PracticeLevel.Patrol)
            Rotate(BotId, patrolDirection);
        else if (elapsed >= FirstShot && elapsed.Ticks % TimeSpan.TicksPerSecond == 0)
            Shoot(BotId);
        nextBotAction += PatrolInterval;
    }
}
