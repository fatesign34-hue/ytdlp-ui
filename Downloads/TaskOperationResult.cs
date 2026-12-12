namespace IDM_UltraV3Pro.Downloads;

public sealed record TaskOperationResult(bool Succeeded, string Message)
{
    public static TaskOperationResult Success(string message) => new(true, message);

    public static TaskOperationResult Failure(string message) => new(false, message);
}
