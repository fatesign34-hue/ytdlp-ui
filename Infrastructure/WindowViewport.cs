using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace IDM_UltraV3Pro.Infrastructure;

/// <summary>Fit the client area without giving virtualized lists an unbounded measure.</summary>
[ContentProperty(nameof(Surface))]
public sealed class WindowViewport : ScrollViewer
{
    private readonly Decorator _surface = new();

    public WindowViewport()
    {
        Focusable = false;
        CanContentScroll = false;
        HorizontalScrollBarVisibility = VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = _surface;
    }

    public UIElement Surface
    {
        get => _surface.Child;
        set => _surface.Child = value;
    }

    public Size LayoutFloor { get; set; }

    internal static double ScaleFor(Size client, Size floor) =>
        Math.Clamp(Math.Min(client.Width / floor.Width, client.Height / floor.Height), 0.8, 1);

    protected override Size MeasureOverride(Size available)
    {
        if (LayoutFloor.Width > 0 && LayoutFloor.Height > 0 &&
            double.IsFinite(available.Width) && double.IsFinite(available.Height))
        {
            double scale = ScaleFor(available, LayoutFloor);
            bool horizontal = available.Width < LayoutFloor.Width * scale - 0.01;
            bool vertical = available.Height < LayoutFloor.Height * scale - 0.01;
            double width = available.Width - (vertical ? SystemParameters.VerticalScrollBarWidth : 0);
            double height = available.Height - (horizontal ? SystemParameters.HorizontalScrollBarHeight : 0);
            _surface.Width = Math.Max(LayoutFloor.Width, width / scale);
            _surface.Height = Math.Max(LayoutFloor.Height, height / scale);
            if (_surface.LayoutTransform.Value.M11 != scale)
            {
                _surface.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
            }
        }

        return base.MeasureOverride(available);
    }
}
