namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed record FileDownloadResult(
    bool Success,
    bool Cancelled,
    string DestinationPath,
    long BytesWritten,
    long? ExpectedBytes,
    int Attempts,
    string? ErrorMessage)
{
    public string? ErrorCode { get; init; }
}
