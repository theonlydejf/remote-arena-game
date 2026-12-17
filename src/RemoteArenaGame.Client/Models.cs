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

    /// <summary>Current room lifecycle state.</summary>
    public string Status { get; init; } = "";

    /// <summary>Server-validated settings for this room.</summary>
    public RemoteArenaGame.Core.MatchConfiguration Configuration { get; init; } = new();

    /// <summary>Students registered in the room.</summary>
    public IReadOnlyList<ClientRoomPlayer> Players { get; init; } = [];

    /// <summary>Current match ID, if a match has started.</summary>
    public string? ActiveMatchId { get; init; }

    /// <summary>Server UTC time at which the current countdown ends, if any.</summary>
    public DateTimeOffset? CountdownEndsAt { get; init; }

    /// <summary>Whether the room currently has a running match.</summary>
    public bool IsRunning => Status == "Running";
}

/// <summary>A room lobby and optional immutable game snapshot.</summary>
public sealed record ClientRoomState
{
    /// <summary>Room information.</summary>
    public ClientRoom Room { get; init; } = new();

    /// <summary>Current match snapshot; null until a match starts.</summary>
    public RemoteArenaGame.Core.GameSnapshot? State { get; init; }

    /// <summary>UTC server time at which this room snapshot was assembled.</summary>
    public DateTimeOffset ServerTimestamp { get; init; }
}

/// <summary>HTTP/API failure; ordinary in-game rejections are returned as action results.</summary>
public sealed class GameApiException : Exception
{
    /// <summary>Creates a structured HTTP failure.</summary>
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
