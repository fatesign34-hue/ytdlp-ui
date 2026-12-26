using IDM_UltraV3Pro.Infrastructure;

namespace IDM_UltraV3Pro.ViewModels;

internal sealed class StreamFilter : ObservableObject
{
    private readonly Func<TrackRow, string> _value;
    private readonly Action _refresh;
    private string _selected;

    public StreamFilter(string key, IReadOnlyList<TrackRow> rows, Func<TrackRow, string> value, Action refresh)
    {
        _value = value;
        _refresh = refresh;
        Label = UiText.Get(key);
        _selected = Label;
        Choices = [_selected, .. rows.Select(value).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public string Label { get; }
    public IReadOnlyList<string> Choices { get; }
    public string Selected
    {
        get => _selected;
        set
        {
            if (value != null && SetProperty(ref _selected, value))
            {
                _refresh();
            }
        }
    }

    internal bool Matches(TrackRow row) =>
        Selected == Choices[0] || Selected.Equals(_value(row), StringComparison.OrdinalIgnoreCase);

    internal void Reset() => Selected = Choices[0];
}
