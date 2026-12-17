internal static class ExampleSettings
{
    // Read environment overrides first and prompt for any missing settings.
    public static (string ServerUrl, string StudentCode, string RoomCode, string DisplayName)
        ReadConnectionSettings(string defaultServerUrl = "http://localhost:3000") =>
        (
            Read("ARENA_SERVER_URL", "Server address", defaultServerUrl),
            Read("ARENA_STUDENT_CODE", "Student access code"),
            Read("ARENA_ROOM_CODE", "Room code"),
            Read("ARENA_DISPLAY_NAME", "Display name", "C# learner")
        );

    private static string Read(string variable, string label, string? defaultValue = null)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(value))
            return value.Trim();

        while (true)
        {
            Console.Write(defaultValue is null ? $"{label}: " : $"{label} [{defaultValue}]: ");
            value = Console.ReadLine();
            if (value is null)
                throw new InvalidOperationException($"No console input available for {variable}.");
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
            if (defaultValue is not null)
                return defaultValue;
            Console.WriteLine($"{label} is required.");
        }
    }
}
