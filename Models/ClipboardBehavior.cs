using System.Text.Json.Serialization;

namespace IDM_UltraV3Pro.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ClipboardBehavior>))]
public enum ClipboardBehavior
{
    FillOnly,
    AskBeforeAdding
}
