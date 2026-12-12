using System.Text.Json.Serialization;

namespace IDM_UltraV3Pro.Models.Dependencies;

[JsonConverter(typeof(JsonStringEnumConverter<DependencyArchiveType>))]
public enum DependencyArchiveType
{
    None,
    Zip
}
