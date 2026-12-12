namespace IDM_UltraV3Pro.Downloads;

public sealed record MediaFormatInfo(
    string FormatId,
    string Description,
    string? Extension,
    int? Width,
    int? Height,
    double? FramesPerSecond,
    string? VideoCodec,
    string? AudioCodec,
    long? FileSize,
    double? TotalBitrate);
