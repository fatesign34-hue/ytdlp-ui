namespace IDM_UltraV3Pro.Downloads;

public sealed record MediaProcessResult(
    bool Succeeded,
    string? OutputPath,
    string? ErrorCode,
    string? ErrorMessage,
    bool WasCancelled = false);
