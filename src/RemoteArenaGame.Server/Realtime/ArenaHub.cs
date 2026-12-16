using Microsoft.AspNetCore.SignalR;
using RemoteArenaGame.Server.Rooms;

namespace RemoteArenaGame.Server.Realtime;

public sealed class ArenaHub(RoomService rooms) : Hub
{
    public async Task JoinRoom(string roomId)
    {
        await rooms.GetStateAsync(roomId, Context.ConnectionAborted);
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(roomId), Context.ConnectionAborted);
        await Clients.Caller.SendAsync(
            "RoomSnapshot",
            await rooms.GetStateAsync(roomId, Context.ConnectionAborted),
            Context.ConnectionAborted);
    }

    public Task LeaveRoom(string roomId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(roomId), Context.ConnectionAborted);

    internal static string GroupName(string roomId) => $"room:{roomId}";
}
