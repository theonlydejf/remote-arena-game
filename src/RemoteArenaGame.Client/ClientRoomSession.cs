using System.Net.Http.Json;
using RemoteArenaGame.Core;

namespace RemoteArenaGame.Client;

/// <summary>Student view of one room, including public match state and the student's agent.</summary>
public sealed class ClientRoomSession
{
    private readonly GameClient client;
    private ClientRoom details;

    internal ClientRoomSession(GameClient client, ClientRoom details)
    {
        this.client = client;
        this.details = details;
    }

    /// <summary>The stable server room identifier.</summary>
    public string RoomId => details.RoomId;

    /// <summary>Shareable join code for the room.</summary>
    public string JoinCode => details.JoinCode;

    /// <summary>Human-readable room name.</summary>
    public string Name => details.Name;

    /// <summary>Current room lifecycle state.</summary>
    public string Status => details.Status;

    /// <summary>Whether the room currently has a running match.</summary>
    public bool IsRunning => GetState().Room.IsRunning;

    /// <summary>Reads the room and current match snapshot.</summary>
    public ClientRoomState GetState() => GetStateAsync().GetAwaiter().GetResult();

    /// <summary>Reads the room and current match snapshot asynchronously.</summary>
    public async Task<ClientRoomState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var response = await client.GetAsync<StateResponse>(
            $"api/v1/rooms/{Uri.EscapeDataString(RoomId)}/state", cancellationToken).ConfigureAwait(false);
        details = GameClient.ToClientRoom(response.Room);
        return new ClientRoomState
        {
            Room = details,
            State = response.State,
            ServerTimestamp = response.ServerTimestamp
        };
    }

    /// <summary>Marks this player ready or not ready for the next match.</summary>
    public ClientRoomSession SetReady(bool isReady = true) =>
        SetReadyAsync(isReady).GetAwaiter().GetResult();

    /// <summary>Updates readiness asynchronously.</summary>
    public async Task<ClientRoomSession> SetReadyAsync(bool isReady = true, CancellationToken cancellationToken = default)
    {
        var response = await client.SendAsync<ReadyRequest, GameClient.RoomResponse>(
            HttpMethod.Put,
            $"api/v1/rooms/{Uri.EscapeDataString(RoomId)}/ready",
            new ReadyRequest(isReady),
            cancellationToken).ConfigureAwait(false);
        details = GameClient.ToClientRoom(response);
        return this;
    }

    /// <summary>Waits until this player's agent is present in a running match.</summary>
    public ClientRoomState WaitForGameStarted(CancellationToken cancellationToken = default) =>
        WaitForGameStartedAsync(cancellationToken).GetAwaiter().GetResult();

    /// <summary>Polls the server until this player's agent is present in a running match.</summary>
    public async Task<ClientRoomState> WaitForGameStartedAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
            if (state.Room.IsRunning && state.State?.Status == MatchStatus.Running &&
                state.State.Players.Any(player => player.Id == client.StudentId))
                return state;
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Gets public map dimensions, obstacles, and spawn points.</summary>
    public MapDefinition GetMap() => GetMapAsync().GetAwaiter().GetResult();

    /// <summary>Gets the public map asynchronously.</summary>
    public Task<MapDefinition> GetMapAsync(CancellationToken cancellationToken = default) =>
        client.GetAsync<MapDefinition>(
            $"api/v1/rooms/{Uri.EscapeDataString(RoomId)}/map", cancellationToken);

    /// <summary>Gets the current players, including lobby members.</summary>
    public IReadOnlyList<ClientRoomPlayer> GetPlayers() => GetState().Room.Players;

    /// <summary>Gets current match settings.</summary>
    public MatchConfiguration GetSettings() => GetState().Room.Configuration;

    /// <summary>Gets the local player's agent facade.</summary>
    public AgentClient GetAgent() => new(client, this);

    /// <summary>Marks the host ready; the match starts after everyone is ready and the countdown ends.</summary>
    public ClientRoomSession StartMatch() => StartMatchAsync().GetAwaiter().GetResult();

    /// <summary>Marks the host ready asynchronously.</summary>
    public async Task<ClientRoomSession> StartMatchAsync(CancellationToken cancellationToken = default)
    {
        var response = await client.SendAsync<object, GameClient.RoomResponse>(
            HttpMethod.Post,
            $"api/v1/rooms/{Uri.EscapeDataString(RoomId)}/start",
            null,
            cancellationToken).ConfigureAwait(false);
        details = GameClient.ToClientRoom(response);
        return this;
    }

    private sealed record StateResponse(
        GameClient.RoomResponse Room,
        GameSnapshot? State,
        DateTimeOffset ServerTimestamp);
    private sealed record ReadyRequest(bool IsReady);
}

/// <summary>Typed action facade for the student's server-authoritative agent.</summary>
public sealed class AgentClient(GameClient client, ClientRoomSession room)
{
    /// <summary>Reads the student's current alive state.</summary>
    public bool IsAlive => room.GetState().State?.Players
        .SingleOrDefault(player => player.Id == client.StudentId)?.IsAlive ?? false;

    /// <summary>Gets the student ID that identifies this agent.</summary>
    public string Id => client.StudentId
        ?? throw new InvalidOperationException("The client has not authenticated yet. Join a room or query its state first.");

    /// <summary>Moves exactly one grid cell in the chosen direction.</summary>
    public ActionResult Move(Direction direction) => MoveAsync(direction).GetAwaiter().GetResult();

    /// <summary>Moves exactly one grid cell asynchronously.</summary>
    public Task<ActionResult> MoveAsync(Direction direction, CancellationToken cancellationToken = default) =>
        SendActionAsync("move", new MoveRequest(direction, NewCommandId()), cancellationToken);

    /// <summary>Changes facing without changing position.</summary>
    public ActionResult Rotate(Direction direction) => RotateAsync(direction).GetAwaiter().GetResult();

    /// <summary>Changes facing asynchronously.</summary>
    public Task<ActionResult> RotateAsync(Direction direction, CancellationToken cancellationToken = default) =>
        SendActionAsync("rotate", new RotateRequest(direction, NewCommandId()), cancellationToken);

    /// <summary>Fires a projectile in the direction the agent is facing.</summary>
    public ActionResult Shoot() => ShootAsync().GetAwaiter().GetResult();

    /// <summary>Fires a projectile asynchronously.</summary>
    public Task<ActionResult> ShootAsync(CancellationToken cancellationToken = default) =>
        SendActionAsync("shoot", new ShootRequest(NewCommandId()), cancellationToken);

    private async Task<ActionResult> SendActionAsync<TRequest>(
        string action,
        TRequest request,
        CancellationToken cancellationToken)
    {
        var result = await client.SendAsync<TRequest, ActionResult>(
            HttpMethod.Post,
            $"api/v1/rooms/{Uri.EscapeDataString(room.RoomId)}/actions/{action}",
            request,
            cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static string NewCommandId() => Guid.NewGuid().ToString("N");

    private sealed record MoveRequest(Direction Direction, string CommandId);
    private sealed record RotateRequest(Direction Direction, string CommandId);
    private sealed record ShootRequest(string CommandId);
}
