using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using RemoteArenaGame.Core;
using RemoteArenaGame.Server;
using RemoteArenaGame.Server.Persistence;
using RemoteArenaGame.Server.Rooms;
using RemoteArenaGame.Server.Realtime;
using RemoteArenaGame.Server.Security;

if (args.Length > 0 && string.Equals(args[0], "admin", StringComparison.OrdinalIgnoreCase))
{
    await RunAdminCommandAsync(args[1..]);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://127.0.0.1:8080");
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16 * 1024);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
});
builder.Services.AddOpenApi();

var connectionString = Environment.GetEnvironmentVariable("ARENA_CONNECTION_STRING")
    ?? builder.Configuration.GetConnectionString("Arena")
    ?? "Data Source=remote-arena.db";
builder.Services.AddDbContextFactory<ArenaDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddSingleton<StudentIdentityService>();
builder.Services.AddSingleton<RoomService>();
builder.Services.AddHostedService<SimulationHostedService>();
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddHostedService<SnapshotBroadcastService>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("classroom", policy =>
    {
        var origins = (Environment.GetEnvironmentVariable("ARENA_ALLOWED_ORIGINS") ?? "http://localhost:5173")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("api", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Items.TryGetValue(StudentIdentityContext.ItemKey, out var studentId) && studentId is string id
            ? $"student:{id}"
            : $"ip:{context.Connection.RemoteIpAddress}",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = context.Items.ContainsKey(StudentIdentityContext.ItemKey) ? 600 : 120,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("student-auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
});

var app = builder.Build();
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (exception is RoomOperationException roomError)
    {
        context.Response.StatusCode = roomError.StatusCode;
        await context.Response.WriteAsJsonAsync(new
        {
            error = roomError.Code,
            message = roomError.Message,
            traceId = context.TraceIdentifier
        });
        return;
    }

    if (exception is not null)
        app.Logger.LogError(exception, "Unhandled request failure. TraceId {TraceId}", context.TraceIdentifier);
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new
    {
        error = "internal_error",
        message = "The request could not be completed.",
        traceId = context.TraceIdentifier
    });
}));
app.UseCors("classroom");
app.UseMiddleware<StudentIdentificationMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<StudentAuthenticationMiddleware>();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ArenaDbContext>>();
    await using var db = await database.CreateDbContextAsync();
    await db.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<RoomService>().InitializeAsync(CancellationToken.None);
}

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

var api = app.MapGroup("/api/v1").RequireRateLimiting("api");
api.MapPost("/auth/student", async (
        StudentAuthenticationRequest request,
        StudentIdentityService identity,
        CancellationToken cancellationToken) =>
    {
        var authenticated = await identity.AuthenticateAsync(request.StudentCode, cancellationToken);
        if (authenticated is null)
            return Results.Unauthorized();
        return Results.Ok(new StudentAuthenticationResponse(
            authenticated.Value.Token,
            authenticated.Value.StudentId,
            StudentIdentityService.TokenLifetimeSeconds));
    })
    .RequireRateLimiting("student-auth")
    .WithName("AuthenticateStudent")
    .WithSummary("Exchange a teacher-issued access code for a short-lived API token.");

api.MapPost("/rooms", async (
        CreateRoomRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
    {
        var room = await rooms.CreateRoomAsync(httpContext.GetRequiredStudentId(), request, cancellationToken);
        return Results.Created($"/api/v1/rooms/{room.RoomId}", room);
    })
    .WithName("CreateRoom");

api.MapPost("/practice", async (OpenPracticeRequest request, HttpContext context,
        RoomService rooms, CancellationToken cancellationToken) =>
        Results.Ok(await rooms.OpenPracticeAsync(context.GetRequiredStudentId(), request.DisplayName, cancellationToken)))
    .WithName("OpenPersonalPractice");

api.MapGet("/practice/progress", async (HttpContext context, RoomService rooms, CancellationToken cancellationToken) =>
        Results.Ok(await rooms.GetPracticeProgressAsync(context.GetRequiredStudentId(), cancellationToken)))
    .WithName("GetPersonalPracticeProgress");

api.MapPut("/rooms/{roomId}/practice", async (string roomId, SelectPracticeRequest request,
        HttpContext context, RoomService rooms, CancellationToken cancellationToken) =>
        Results.Ok(await rooms.SelectPracticeAsync(roomId, context.GetRequiredStudentId(), request.Level, cancellationToken)))
    .WithName("SelectPracticeLevel");

api.MapPost("/rooms/{roomId}/retry", async (string roomId, HttpContext context,
        RoomService rooms, CancellationToken cancellationToken) =>
        Results.Ok(await rooms.SetReadyAsync(roomId, context.GetRequiredStudentId(), true, cancellationToken, retryPractice: true)))
    .WithName("RetryPractice");

api.MapPost("/rooms/join", async (
        JoinRoomRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.JoinRoomAsync(
            httpContext.GetRequiredStudentId(), request, cancellationToken)))
    .WithName("JoinRoom");

api.MapGet("/spectate/{joinCode}", async (
            string joinCode,
            RoomService rooms,
            CancellationToken cancellationToken) =>
        await rooms.GetRoomByJoinCodeAsync(joinCode, cancellationToken) is { } room
            ? Results.Ok(room)
            : Results.NotFound())
        .WithName("FindRoomForSpectating")
        .WithSummary("Resolve a shared room code for read-only spectators.");

api.MapGet("/rooms/{roomId}", async (
        string roomId,
        HttpContext context,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.GetRoomAsync(roomId, cancellationToken, context.GetRequiredStudentId())))
    .WithName("GetRoom");

api.MapGet("/rooms/{roomId}/map", async (
        string roomId,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.GetMapAsync(roomId, cancellationToken)))
    .WithName("GetRoomMap");

api.MapGet("/rooms/{roomId}/state", async (
        string roomId,
        HttpContext context,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.GetStateAsync(roomId, cancellationToken, context.GetStudentId())))
    .WithName("GetRoomState");

api.MapPut("/rooms/{roomId}/teams", async (
        string roomId,
        AssignTeamsRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.UpdateTeamsAsync(
            roomId, httpContext.GetRequiredStudentId(), request, cancellationToken)))
    .WithName("AssignTeams");

api.MapPut("/rooms/{roomId}/settings", async (
        string roomId,
        UpdateRoomSettingsRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.UpdateSettingsAsync(
            roomId, httpContext.GetRequiredStudentId(), request, cancellationToken)))
    .WithName("UpdateRoomSettings");

api.MapPost("/rooms/{roomId}/start", async (
        string roomId,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.StartMatchAsync(
            roomId, httpContext.GetRequiredStudentId(), cancellationToken)))
    .WithName("StartMatch");

api.MapPost("/rooms/{roomId}/stop", async (
        string roomId,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.StopMatchAsync(
            roomId, httpContext.GetRequiredStudentId(), cancellationToken)))
    .WithName("StopMatch")
    .WithSummary("End a running match without a winner. Only the room host may stop it.");

api.MapPut("/rooms/{roomId}/ready", async (
        string roomId,
        UpdateReadyRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
        Results.Ok(await rooms.SetReadyAsync(
            roomId, httpContext.GetRequiredStudentId(), request.IsReady, cancellationToken)))
    .WithName("UpdateReady")
    .WithSummary("Start a three-second countdown once enough players have joined and all are ready.");

api.MapPost("/rooms/{roomId}/actions/move", async (
        string roomId,
        MoveActionRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
    {
        ValidateCommandId(request.CommandId);
        return Results.Ok(await rooms.MoveAsync(
            roomId, httpContext.GetRequiredStudentId(), request.Direction, request.CommandId, cancellationToken));
    })
    .WithName("MoveAgent");

api.MapPost("/rooms/{roomId}/actions/rotate", async (
        string roomId,
        RotateActionRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
    {
        ValidateCommandId(request.CommandId);
        return Results.Ok(await rooms.RotateAsync(
            roomId, httpContext.GetRequiredStudentId(), request.Direction, request.CommandId, cancellationToken));
    })
    .WithName("RotateAgent");

api.MapPost("/rooms/{roomId}/actions/shoot", async (
        string roomId,
        ShootActionRequest request,
        HttpContext httpContext,
        RoomService rooms,
        CancellationToken cancellationToken) =>
    {
        ValidateCommandId(request.CommandId);
        return Results.Ok(await rooms.ShootAsync(
            roomId, httpContext.GetRequiredStudentId(), request.CommandId, cancellationToken));
    })
    .WithName("ShootProjectile");

api.MapGet("/leaderboard", async (
        IDbContextFactory<ArenaDbContext> factory,
        CancellationToken cancellationToken) =>
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var rows = await (
            from participant in db.MatchParticipants
            join match in db.Matches on participant.MatchId equals match.Id
            where match.PracticeLevel == null && match.CompletedAt != null && match.Participants.Count > 1
            select new
            {
                participant.StudentId,
                participant.DisplayName,
                participant.Hits,
                participant.EliminationReason,
                Wins = (participant.StudentId == match.WinnerStudentId) ||
                       (participant.TeamId != null && participant.TeamId == match.WinningTeamId)
            }).ToListAsync(cancellationToken);

        var leaderboard = rows.GroupBy(row => new { row.StudentId, row.DisplayName })
            .Select(group => new
            {
                group.Key.StudentId,
                group.Key.DisplayName,
                Wins = group.Count(row => row.Wins),
                Matches = group.Count(),
                Hits = group.Sum(row => row.Hits),
                Eliminations = group.Count(row => row.EliminationReason is not null)
            })
            .OrderByDescending(row => row.Wins)
            .ThenByDescending(row => row.Hits)
            .ThenByDescending(row => row.Matches)
            .ThenBy(row => row.StudentId, StringComparer.Ordinal)
            .Take(100)
            .ToArray();
        return Results.Ok(leaderboard);
    })
    .WithName("GetLeaderboard");

api.MapGet("/matches/{matchId}", async (
        string matchId,
        HttpContext context,
        IDbContextFactory<ArenaDbContext> factory,
        CancellationToken cancellationToken) =>
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var match = await db.Matches.Include(m => m.Participants)
            .SingleOrDefaultAsync(m => m.Id == matchId, cancellationToken);
        if (match?.PracticeLevel is not null &&
            !match.Participants.Any(p => p.StudentId == context.GetRequiredStudentId()))
            return Results.NotFound();
        return match is null ? Results.NotFound() : Results.Ok(match);
    })
    .WithName("GetMatchResult");

app.MapHub<ArenaHub>("/hubs/arena");

app.Run();

static void ValidateCommandId(string? commandId)
{
    if (string.IsNullOrWhiteSpace(commandId) || commandId.Length > 128 || commandId.Any(char.IsControl))
        throw new RoomOperationException(400, "invalid_command_id", "Command IDs must contain 1–128 printable characters.");
}

static async Task RunAdminCommandAsync(string[] adminArgs)
{
    if (adminArgs.Length == 0)
    {
        Console.Error.WriteLine("Usage: admin issue-code [student label] | admin replace-code <student-id> | admin revoke-code <student-id>");
        Environment.ExitCode = 2;
        return;
    }

    var connectionString = Environment.GetEnvironmentVariable("ARENA_CONNECTION_STRING")
        ?? "Data Source=remote-arena.db";
    var hostBuilder = Host.CreateApplicationBuilder();
    hostBuilder.Services.AddDbContextFactory<ArenaDbContext>(options => options.UseSqlite(connectionString));
    hostBuilder.Services.AddSingleton<StudentIdentityService>();
    using var host = hostBuilder.Build();
    var contexts = host.Services.GetRequiredService<IDbContextFactory<ArenaDbContext>>();
    await using (var db = await contexts.CreateDbContextAsync())
        await db.Database.MigrateAsync();

    var identities = host.Services.GetRequiredService<StudentIdentityService>();
    switch (adminArgs[0])
    {
        case "issue-code":
        {
            var label = adminArgs.Length > 1 ? string.Join(' ', adminArgs[1..]) : null;
            var issued = await identities.CreateCodeAsync(label, CancellationToken.None);
            Console.WriteLine($"Student ID: {issued.StudentId}");
            Console.WriteLine($"Access code (shown once): {issued.Code}");
            break;
        }
        case "revoke-code" when adminArgs.Length == 2:
            if (!await identities.RevokeAsync(adminArgs[1], CancellationToken.None))
            {
                Console.Error.WriteLine("No active access code found for that student ID.");
                Environment.ExitCode = 1;
                return;
            }
            Console.WriteLine("Student access code revoked.");
            break;
        case "replace-code" when adminArgs.Length == 2:
        {
            var code = await identities.ReplaceCodeAsync(adminArgs[1], CancellationToken.None);
            Console.WriteLine($"Access code replaced (shown once): {code}");
            break;
        }
        default:
            Console.Error.WriteLine("Usage: admin issue-code [student label] | admin replace-code <student-id> | admin revoke-code <student-id>");
            Environment.ExitCode = 2;
            break;
    }
}
