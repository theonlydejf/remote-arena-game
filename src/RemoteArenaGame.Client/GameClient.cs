using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RemoteArenaGame.Core;

namespace RemoteArenaGame.Client;

/// <summary>Authenticated API client for creating rooms and joining classroom matches.</summary>
public sealed class GameClient : IDisposable
{
    private static readonly HttpClient SharedHttpClient = new();
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private readonly HttpClient httpClient;
    private readonly bool ownsHttpClient;
    private readonly string serverUrl;
    private readonly string studentCode;
    private readonly string displayName;
    private readonly TimeSpan timeout;
    private readonly SemaphoreSlim authenticationGate = new(1, 1);
    private string? accessToken;
    private string? studentId;

    /// <summary>Creates a client. Authentication occurs on the first API call.</summary>
    public GameClient(
        string serverUrl,
        string studentCode,
        string displayName,
        TimeSpan? timeout = null)
    {
        this.serverUrl = NormalizeServerUrl(serverUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(studentCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        this.studentCode = studentCode;
        this.displayName = displayName;
        httpClient = SharedHttpClient;
        this.timeout = timeout ?? TimeSpan.FromSeconds(30);
        if (this.timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
    }

    /// <summary>Creates a client that uses the supplied HTTP transport.</summary>
    public GameClient(
        string serverUrl,
        string studentCode,
        string displayName,
        HttpClient httpClient,
        TimeSpan? timeout = null)
    {
        this.serverUrl = NormalizeServerUrl(serverUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(studentCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        this.studentCode = studentCode;
        this.displayName = displayName;
        this.httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this.timeout = timeout ?? TimeSpan.FromSeconds(30);
        if (this.timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        ownsHttpClient = false;
    }

    /// <summary>Gets the server-issued student identifier after authentication.</summary>
    public string? StudentId => studentId;

    /// <summary>Authenticates and creates a room.</summary>
    public ClientRoomSession CreateRoom(
        string name,
        MatchConfiguration? configuration = null,
        MapDefinition? map = null,
        string? teamId = null) =>
        CreateRoomAsync(name, configuration, map, teamId).GetAwaiter().GetResult();

    /// <summary>Authenticates and creates a room asynchronously.</summary>
    public async Task<ClientRoomSession> CreateRoomAsync(
        string name,
        MatchConfiguration? configuration = null,
        MapDefinition? map = null,
        string? teamId = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureAuthenticatedAsync(cancellationToken).ConfigureAwait(false);
        var response = await SendAsync<CreateRoomRequest, RoomResponse>(
            HttpMethod.Post,
            "api/v1/rooms",
            new CreateRoomRequest(name, displayName, configuration, map, teamId),
            cancellationToken).ConfigureAwait(false);
        return new ClientRoomSession(this, ToClientRoom(response));
    }

    /// <summary>Joins a room by its classroom-friendly join code.</summary>
    public ClientRoomSession JoinRoom(string joinCode, string? teamId = null) =>
        JoinRoomAsync(joinCode, teamId).GetAwaiter().GetResult();

    /// <summary>Joins a room asynchronously.</summary>
    public async Task<ClientRoomSession> JoinRoomAsync(
        string joinCode,
        string? teamId = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureAuthenticatedAsync(cancellationToken).ConfigureAwait(false);
        var response = await SendAsync<JoinRoomRequest, RoomResponse>(
            HttpMethod.Post,
            "api/v1/rooms/join",
            new JoinRoomRequest(joinCode, displayName, teamId),
            cancellationToken).ConfigureAwait(false);
        return new ClientRoomSession(this, ToClientRoom(response));
    }

    /// <summary>Connects to an existing room whose ID is already known.</summary>
    public ClientRoomSession ConnectRoom(string roomId) =>
        ConnectRoomAsync(roomId).GetAwaiter().GetResult();

    /// <summary>Fetches a room by ID and creates a client-side session.</summary>
    public async Task<ClientRoomSession> ConnectRoomAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        var response = await GetAsync<RoomResponse>(
            $"api/v1/rooms/{Uri.EscapeDataString(roomId)}", cancellationToken).ConfigureAwait(false);
        return new ClientRoomSession(this, ToClientRoom(response));
    }

    internal async Task EnsureAuthenticatedAsync(CancellationToken cancellationToken)
    {
        if (accessToken is not null)
            return;

        await authenticationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (accessToken is not null)
                return;
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            using var response = await httpClient.PostAsJsonAsync(
                BuildUri("api/v1/auth/student"),
                new StudentAuthenticationRequest(studentCode),
                JsonOptions,
                timeoutSource.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw await ReadApiExceptionAsync(response, timeoutSource.Token).ConfigureAwait(false);

            var auth = await response.Content.ReadFromJsonAsync<StudentAuthenticationResponse>(
                JsonOptions, timeoutSource.Token).ConfigureAwait(false)
                ?? throw new JsonException("The authentication endpoint returned an empty response.");
            accessToken = auth.AccessToken;
            studentId = auth.StudentId;
        }
        finally
        {
            authenticationGate.Release();
        }
    }

    internal async Task<TResponse> SendAsync<TRequest, TResponse>(
        HttpMethod method,
        string path,
        TRequest? payload,
        CancellationToken cancellationToken)
    {
        await EnsureAuthenticatedAsync(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(method, BuildUri(path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (payload is not null)
            request.Content = JsonContent.Create(payload, options: JsonOptions);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        using var response = await httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw await ReadApiExceptionAsync(response, timeoutSource.Token).ConfigureAwait(false);

        return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions, timeoutSource.Token)
            .ConfigureAwait(false)
            ?? throw new JsonException($"The API returned an empty response for '{path}'.");
    }

    internal Task<TResponse> GetAsync<TResponse>(string path, CancellationToken cancellationToken) =>
        SendAsync<object, TResponse>(HttpMethod.Get, path, null, cancellationToken);

    internal Uri BuildUri(string path) => new(new Uri(serverUrl), path);

    internal static ClientRoom ToClientRoom(RoomResponse room) =>
        new()
        {
            RoomId = room.RoomId,
            JoinCode = room.JoinCode,
            Name = room.Name,
            HostStudentId = room.HostStudentId,
            Status = room.Status,
            Configuration = room.Configuration,
            Players = room.Players,
            ActiveMatchId = room.ActiveMatchId,
            CountdownEndsAt = room.CountdownEndsAt
        };

    /// <summary>Disposes client synchronization resources.</summary>
    public void Dispose()
    {
        authenticationGate.Dispose();
        if (ownsHttpClient)
            httpClient.Dispose();
    }

    private static string NormalizeServerUrl(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Server URL must be an absolute HTTP or HTTPS URL.", nameof(value));
        return uri.AbsoluteUri.TrimEnd('/') + "/";
    }

    private static async Task<GameApiException> ReadApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ApiError>(
                JsonOptions, cancellationToken).ConfigureAwait(false);
            return new GameApiException(response.StatusCode, error?.Error ?? "http_error",
                error?.Message ?? $"The server returned HTTP {(int)response.StatusCode}.");
        }
        catch (JsonException)
        {
            return new GameApiException(response.StatusCode, "http_error",
                $"The server returned HTTP {(int)response.StatusCode}.");
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record StudentAuthenticationRequest(string StudentCode);
    private sealed record StudentAuthenticationResponse(string AccessToken, string StudentId, int ExpiresInSeconds);
    private sealed record CreateRoomRequest(
        string Name, string DisplayName, MatchConfiguration? Configuration, MapDefinition? Map, string? TeamId);
    private sealed record JoinRoomRequest(string JoinCode, string DisplayName, string? TeamId);
    private sealed record ApiError(string? Error, string? Message);
    internal sealed record RoomResponse(
        string RoomId,
        string JoinCode,
        string Name,
        string HostStudentId,
        string Status,
        MatchConfiguration Configuration,
        IReadOnlyList<ClientRoomPlayer> Players,
        string? ActiveMatchId,
        DateTimeOffset? CountdownEndsAt = null);
}
