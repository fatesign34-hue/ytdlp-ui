namespace IDM_UltraV3Pro.Models;

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 3;

    // Zero is intentional: settings created before schema versioning omitted this property.
    public int SchemaVersion { get; set; }

    public string DownloadPath { get; set; } = string.Empty;

    public int MaxConcurrentDownloads { get; set; } = 3;

    public int FragmentThreads { get; set; } = 8;

    public DownloadMode DefaultDownloadMode { get; set; } = DownloadMode.Video;

    public string PreferredResolution { get; set; } = "best";

    public string PreferredVideoContainer { get; set; } = "mp4";

    public string PreferredAudioFormat { get; set; } = "mp3";

    public bool ForceMp4 { get; set; } = true;

    public bool DownloadSubtitle { get; set; }

    public string SubtitleLanguages { get; set; } = "zh-Hans,zh,en";

    public bool DownloadThumbnail { get; set; }

    public bool DownloadPlaylist { get; set; }

    public bool UseDownloadArchive { get; set; }

    public bool UseAria2 { get; set; }

    public int Aria2Connections { get; set; } = 8;

    public bool EnableCookie { get; set; }

    public string CookieFile { get; set; } = string.Empty;

    public string BrowserCookieSource { get; set; } = "auto";

    public bool ClipboardMonitoringEnabled { get; set; }

    public ClipboardBehavior ClipboardBehavior { get; set; } = ClipboardBehavior.FillOnly;

    public int ClipboardDeduplicationSeconds { get; set; } = 300;

    public bool DebugMode { get; set; }

    public string Appearance { get; set; } = "dark";

    public string UiLanguage { get; set; } = "system";

    public string YtDlpPath { get; set; } = string.Empty;

    public string FFmpegPath { get; set; } = string.Empty;

    public string FFprobePath { get; set; } = string.Empty;

    public string Aria2Path { get; set; } = string.Empty;

    public string JavaScriptRuntimePath { get; set; } = string.Empty;

    public AppSettings Clone()
    {
        return (AppSettings)MemberwiseClone();
    }
}
