using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace IDM_UltraV3Pro.Infrastructure;

/// <summary>Keep normal windows within the current monitor's work area, excluding the taskbar.</summary>
public static class WindowWorkArea
{
    private static readonly DependencyProperty OriginalMinimumProperty = DependencyProperty.RegisterAttached(
        "OriginalMinimum", typeof(Size), typeof(WindowWorkArea), new PropertyMetadata(Size.Empty));

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(WindowWorkArea), new PropertyMetadata(false, Changed));

    public static bool GetEnabled(Window window) => (bool)window.GetValue(EnabledProperty);
    public static void SetEnabled(Window window, bool value) => window.SetValue(EnabledProperty, value);

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Window window)
        {
            return;
        }

        window.Loaded -= OnLoaded;
        window.DpiChanged -= OnDpiChanged;
        window.StateChanged -= OnStateChanged;
        if ((bool)args.NewValue)
        {
            window.Loaded += OnLoaded;
            window.DpiChanged += OnDpiChanged;
            window.StateChanged += OnStateChanged;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs args)
    {
        var window = (Window)sender;
        if (((Size)window.GetValue(OriginalMinimumProperty)).IsEmpty)
        {
            window.SetValue(OriginalMinimumProperty, new Size(window.MinWidth, window.MinHeight));
        }

        Fit(window);
        if (PresentationSource.FromVisual(window) is HwndSource source)
        {
            // WPF disposes the source and its hooks with the window.
            source.AddHook((nint hwnd, int message, nint w, nint l, ref bool handled) =>
            {
                if (message is 0x007E or 0x001A or 0x0232) // display, work area, end of a move/resize
                {
                    Schedule(window);
                }

                return 0;
            });
        }
    }

    private static void OnDpiChanged(object sender, DpiChangedEventArgs args) => Schedule((Window)sender);
    private static void OnStateChanged(object? sender, EventArgs args) => Schedule((Window)sender!);

    private static void Schedule(Window window) =>
        window.Dispatcher.InvokeAsync(() => Fit(window), DispatcherPriority.Loaded);

    internal static Size Limit(Size desired, Size pixels, DpiScale dpi) => new(
        Math.Min(desired.Width, Math.Floor(pixels.Width / dpi.DpiScaleX)),
        Math.Min(desired.Height, Math.Floor(pixels.Height / dpi.DpiScaleY)));

    private static void Fit(Window window)
    {
        if (!window.IsLoaded || !GetEnabled(window) || window.WindowState != WindowState.Normal)
        {
            return;
        }

        nint handle = new WindowInteropHelper(window).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(handle, 2), ref info))
        {
            return;
        }

        var area = info.Work;
        var pixels = new Size(area.Right - area.Left, area.Bottom - area.Top);
        var dpi = VisualTreeHelper.GetDpi(window);
        var original = (Size)window.GetValue(OriginalMinimumProperty);
        if (original.IsEmpty)
        {
            return;
        }

        // Constrain the original XAML minimum, not the previous monitor's smaller value.
        var minimum = Limit(original, pixels, dpi);
        var bounds = Limit(new Size(window.Width, window.Height), pixels, dpi);
        window.MinWidth = minimum.Width;
        window.MinHeight = minimum.Height;
        window.Width = Math.Max(minimum.Width, bounds.Width);
        window.Height = Math.Max(minimum.Height, bounds.Height);

        // Native coordinates also work for monitors to the left of the primary display.
        if (window.WindowStartupLocation != WindowStartupLocation.Manual && GetWindowRect(handle, out var frame))
        {
            int left = Math.Max(area.Left, Math.Min(frame.Left, area.Right - (frame.Right - frame.Left)));
            int top = Math.Max(area.Top, Math.Min(frame.Top, area.Bottom - (frame.Bottom - frame.Top)));
            if (left != frame.Left || top != frame.Top)
            {
                SetWindowPos(handle, 0, left, top, 0, 0, 0x0015); // no resize, z-order change or activation
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Bounds Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint handle, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint handle, out Bounds rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);
}
