namespace IDM_UltraV3Pro.Downloads;

public sealed record MediaProbeResult(
    TimeSpan? Duration,
    long? FileSize,
    string? FormatName,
    IReadOnlyList<MediaStreamInfo> Streams);

public sealed record MediaStreamInfo(
    int Index,
    string? CodecType,
    string? CodecName,
    int? Width,
    int? Height,
    int? Channels,
    string? Language);
