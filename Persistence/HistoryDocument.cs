using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Persistence;

public sealed class HistoryDocument
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public List<DownloadHistoryItem> Items { get; set; } = new();
}
