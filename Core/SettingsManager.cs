using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.Paths;
using IDM_UltraV3Pro.Services.Settings;

namespace IDM_UltraV3Pro.Core;

/// <summary>
/// Transitional compatibility facade for legacy windows. New code should depend on <see cref="ISettingsService"/>.
/// </summary>
public static class SettingsManager
{
    private static readonly object SyncRoot = new();
    private static ISettingsService? _service;

    public static void Configure(ISettingsService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        lock (SyncRoot)
        {
            _service = service;
        }
    }

    public static AppSettings Load()
    {
        ISettingsService service = GetOrCreateService();
        return service.LoadAsync().GetAwaiter().GetResult();
    }

    public static void Save(AppSettings settings)
    {
        ISettingsService service = GetOrCreateService();
        SettingsValidationResult result = service.SaveAsync(settings).GetAwaiter().GetResult();
        if (!result.IsValid)
        {
            throw new InvalidOperationException(result.ToDisplayMessage());
        }
    }

    public static string GetSettingsFilePath()
    {
        return GetPathService().SettingsFilePath;
    }

    public static void Reset()
    {
        GetOrCreateService().ResetAsync().GetAwaiter().GetResult();
    }

    public static bool Exists()
    {
        return File.Exists(GetSettingsFilePath());
    }

    private static ISettingsService GetOrCreateService()
    {
        lock (SyncRoot)
        {
            if (_service is not null)
            {
                return _service;
            }

            ApplicationPathService paths = new();
            paths.InitializeAsync().GetAwaiter().GetResult();
            _service = new SettingsService(paths, new AtomicJsonStore());
            return _service;
        }
    }

    private static IApplicationPathService GetPathService()
    {
        if (App.Services is not null)
        {
            return App.Services.Paths;
        }

        ApplicationPathService paths = new();
        paths.InitializeAsync().GetAwaiter().GetResult();
        return paths;
    }
}
