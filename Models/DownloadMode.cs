using System.Text.Json.Serialization;

namespace IDM_UltraV3Pro.Models;

[JsonConverter(typeof(JsonStringEnumConverter<DownloadMode>))]
public enum DownloadMode
{
    Video,
    AudioOnly,
    BestCompatible,
    DirectFile
}
