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
