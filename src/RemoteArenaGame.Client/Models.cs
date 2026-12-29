namespace RemoteArenaGame.Client;

/// <summary>One lobby member and whether they own the room.</summary>
public sealed record ClientRoomPlayer
{
    /// <summary>The stable student identity.</summary>
    public string StudentId { get; init; } = "";

    /// <summary>The display name chosen for this room.</summary>
    public string DisplayName { get; init; } = "";

    /// <summary>Team name, if the room uses teams.</summary>
    public string? TeamId { get; init; }

    /// <summary>Whether this player is the room host.</summary>
    public bool IsHost { get; init; }

    /// <summary>Whether this player is ready for the next match.</summary>
    public bool IsReady { get; init; }
}

/// <summary>Room metadata returned by the authoritative server.</summary>
public sealed record ClientRoom
{
    /// <summary>Stable room identifier used by API calls.</summary>
    public string RoomId { get; init; } = "";

    /// <summary>Short code students share to join the room.</summary>
    public string JoinCode { get; init; } = "";

    /// <summary>Human-readable room name.</summary>
    public string Name { get; init; } = "";

    /// <summary>Student identity that controls host-only operations.</summary>
    public string HostStudentId { get; init; } = "";

    /// <summary>Room lifecycle state captured in this snapshot: Waiting, Running, or Finished.</summary>
    public string Status { get; init; } = "";

    /// <summary>Server-validated settings for this room.</summary>
    public RemoteArenaGame.Core.MatchConfiguration Configuration { get; init; } = new();

    /// <summary>Students registered in the room.</summary>
    public IReadOnlyList<ClientRoomPlayer> Players { get; init; } = [];

    /// <summary>Most recent match ID, or null if no match has started in this server runtime.</summary>
    public string? ActiveMatchId { get; init; }

    /// <summary>Server UTC time at which the current countdown ends, if any.</summary>
    public DateTimeOffset? CountdownEndsAt { get; init; }

    /// <summary>Selected level in a personal practice room, otherwise null.</summary>
    public RemoteArenaGame.Core.PracticeLevel? PracticeLevel { get; init; }

    /// <summary>Whether this snapshot's room status is Running; this property does not fetch new state.</summary>
    /// <remarks>The room status can differ from the match simulation status if saving the result is delayed or fails.</remarks>
    public bool IsRunning => Status == "Running";
}

/// <summary>A room lobby and optional immutable game snapshot.</summary>
public sealed record ClientRoomState
{
    /// <summary>Room information captured when this snapshot was fetched.</summary>
    public ClientRoom Room { get; init; } = new();

    /// <summary>Latest match snapshot, or null if no match has started in this server runtime.</summary>
    /// <remarks>A finished match snapshot may remain while waiting for the next round.</remarks>
    public RemoteArenaGame.Core.GameSnapshot? State { get; init; }

    /// <summary>UTC server time at which this room snapshot was assembled.</summary>
    public DateTimeOffset ServerTimestamp { get; init; }
}

/// <summary>HTTP/API failure; ordinary in-game rejections are returned as action results.</summary>
public sealed class GameApiException : Exception
{
    /// <summary>Creates a structured HTTP failure.</summary>
    /// <param name="statusCode">HTTP status code returned by the server.</param>
    /// <param name="code">Stable server error identifier, or a generic HTTP error identifier.</param>
    /// <param name="message">Human-readable error message.</param>
    public GameApiException(System.Net.HttpStatusCode statusCode, string code, string message)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }

    /// <summary>HTTP status code returned by the server.</summary>
    public System.Net.HttpStatusCode StatusCode { get; }

    /// <summary>Stable API error identifier.</summary>
    public string Code { get; }
}

/// <summary>Public map definition that can be sent when creating or configuring a room.</summary>
public sealed record MapDefinition
{
    /// <summary>Number of grid columns.</summary>
    public int Width { get; init; }

    /// <summary>Number of grid rows.</summary>
    public int Height { get; init; }

    /// <summary>Cells occupied by blocking obstacles.</summary>
    public IReadOnlyList<RemoteArenaGame.Core.GridPosition> Obstacles { get; init; } = [];

    /// <summary>Cells where agents may spawn.</summary>
    public IReadOnlyList<RemoteArenaGame.Core.GridPosition> SpawnPoints { get; init; } = [];
}
