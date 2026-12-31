namespace IDM_UltraV3Pro.Infrastructure;

public sealed class SingleInstanceGuard : IDisposable
{
    private const string InstanceName = @"Local\IDM_UltraV3Pro_2B03F5B3-65AE-4A39-A071-6649CF7D1358";
    private readonly Mutex _mutex;
    private EventWaitHandle? _language;
    private bool _ownsMutex;

    private SingleInstanceGuard(Mutex mutex, bool ownsMutex)
    {
        _mutex = mutex;
        _ownsMutex = ownsMutex;
    }

    public static SingleInstanceGuard Acquire()
    {
        Mutex mutex = new(true, InstanceName, out bool createdNew);
        return new SingleInstanceGuard(mutex, createdNew);
    }

    public bool IsPrimaryInstance => _ownsMutex;

    // The marker lives only as long as the running instance. A second process never opens settings.
    internal void PublishLanguage(string code)
    {
        if (!_ownsMutex || UiText.Normalize(code) == "system")
        {
            return;
        }

        try
        {
            var current = new EventWaitHandle(false, EventResetMode.ManualReset, InstanceName + "." + code);
            _language?.Dispose();
            _language = current;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            _language?.Dispose();
            _language = null;
            System.Diagnostics.Debug.WriteLine($"Language marker unavailable: {e.GetType().Name}");
        }
    }

    internal static string ReadLanguage()
    {
        try
        {
            foreach (var language in UiText.Languages)
            {
                if (EventWaitHandle.TryOpenExisting(InstanceName + "." + language.Code, out var marker))
                {
                    marker.Dispose();
                    return language.Code;
                }
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            System.Diagnostics.Debug.WriteLine($"Using system language: {e.GetType().Name}");
        }

        return "system";
    }

    public void Dispose()
    {
        _language?.Dispose();
        if (_ownsMutex)
        {
            _ownsMutex = false;
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
    }
}
