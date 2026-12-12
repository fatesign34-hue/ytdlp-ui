using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Logging;

namespace IDM_UltraV3Pro.Core;

public sealed class ClipboardMonitor : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;
    private readonly ILoggingService _logging;
    private readonly Dictionary<string, DateTimeOffset> _recentUrls = new(StringComparer.Ordinal);
    private Window? _owner;
    private HwndSource? _source;
    private bool _enabled;
    private TimeSpan _deduplicationWindow = TimeSpan.FromMinutes(5);
    private bool _disposed;

    public ClipboardMonitor(ILoggingService logging)
    {
        _logging = logging;
    }

    public event Action<string>? UrlDetected;

    public void Configure(bool enabled, int deduplicationSeconds)
    {
        _enabled = enabled;
        _deduplicationWindow = TimeSpan.FromSeconds(Math.Clamp(deduplicationSeconds, 30, 3600));
    }

    public void Start(Window owner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        owner.SourceInitialized += OnSourceInitialized;
        if (new WindowInteropHelper(owner).Handle != IntPtr.Zero)
        {
            Attach();
        }
    }

    public void Stop()
    {
        if (_owner is not null)
        {
            _owner.SourceInitialized -= OnSourceInitialized;
        }

        if (_source is not null)
        {
            IntPtr handle = _source.Handle;
            _source.RemoveHook(WindowMessageHook);
            if (handle != IntPtr.Zero && !RemoveClipboardFormatListener(handle))
            {
                _logging.Warning("Clipboard", $"Unable to remove clipboard listener. Win32={Marshal.GetLastWin32Error()}.");
            }
        }

        _source = null;
        _owner = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        _recentUrls.Clear();
    }

    private void OnSourceInitialized(object? sender, EventArgs e) => Attach();

    private void Attach()
    {
        if (_source is not null || _owner is null)
        {
            return;
        }

        IntPtr handle = new WindowInteropHelper(_owner).Handle;
        _source = HwndSource.FromHwnd(handle)
            ?? throw new InvalidOperationException("Unable to attach clipboard listener to the window.");
        _source.AddHook(WindowMessageHook);
        if (!AddClipboardFormatListener(handle))
        {
            _source.RemoveHook(WindowMessageHook);
            _source = null;
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to register clipboard listener.");
        }
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmClipboardUpdate && _enabled)
        {
            TryProcessClipboard();
        }

        return IntPtr.Zero;
    }

    private void TryProcessClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText(TextDataFormat.UnicodeText))
            {
                return;
            }

            string text = Clipboard.GetText(TextDataFormat.UnicodeText).Trim();
            if (text.Length > 4096 || !UrlValidator.TryValidateHttps(text, out _, out _))
            {
                return;
            }

            DateTimeOffset now = DateTimeOffset.Now;
            foreach (string expired in _recentUrls
                         .Where(item => now - item.Value > _deduplicationWindow)
                         .Select(item => item.Key)
                         .ToArray())
            {
                _recentUrls.Remove(expired);
            }

            if (_recentUrls.TryGetValue(text, out DateTimeOffset lastSeen)
                && now - lastSeen <= _deduplicationWindow)
            {
                return;
            }

            _recentUrls[text] = now;
            UrlDetected?.Invoke(text);
        }
        catch (COMException exception)
        {
            _logging.Debug("Clipboard", $"Clipboard was temporarily unavailable: {exception.ErrorCode}.");
        }
        catch (ExternalException exception)
        {
            _logging.Debug("Clipboard", $"Clipboard read failed: {exception.ErrorCode}.");
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
