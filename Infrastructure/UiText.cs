using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

namespace IDM_UltraV3Pro.Infrastructure;

/// <summary>Offline UI strings. Never change the culture used for filenames, parsing or yt-dlp arguments.</summary>
public sealed class UiText : INotifyPropertyChanged
{
    public sealed record Choice(string Code, string Name)
    {
        public override string ToString() => Name;
    }

    public static IReadOnlyList<Choice> Languages { get; } =
    [
        new("zh-Hans", "简体中文"), new("zh-Hant", "繁體中文"), new("en", "English"),
        new("ja", "日本語"), new("ko", "한국어"), new("es", "Español"), new("fr", "Français"),
        new("de", "Deutsch"), new("pt-BR", "Português (Brasil)"), new("ru", "Русский")
    ];

    private static readonly Dictionary<string, string> English = Load("en");
    public static UiText Current { get; } = new();
    private volatile Dictionary<string, string> _strings = Load("zh-Hans");
    private UiText() { }

    public string Code { get; private set; } = "zh-Hans";
    public event PropertyChangedEventHandler? PropertyChanged;
    public string this[string key] => _strings.GetValueOrDefault(key) ?? English.GetValueOrDefault(key) ?? key;
    public static string Get(string key) => Current[key];
    public static string EnumLabel(string value) => Get(value switch
    {
        "best" => "Best",
        "auto" => "Automatic",
        "Created" => "New",
        "PartialSuccess" => "Partial",
        _ => value
    });
    public static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Current[key], args);

    internal static string Normalize(string? code) =>
        Languages.FirstOrDefault(item => item.Code.Equals(code, StringComparison.OrdinalIgnoreCase))?.Code ?? "system";

    internal static string Resolve(string? code, string system)
    {
        string selected = Normalize(code);
        if (selected != "system")
        {
            return selected;
        }

        var parts = system.ToLowerInvariant().Split('-');
        return parts[0] switch
        {
            "zh" when parts.Contains("hant") || parts.Any(p => p is "tw" or "hk" or "mo") => "zh-Hant",
            "zh" => "zh-Hans",
            "pt" => "pt-BR",
            _ => Normalize(parts[0]) is "system" ? "en" : parts[0]
        };
    }

    internal void Apply(string? code)
    {
        string next = Resolve(code, CultureInfo.CurrentUICulture.Name);
        if (next == Code)
        {
            return;
        }

        _strings = next == "en" ? English : Load(next);
        Code = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Code)));
    }

    internal static Dictionary<string, string> Load(string code)
    {
        using Stream? data = typeof(UiText).Assembly.GetManifestResourceStream($"IDM.Locales.{code}.json");
        return data == null ? throw new InvalidDataException($"Missing language: {code}")
            : JsonSerializer.Deserialize<Dictionary<string, string>>(data)
                ?? throw new InvalidDataException($"Empty language: {code}");
    }
}
