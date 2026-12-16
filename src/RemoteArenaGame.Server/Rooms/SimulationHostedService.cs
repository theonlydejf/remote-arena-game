using System.Diagnostics;

namespace RemoteArenaGame.Server.Rooms;

public sealed class SimulationHostedService(
    RoomService roomService,
    ILogger<SimulationHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan TargetInterval = TimeSpan.FromMilliseconds(50);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var previous = Stopwatch.GetTimestamp();
        using var timer = new PeriodicTimer(TargetInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(previous, now);
            previous = now;
            await roomService.AdvanceAllAsync(elapsed, stoppingToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Stopping the authoritative arena simulation.");
        await base.StopAsync(cancellationToken);
    }
}
