using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Services.Settings;

public interface ISettingsService
{
    event EventHandler<AppSettings>? SettingsChanged;

    AppSettings Current { get; }

    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    Task<SettingsValidationResult> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);

    Task<AppSettings> ResetAsync(CancellationToken cancellationToken = default);

    Task<SettingsValidationResult> ImportAsync(string sourcePath, CancellationToken cancellationToken = default);

    Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default);

    SettingsValidationResult Validate(AppSettings settings, bool verifyFileSystem = true);
}
