using System.Net.Http.Json;
using RemoteArenaGame.Core;

namespace RemoteArenaGame.Client;

/// <summary>Student view of one room, including public match state and the student's agent.</summary>
/// <remarks>
/// This session holds the latest room details returned by its calls. To observe later changes,
/// call <see cref="GetState"/> or <see cref="GetStateAsync"/> again.
/// </remarks>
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

    /// <summary>Room lifecycle state from the most recent response held by this session.</summary>
    /// <remarks>This property does not contact the server. Call <see cref="GetState"/> to refresh it.</remarks>
    public string Status => details.Status;

    /// <summary>The selected personal practice level, if any, from the last room response.</summary>
    public PracticeLevel? PracticeLevel => details.PracticeLevel;

    /// <summary>Fetches the room state and checks whether the room is marked as running.</summary>
    /// <remarks>
    /// Each access makes a synchronous HTTP request. This checks the room status, not the
    /// simulation status in <see cref="ClientRoomState.State"/>; they can differ if saving a
    /// finished result is delayed or fails. Avoid polling without a delay.
    /// </remarks>
    public bool IsRunning => GetState().Room.IsRunning;

    /// <summary>Fetches the current room and match snapshot from the server.</summary>
    /// <returns>A point-in-time snapshot that does not update automatically.</returns>
    /// <exception cref="GameApiException">The server rejects the request.</exception>
    public ClientRoomState GetState() => GetStateAsync().GetAwaiter().GetResult();

    /// <summary>Fetches the current room and match snapshot asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task producing a point-in-time snapshot that does not update automatically.</returns>
    /// <exception cref="GameApiException">The server rejects the request.</exception>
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
    /// <param name="isReady">True to confirm readiness; false to cancel it.</param>
    /// <returns>This session, updated with the server's room response.</returns>
    /// <remarks>
    /// When every player is ready and the room has enough players, a three-second countdown
    /// starts. Unreadying or a new lobby member cancels it. Only room members can set readiness.
    /// </remarks>
    /// <exception cref="GameApiException">The server rejects the readiness update.</exception>
    public ClientRoomSession SetReady(bool isReady = true) =>
        SetReadyAsync(isReady).GetAwaiter().GetResult();

    /// <summary>Updates readiness asynchronously.</summary>
    /// <param name="isReady">True to confirm readiness; false to cancel it.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task producing this session, updated with the server's room response.</returns>
    /// <remarks>Once all players are ready and the minimum player count is met, the server starts a three-second countdown.</remarks>
    /// <exception cref="GameApiException">The server rejects the readiness update.</exception>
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
    /// <param name="cancellationToken">Stops waiting when cancelled.</param>
    /// <returns>The first fetched snapshot with a running room, a running match, and this player's agent.</returns>
    /// <remarks>
    /// The method polls the server every two seconds and does not set readiness. A finished
    /// match does not end the wait; it can wait for a later round. The wait has no overall
    /// timeout unless the caller supplies a cancellation token.
    /// </remarks>
    /// <exception cref="OperationCanceledException">The cancellation token is cancelled.</exception>
    /// <exception cref="GameApiException">The server rejects a request.</exception>
    public ClientRoomState WaitForGameStarted(CancellationToken cancellationToken = default) =>
        WaitForGameStartedAsync(cancellationToken).GetAwaiter().GetResult();

    /// <summary>Polls the server until this player's agent is present in a running match.</summary>
    /// <param name="cancellationToken">Stops waiting when cancelled.</param>
    /// <returns>A task producing the first matching point-in-time room and game snapshot.</returns>
    /// <remarks>
    /// Polls every two seconds, does not set readiness, and can wait through a finished round.
    /// There is no overall timeout unless the caller supplies a cancellation token.
    /// </remarks>
    /// <exception cref="OperationCanceledException">The cancellation token is cancelled.</exception>
    /// <exception cref="GameApiException">The server rejects a request.</exception>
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
    /// <returns>The map returned by the server.</returns>
    public MapDefinition GetMap() => GetMapAsync().GetAwaiter().GetResult();

    /// <summary>Gets the public map asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task producing the map returned by the server.</returns>
    public Task<MapDefinition> GetMapAsync(CancellationToken cancellationToken = default) =>
        client.GetAsync<MapDefinition>(
            $"api/v1/rooms/{Uri.EscapeDataString(RoomId)}/map", cancellationToken);

    /// <summary>Fetches the current room members, including lobby members.</summary>
    /// <returns>Players from a fresh server response.</returns>
    public IReadOnlyList<ClientRoomPlayer> GetPlayers() => GetState().Room.Players;

    /// <summary>Fetches the room's current match settings.</summary>
    /// <returns>Settings from a fresh server response.</returns>
    public MatchConfiguration GetSettings() => GetState().Room.Configuration;

    /// <summary>Gets the local player's agent facade.</summary>
    /// <returns>An action facade for this client's student identity.</returns>
    /// <remarks>This does not contact the server, join the room, or wait for an agent to appear in a match.</remarks>
    public AgentClient GetAgent() => new(client, this);

    /// <summary>Marks the host ready; the match starts after everyone is ready and the countdown ends.</summary>
    /// <returns>This session, updated with the server's room response.</returns>
    /// <remarks>This host-only operation requires the host to be a room member. It does not start the match immediately.</remarks>
    /// <exception cref="GameApiException">The server rejects the request.</exception>
    public ClientRoomSession StartMatch() => StartMatchAsync().GetAwaiter().GetResult();

    /// <summary>Marks the host ready asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task producing this session, updated with the server's room response.</returns>
    /// <remarks>This host-only operation requires the host to be a room member; it does not bypass the countdown.</remarks>
    /// <exception cref="GameApiException">The server rejects the request.</exception>
    public Task<ClientRoomSession> StartMatchAsync(CancellationToken cancellationToken = default) =>
        SendRoomCommandAsync("start", cancellationToken);

    /// <summary>Start a new attempt on this practice level, ending the current attempt if needed.</summary>
    public ClientRoomSession RetryPractice() => RetryPracticeAsync().GetAwaiter().GetResult();

    /// <summary>Start a new practice countdown asynchronously. Wait for the match before acting.</summary>
    public Task<ClientRoomSession> RetryPracticeAsync(CancellationToken cancellationToken = default) =>
        SendRoomCommandAsync("retry", cancellationToken);

    private async Task<ClientRoomSession> SendRoomCommandAsync(string command, CancellationToken cancellationToken)
    {
        var response = await client.SendAsync<object, GameClient.RoomResponse>(
            HttpMethod.Post,
            $"api/v1/rooms/{Uri.EscapeDataString(RoomId)}/{command}",
            null,
            cancellationToken).ConfigureAwait(false);
        details = GameClient.ToClientRoom(response);
        return this;
    }

    /// <summary>Stop a match you host or cancel a personal practice countdown.</summary>
    public ClientRoomSession StopMatch() => StopMatchAsync().GetAwaiter().GetResult();

    /// <summary>Stop a match you host or cancel a personal practice countdown asynchronously.</summary>
    public async Task<ClientRoomSession> StopMatchAsync(CancellationToken cancellationToken = default)
    {
        var response = await client.SendAsync<object, StateResponse>(
            HttpMethod.Post, $"api/v1/rooms/{Uri.EscapeDataString(RoomId)}/stop",
            null, cancellationToken).ConfigureAwait(false);
        details = GameClient.ToClientRoom(response.Room);
        return this;
    }

    private sealed record StateResponse(
        GameClient.RoomResponse Room,
        GameSnapshot? State,
        DateTimeOffset ServerTimestamp);
    private sealed record ReadyRequest(bool IsReady);
}

/// <summary>Typed action facade for the student's server-authoritative agent.</summary>
/// <param name="client">Authenticated client identifying the student.</param>
/// <param name="room">Room containing the agent.</param>
/// <remarks>
/// Actions return <see cref="ActionResult"/> for game-rule rejections, such as cooldown or an
/// occupied cell. API and network failures are exceptions. Use <see cref="ClientRoomSession.WaitForGameStartedAsync"/>
/// before issuing actions in a new match.
/// </remarks>
public sealed class AgentClient(GameClient client, ClientRoomSession room)
{
    private const int DefaultPollingIntervalMs = 250;

    /// <summary>Fetches the match snapshot and checks whether this student's agent is alive.</summary>
    /// <remarks>Each access makes a synchronous HTTP request; it returns false if no agent appears in the snapshot.</remarks>
    public bool IsAlive => room.GetState().State?.Players
        .SingleOrDefault(player => player.Id == client.StudentId)?.IsAlive ?? false;

    /// <summary>Gets the student ID that identifies this agent.</summary>
    /// <exception cref="InvalidOperationException">The client has not authenticated yet.</exception>
    public string Id => client.StudentId
        ?? throw new InvalidOperationException("The client has not authenticated yet. Join a room or query its state first.");

    /// <summary>Moves exactly one grid cell in the chosen direction.</summary>
    /// <param name="direction">Direction of movement; does not change facing.</param>
    /// <returns>An accepted action or a game-rule rejection.</returns>
    /// <exception cref="GameApiException">The server rejects the API request.</exception>
    public ActionResult Move(Direction direction) => MoveAsync(direction).GetAwaiter().GetResult();

    /// <summary>Moves exactly one grid cell asynchronously.</summary>
    /// <param name="direction">Direction of movement; does not change facing.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task producing an accepted action or a game-rule rejection.</returns>
    /// <exception cref="GameApiException">The server rejects the API request.</exception>
    public Task<ActionResult> MoveAsync(Direction direction, CancellationToken cancellationToken = default) =>
        SendActionAsync("move", new MoveRequest(direction, NewCommandId()), cancellationToken);

    /// <summary>Changes facing without changing position.</summary>
    /// <param name="direction">New facing direction.</param>
    /// <returns>An accepted action or a game-rule rejection, including no change or cooldown.</returns>
    /// <exception cref="GameApiException">The server rejects the API request.</exception>
    public ActionResult Rotate(Direction direction) => RotateAsync(direction).GetAwaiter().GetResult();

    /// <summary>Changes facing asynchronously.</summary>
    /// <param name="direction">New facing direction.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task producing an accepted action or a game-rule rejection.</returns>
    /// <exception cref="GameApiException">The server rejects the API request.</exception>
    public Task<ActionResult> RotateAsync(Direction direction, CancellationToken cancellationToken = default) =>
        SendActionAsync("rotate", new RotateRequest(direction, NewCommandId()), cancellationToken);

    /// <summary>Fires a projectile in the direction the agent is facing.</summary>
    /// <returns>An accepted action or a game-rule rejection.</returns>
    /// <exception cref="GameApiException">The server rejects the API request.</exception>
    public ActionResult Shoot() => ShootAsync().GetAwaiter().GetResult();

    /// <summary>Fires a projectile asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task producing an accepted action or a game-rule rejection.</returns>
    /// <exception cref="GameApiException">The server rejects the API request.</exception>
    public Task<ActionResult> ShootAsync(CancellationToken cancellationToken = default) =>
        SendActionAsync("shoot", new ShootRequest(NewCommandId()), cancellationToken);

    /// <summary>Moves once and, if accepted, waits for its movement cooldown to elapse.</summary>
    /// <param name="direction">Direction of movement.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time every 250 milliseconds with no timeout. Avoid concurrent moves for this student. Other game rules can still reject a later action. A request failure can occur after acceptance.</remarks>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public ActionResult MoveBlocking(Direction direction) => MoveBlocking(direction, DefaultPollingIntervalMs);

    /// <summary>Moves once and, if accepted, waits for its movement cooldown to elapse.</summary>
    /// <param name="direction">Direction of movement.</param>
    /// <param name="pollingIntervalMs">Positive interval in milliseconds between cooldown state polls.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time with no timeout. Avoid concurrent moves for this student. Other game rules can still reject a later action. A request failure can occur after acceptance.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pollingIntervalMs"/> is not positive; no action is sent.</exception>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public ActionResult MoveBlocking(Direction direction, int pollingIntervalMs) =>
        MoveBlockingAsync(direction, pollingIntervalMs).GetAwaiter().GetResult();

    /// <summary>Moves once and asynchronously waits for its movement cooldown if accepted.</summary>
    /// <param name="direction">Direction of movement.</param>
    /// <param name="cancellationToken">Cancels the request or wait; the action may already have been accepted.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time every 250 milliseconds with no timeout. Avoid concurrent moves for this student. A later action can still be rejected for other reasons.</remarks>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public Task<ActionResult> MoveBlockingAsync(Direction direction, CancellationToken cancellationToken = default) =>
        MoveBlockingAsync(direction, DefaultPollingIntervalMs, cancellationToken);

    /// <summary>Moves once and asynchronously waits for its movement cooldown if accepted.</summary>
    /// <param name="direction">Direction of movement.</param>
    /// <param name="pollingIntervalMs">Positive interval in milliseconds between cooldown state polls.</param>
    /// <param name="cancellationToken">Cancels the request or wait; the action may already have been accepted.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time with no timeout. Avoid concurrent moves for this student. A later action can still be rejected for other reasons.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pollingIntervalMs"/> is not positive; no action is sent.</exception>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public Task<ActionResult> MoveBlockingAsync(Direction direction, int pollingIntervalMs, CancellationToken cancellationToken = default) =>
        PerformBlockingAsync(token => MoveAsync(direction, token), settings => settings.MovementCooldown, pollingIntervalMs, cancellationToken);

    /// <summary>Rotates once and, if accepted, waits for its rotation cooldown to elapse.</summary>
    /// <param name="direction">New facing direction.</param>
    /// <returns>The action result; rejections, including no change, return without waiting.</returns>
    /// <remarks>Polls simulation time every 250 milliseconds with no timeout. Avoid concurrent rotations for this student. Other game rules can still reject a later action. A request failure can occur after acceptance.</remarks>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public ActionResult RotateBlocking(Direction direction) => RotateBlocking(direction, DefaultPollingIntervalMs);

    /// <summary>Rotates once and, if accepted, waits for its rotation cooldown to elapse.</summary>
    /// <param name="direction">New facing direction.</param>
    /// <param name="pollingIntervalMs">Positive interval in milliseconds between cooldown state polls.</param>
    /// <returns>The action result; rejections, including no change, return without waiting.</returns>
    /// <remarks>Polls simulation time with no timeout. Avoid concurrent rotations for this student. Other game rules can still reject a later action. A request failure can occur after acceptance.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pollingIntervalMs"/> is not positive; no action is sent.</exception>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public ActionResult RotateBlocking(Direction direction, int pollingIntervalMs) =>
        RotateBlockingAsync(direction, pollingIntervalMs).GetAwaiter().GetResult();

    /// <summary>Rotates once and asynchronously waits for its rotation cooldown if accepted.</summary>
    /// <param name="direction">New facing direction.</param>
    /// <param name="cancellationToken">Cancels the request or wait; the action may already have been accepted.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time every 250 milliseconds with no timeout. Avoid concurrent rotations for this student. A later action can still be rejected for other reasons.</remarks>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public Task<ActionResult> RotateBlockingAsync(Direction direction, CancellationToken cancellationToken = default) =>
        RotateBlockingAsync(direction, DefaultPollingIntervalMs, cancellationToken);

    /// <summary>Rotates once and asynchronously waits for its rotation cooldown if accepted.</summary>
    /// <param name="direction">New facing direction.</param>
    /// <param name="pollingIntervalMs">Positive interval in milliseconds between cooldown state polls.</param>
    /// <param name="cancellationToken">Cancels the request or wait; the action may already have been accepted.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time with no timeout. Avoid concurrent rotations for this student. A later action can still be rejected for other reasons.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pollingIntervalMs"/> is not positive; no action is sent.</exception>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public Task<ActionResult> RotateBlockingAsync(Direction direction, int pollingIntervalMs, CancellationToken cancellationToken = default) =>
        PerformBlockingAsync(token => RotateAsync(direction, token), settings => settings.RotationCooldown, pollingIntervalMs, cancellationToken);

    /// <summary>Shoots once and, if accepted, waits for its shooting cooldown to elapse.</summary>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time every 250 milliseconds with no timeout. Avoid concurrent shots for this student. Other game rules can still reject a later action. A request failure can occur after acceptance.</remarks>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public ActionResult ShootBlocking() => ShootBlocking(DefaultPollingIntervalMs);

    /// <summary>Shoots once and, if accepted, waits for its shooting cooldown to elapse.</summary>
    /// <param name="pollingIntervalMs">Positive interval in milliseconds between cooldown state polls.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time with no timeout. Avoid concurrent shots for this student. Other game rules can still reject a later action. A request failure can occur after acceptance.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pollingIntervalMs"/> is not positive; no action is sent.</exception>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public ActionResult ShootBlocking(int pollingIntervalMs) =>
        ShootBlockingAsync(pollingIntervalMs).GetAwaiter().GetResult();

    /// <summary>Shoots once and asynchronously waits for its shooting cooldown if accepted.</summary>
    /// <param name="cancellationToken">Cancels the request or wait; the action may already have been accepted.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time every 250 milliseconds with no timeout. Avoid concurrent shots for this student. A later action can still be rejected for other reasons.</remarks>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public Task<ActionResult> ShootBlockingAsync(CancellationToken cancellationToken = default) =>
        ShootBlockingAsync(DefaultPollingIntervalMs, cancellationToken);

    /// <summary>Shoots once and asynchronously waits for its shooting cooldown if accepted.</summary>
    /// <param name="pollingIntervalMs">Positive interval in milliseconds between cooldown state polls.</param>
    /// <param name="cancellationToken">Cancels the request or wait; the action may already have been accepted.</param>
    /// <returns>The action result; rejections return without waiting.</returns>
    /// <remarks>Polls simulation time with no timeout. Avoid concurrent shots for this student. A later action can still be rejected for other reasons.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pollingIntervalMs"/> is not positive; no action is sent.</exception>
    /// <exception cref="InvalidOperationException">The action was accepted, but the match or agent became unavailable before the cooldown could be confirmed.</exception>
    public Task<ActionResult> ShootBlockingAsync(int pollingIntervalMs, CancellationToken cancellationToken = default) =>
        PerformBlockingAsync(ShootAsync, settings => settings.ShootingCooldown, pollingIntervalMs, cancellationToken);

    private async Task<ActionResult> PerformBlockingAsync(
        Func<CancellationToken, Task<ActionResult>> action,
        Func<MatchConfiguration, TimeSpan> cooldownSelector,
        int pollingIntervalMs,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pollingIntervalMs);
        ClientRoomState before = await room.GetStateAsync(cancellationToken).ConfigureAwait(false);
        ActionResult result = await action(cancellationToken).ConfigureAwait(false);
        if (!result.Success)
            return result;

        string? matchId = before.Room.ActiveMatchId;
        if (matchId is null)
            throw new InvalidOperationException("Action was accepted, but its match could not be identified.");

        TimeSpan cooldown = cooldownSelector(before.Room.Configuration);
        ClientRoomState state = await room.GetStateAsync(cancellationToken).ConfigureAwait(false);
        TimeSpan startRemaining = ValidateCooldownState(state, matchId).RemainingTime;
        while (true)
        {
            GameSnapshot snapshot = ValidateCooldownState(state, matchId);
            if (startRemaining - snapshot.RemainingTime >= cooldown)
                return result;

            await Task.Delay(pollingIntervalMs, cancellationToken).ConfigureAwait(false);
            state = await room.GetStateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private GameSnapshot ValidateCooldownState(ClientRoomState state, string matchId)
    {
        if (state.Room.ActiveMatchId != matchId || !state.Room.IsRunning ||
            state.State is not { Status: MatchStatus.Running } snapshot ||
            !snapshot.Players.Any(player => player.Id == Id && player.IsAlive))
            throw new InvalidOperationException("Action was accepted, but the match or agent became unavailable before its cooldown could be confirmed.");
        return snapshot;
    }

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
