using Microsoft.AspNetCore.SignalR;
using RemoteArenaGame.Server.Rooms;

namespace RemoteArenaGame.Server.Realtime;

public sealed class SnapshotBroadcastService(
    RoomService rooms,
    IHubContext<ArenaHub> hub,
    ILogger<SnapshotBroadcastService> logger) : BackgroundService
{
    private static readonly TimeSpan BroadcastInterval = TimeSpan.FromMilliseconds(100);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(BroadcastInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var roomId in rooms.GetRunningRoomIds())
            {
                try
                {
                    var state = await rooms.GetStateAsync(roomId, stoppingToken);
                    await hub.Clients.Group(ArenaHub.GroupName(roomId))
                        .SendAsync("RoomSnapshot", state, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Could not publish snapshot for room {RoomId}", roomId);
                }
            }
        }
    }
}
