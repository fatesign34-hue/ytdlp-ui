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
    double? TotalBitrate,
    bool IsEstimated = false,
    string? DynamicRange = null,
    string? Language = null)
{
    // Progressive files can carry dimensions without codec tags. "none" is explicit, not missing.
    public bool HasVideo => HasCodec(VideoCodec)
        || (string.IsNullOrWhiteSpace(VideoCodec) && Height is > 0
            && Extension?.ToLowerInvariant() is "mp4" or "webm" or "mkv" or "mov" or "m4v");
    public bool HasAudio => HasCodec(AudioCodec);
    internal bool AudioUnknown => HasVideo && string.IsNullOrWhiteSpace(AudioCodec);
    internal bool VideoOnly => HasVideo && !HasAudio && !AudioUnknown;

    // Never interpret a format expression supplied by a remote extractor.
    internal bool IsSelectable => FormatId.Length is > 0 and <= 100
        && char.IsAsciiLetterOrDigit(FormatId[0])
        && FormatId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
        && FormatId is not ("all" or "mergeall" or "best" or "worst" or "bestvideo" or "bestaudio"
            or "worstvideo" or "worstaudio" or "b" or "w" or "bv" or "ba" or "wv" or "wa")
        && (HasVideo || HasAudio);

    private static bool HasCodec(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Equals("none", StringComparison.OrdinalIgnoreCase);
}
