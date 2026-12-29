using System.Net;
using System.Text;
using RemoteArenaGame.Client;
using RemoteArenaGame.Core;

namespace RemoteArenaGame.Core.Tests;

public sealed class ClientSdkTests
{
    [Fact]
    public async Task Client_authenticates_then_uses_room_and_preserves_rule_rejections()
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token-value","studentId":"student-1","expiresInSeconds":43200}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms",
                """{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Waiting","configuration":{"gameMode":"FreeForAll","maximumPlayers":16,"matchTimeLimit":"00:03:00","movementCooldown":"00:00:00.2000000","rotationCooldown":"00:00:00.1000000","shootingCooldown":"00:00:00.5000000","idleTimeout":"00:00:10","projectileSpeed":5,"friendlyFire":false},"players":[],"activeMatchId":null}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/room-1/actions/move",
                """{"success":false,"failureReason":"Cooldown"}""", HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient(
            "http://localhost:8080", "RAG-7K4M-P9Q2", "Student", httpClient);

        var room = await client.CreateRoomAsync("Class");
        var result = await room.GetAgent().MoveAsync(Direction.Left);

        Assert.Equal("room-1", room.RoomId);
        Assert.Equal("A2BC34", room.JoinCode);
        Assert.Equal("student-1", client.StudentId);
        Assert.False(result.Success);
        Assert.Equal(ActionFailureReason.Cooldown, result.FailureReason);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("Bearer token-value", handler.Requests[2].Authorization);
        Assert.Contains("\"direction\":\"Left\"", handler.Requests[2].Body);
        Assert.Contains("RAG-7K4M-P9Q2", handler.Requests[0].Body);
        Assert.DoesNotContain(handler.Requests.Skip(1),
            request => request.Body.Contains("RAG-7K4M-P9Q2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Practice_commands_use_the_same_room_and_refresh_the_selected_level()
    {
        const string room = """{"roomId":"room-1","joinCode":"A2BC34","name":"Practice","hostStudentId":"student-1","status":"Waiting","configuration":{},"players":[],"practiceLevel":"Patrol"}""";
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1","expiresInSeconds":43200}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join", room, HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/room-1/start", room, HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/room-1/stop",
                $$"""{"room":{{room}},"state":null,"serverTimestamp":"2026-01-01T00:00:00Z"}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/room-1/retry", room, HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        var session = await client.JoinRoomAsync("A2BC34");
        Assert.Equal(PracticeLevel.Patrol, session.PracticeLevel);
        await session.StartMatchAsync();
        Assert.Same(session, await session.StopMatchAsync());
        Assert.Same(session, await session.RetryPracticeAsync());
        Assert.Equal(PracticeLevel.Patrol, session.PracticeLevel);
    }

    [Fact]
    public async Task Client_maps_http_errors_to_typed_api_exception()
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token-value","studentId":"student-1","expiresInSeconds":43200}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join",
                """{"error":"room_full","message":"This room is full."}""", HttpStatusCode.Conflict));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient(
            "http://localhost:8080", "RAG-7K4M-P9Q2", "Student", httpClient);

        var exception = await Assert.ThrowsAsync<GameApiException>(() => client.JoinRoomAsync("A2BC34"));

        Assert.Equal(HttpStatusCode.Conflict, exception.StatusCode);
        Assert.Equal("room_full", exception.Code);
        Assert.Equal("This room is full.", exception.Message);
    }

    [Fact]
    public async Task Wait_for_game_started_returns_only_when_own_agent_is_running()
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1","expiresInSeconds":43200}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join",
                """{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Running","configuration":{},"players":[],"activeMatchId":"match-1"}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state",
                """{"room":{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Running","configuration":{},"players":[],"activeMatchId":"match-1"},"state":{"version":1,"tick":0,"status":"Running","gameMode":"FreeForAll","remainingTime":"00:03:00","players":[{"id":"student-1","displayName":"Student","position":{"x":1,"y":1},"facing":"Up","isAlive":true}],"projectiles":[]},"serverTimestamp":"2026-01-01T00:00:00Z"}""", HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        var room = await client.JoinRoomAsync("A2BC34");

        var state = await room.WaitForGameStartedAsync();

        Assert.Equal(MatchStatus.Running, state.State!.Status);
        Assert.Single(state.State.Players, player => player.Id == client.StudentId);
    }

    [Fact]
    public async Task Wait_for_game_started_does_not_accept_a_previous_finished_match_and_can_be_cancelled()
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1","expiresInSeconds":43200}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join",
                """{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Finished","configuration":{},"players":[],"activeMatchId":"match-1"}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state",
                """{"room":{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Finished","configuration":{},"players":[],"activeMatchId":"match-1"},"state":{"version":1,"tick":1,"status":"Finished","gameMode":"FreeForAll","remainingTime":"00:00:00","players":[{"id":"student-1","displayName":"Student","position":{"x":1,"y":1},"facing":"Up","isAlive":true}],"projectiles":[]},"serverTimestamp":"2026-01-01T00:00:00Z"}""", HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        var room = await client.JoinRoomAsync("A2BC34");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => room.WaitForGameStartedAsync(cancellation.Token));
    }

    [Fact]
    public async Task Wait_for_game_started_refreshes_waiting_state_until_start()
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1","expiresInSeconds":43200}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join",
                """{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Waiting","configuration":{},"players":[],"activeMatchId":null}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state",
                """{"room":{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Waiting","configuration":{},"players":[],"activeMatchId":null},"state":null,"serverTimestamp":"2026-01-01T00:00:00Z"}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state",
                """{"room":{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Running","configuration":{},"players":[],"activeMatchId":"match-1"},"state":{"version":1,"tick":0,"status":"Running","gameMode":"FreeForAll","remainingTime":"00:03:00","players":[{"id":"student-1","displayName":"Student","position":{"x":1,"y":1},"facing":"Up","isAlive":true}],"projectiles":[]},"serverTimestamp":"2026-01-01T00:00:03Z"}""", HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        var room = await client.JoinRoomAsync("A2BC34");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var state = await room.WaitForGameStartedAsync(cancellation.Token);

        Assert.Equal("Running", state.Room.Status);
        Assert.Equal(2, handler.Requests.Count(request => request.Path.EndsWith("/state", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("move")]
    [InlineData("rotate")]
    [InlineData("shoot")]
    public async Task Blocking_actions_wait_for_their_cooldown_in_simulation_time(string action)
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1"}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join", BlockingRoom(), HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:30"), HttpStatusCode.OK),
            (HttpMethod.Post, $"/api/v1/rooms/room-1/actions/{action}", """{"success":true}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:29.900"), HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:29.850"), HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:29.300"), HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        AgentClient agent = (await client.JoinRoomAsync("A2BC34")).GetAgent();

        ActionResult result = action switch
        {
            "move" => await agent.MoveBlockingAsync(Direction.Right),
            "rotate" => await agent.RotateBlockingAsync(Direction.Right),
            "shoot" => await agent.ShootBlockingAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        Assert.True(result.Success);
        Assert.Equal(4, handler.Requests.Count(request => request.Path.EndsWith("/state", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Blocking_action_returns_rejections_without_polling()
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1"}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join", BlockingRoom(), HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:30"), HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/room-1/actions/move",
                """{"success":false,"failureReason":"Cooldown"}""", HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        AgentClient agent = (await client.JoinRoomAsync("A2BC34")).GetAgent();

        ActionResult result = await agent.MoveBlockingAsync(Direction.Right);

        Assert.False(result.Success);
        Assert.Equal(ActionFailureReason.Cooldown, result.FailureReason);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Theory]
    [InlineData("match-2", true)]
    [InlineData("match-1", false)]
    public async Task Blocking_action_surfaces_unavailable_match_or_agent_after_acceptance(string matchId, bool alive)
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1"}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join", BlockingRoom(), HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:30"), HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/room-1/actions/shoot", """{"success":true}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state",
                BlockingState("00:00:29.900", matchId, alive), HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        AgentClient agent = (await client.JoinRoomAsync("A2BC34")).GetAgent();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => agent.ShootBlockingAsync());
        Assert.Contains("Action was accepted", error.Message);
    }

    [Fact]
    public async Task Blocking_action_can_cancel_after_acceptance()
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1"}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join", BlockingRoom(), HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:30"), HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/room-1/actions/move", """{"success":true}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:29.900"), HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        AgentClient agent = (await client.JoinRoomAsync("A2BC34")).GetAgent();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => agent.MoveBlockingAsync(Direction.Right, cancellation.Token));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Blocking_actions_reject_invalid_polling_intervals_before_sending_requests(int interval)
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1"}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join", BlockingRoom(), HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        AgentClient agent = (await client.JoinRoomAsync("A2BC34")).GetAgent();

        Assert.Throws<ArgumentOutOfRangeException>(() => agent.MoveBlocking(Direction.Right, interval));
        Assert.Throws<ArgumentOutOfRangeException>(() => agent.RotateBlocking(Direction.Right, interval));
        Assert.Throws<ArgumentOutOfRangeException>(() => agent.ShootBlocking(interval));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => agent.MoveBlockingAsync(Direction.Right, interval));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => agent.RotateBlockingAsync(Direction.Right, interval));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => agent.ShootBlockingAsync(interval));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("move")]
    [InlineData("rotate")]
    [InlineData("shoot")]
    public async Task Blocking_actions_use_the_configured_polling_interval(string action)
    {
        var handler = new QueueHandler(
            (HttpMethod.Post, "/api/v1/auth/student",
                """{"accessToken":"token","studentId":"student-1"}""", HttpStatusCode.OK),
            (HttpMethod.Post, "/api/v1/rooms/join", BlockingRoom(), HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:30"), HttpStatusCode.OK),
            (HttpMethod.Post, $"/api/v1/rooms/room-1/actions/{action}", """{"success":true}""", HttpStatusCode.OK),
            (HttpMethod.Get, "/api/v1/rooms/room-1/state", BlockingState("00:00:29.900"), HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var client = new GameClient("http://localhost:8080", "test-code", "Student", httpClient);
        AgentClient agent = (await client.JoinRoomAsync("A2BC34")).GetAgent();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        Task<ActionResult> wait = action switch
        {
            "move" => agent.MoveBlockingAsync(Direction.Right, 5000, cancellation.Token),
            "rotate" => agent.RotateBlockingAsync(Direction.Right, 5000, cancellation.Token),
            "shoot" => agent.ShootBlockingAsync(5000, cancellation.Token),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Equal(5, handler.Requests.Count);
    }

    private static string BlockingRoom(string matchId = "match-1") =>
        $$"""{"roomId":"room-1","joinCode":"A2BC34","name":"Class","hostStudentId":"student-1","status":"Running","configuration":{"movementCooldown":"00:00:00.200","rotationCooldown":"00:00:00.100","shootingCooldown":"00:00:00.500"},"players":[],"activeMatchId":"{{matchId}}"}""";

    private static string BlockingState(string remainingTime, string matchId = "match-1", bool alive = true) =>
        $$"""{"room":{{BlockingRoom(matchId)}},"state":{"version":1,"tick":1,"status":"Running","gameMode":"FreeForAll","remainingTime":"{{remainingTime}}","players":[{"id":"student-1","displayName":"Student","position":{"x":1,"y":1},"facing":"Up","isAlive":{{alive.ToString().ToLowerInvariant()}}}],"projectiles":[]},"serverTimestamp":"2026-01-01T00:00:00Z"}""";

    private sealed class QueueHandler(params (HttpMethod Method, string Path, string Body, HttpStatusCode Status)[] responses)
        : HttpMessageHandler
    {
        private readonly Queue<(HttpMethod Method, string Path, string Body, HttpStatusCode Status)> queue =
            new(responses.Select(response => response.Status == default
                ? (response.Method, response.Path, response.Body, HttpStatusCode.OK)
                : response));

        public List<RequestInfo> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RequestInfo(
                request.Method,
                request.RequestUri!.AbsolutePath,
                request.Headers.Authorization?.ToString(),
                body));
            var response = queue.Dequeue();
            Assert.Equal(response.Method, request.Method);
                Assert.Equal(response.Path, request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(response.Status)
            {
                Content = new StringContent(response.Body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed record RequestInfo(HttpMethod Method, string Path, string? Authorization, string Body);
}
