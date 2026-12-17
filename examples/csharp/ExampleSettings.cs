internal static class ExampleSettings
{
    public static string Read(string variable, string label, string? defaultValue = null)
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
