namespace IDM_UltraV3Pro.Processes;

public sealed class ProcessRequest
{
    public required string FileName { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();

    public string? WorkingDirectory { get; init; }

    public IReadOnlyDictionary<string, string?> EnvironmentVariables { get; init; } =
        new Dictionary<string, string?>();

    public TimeSpan? Timeout { get; init; }

    public int MaximumCapturedCharacters { get; init; } = 256 * 1024;
}
