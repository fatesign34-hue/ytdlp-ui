namespace IDM_UltraV3Pro.Downloads;

public sealed record TaskOperationResult(bool Succeeded, string Message)
{
    internal string? MessageKey { get; init; }

    internal static TaskOperationResult Localized(bool success, string key) =>
        new(success, Infrastructure.UiText.Get(key)) { MessageKey = key };

    public static TaskOperationResult Success(string message) => new(true, message);

    public static TaskOperationResult Failure(string message) => new(false, message);
}
