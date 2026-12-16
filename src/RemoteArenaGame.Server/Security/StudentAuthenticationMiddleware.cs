namespace RemoteArenaGame.Server.Security;

public sealed class StudentAuthenticationMiddleware(
    RequestDelegate next,
    StudentIdentityService identityService)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var pathSegments = context.Request.Path.Value?
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        var publicSpectatorRead =
            context.Request.Method == HttpMethods.Get &&
            (pathSegments is { Length: 4 } &&
             pathSegments[0] == "api" &&
             pathSegments[1] == "v1" &&
             pathSegments[2] == "spectate" ||
             pathSegments is { Length: 5 } &&
             pathSegments[0] == "api" &&
             pathSegments[1] == "v1" &&
             pathSegments[2] == "rooms" &&
             pathSegments[4] is "state" or "map");

        if (!context.Request.Path.StartsWithSegments("/api/v1") ||
            context.Request.Path.Equals("/api/v1/auth/student", StringComparison.OrdinalIgnoreCase) ||
            publicSpectatorRead)
        {
            await next(context);
            return;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        string? studentId = null;
        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = authorization["Bearer ".Length..].Trim();
            studentId = await identityService.ResolveActiveAsync(token, context.RequestAborted);
        }

        if (studentId is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "authentication_required",
                message = "Authenticate with a valid student access code."
            });
            return;
        }

        context.Items[StudentIdentityContext.ItemKey] = studentId;
        await next(context);
    }
}

public static class StudentIdentityContext
{
    internal const string ItemKey = "RemoteArena.StudentId";

    public static string GetRequiredStudentId(this HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) && value is string studentId
            ? studentId
            : throw new InvalidOperationException("Authenticated student identity is missing.");
}
