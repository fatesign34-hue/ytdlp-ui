using System.Text.Json;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.Paths;

namespace IDM_UltraV3Pro.Services.Settings;

public sealed class SettingsService : ISettingsService
{
    private static readonly HashSet<string> SupportedBrowsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "auto",
        "chrome",
        "edge",
        "firefox",
        "brave",
        "opera",
        "opera-gx",
        "vivaldi",
        "chromium"
    };

    private static readonly HashSet<string> VideoContainers = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4",
        "mkv",
        "webm"
    };

    private static readonly HashSet<string> AudioFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "best",
        "mp3",
        "m4a",
        "opus",
        "flac",
        "wav"
    };

    private readonly IApplicationPathService _paths;
    private readonly IAtomicJsonStore _store;
    private readonly ILoggingService? _logging;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _current;

    public SettingsService(
        IApplicationPathService paths,
        IAtomicJsonStore store,
        ILoggingService? logging = null)
    {
        _paths = paths;
        _store = store;
        _logging = logging;
        _current = CreateDefaults();
    }

    public event EventHandler<AppSettings>? SettingsChanged;

    public AppSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current.Clone();
            }
        }
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PersistenceReadResult<AppSettings> result = await _store.ReadAsync(
                    _paths.SettingsFilePath,
                    CreateDefaults,
                    cancellationToken)
                .ConfigureAwait(false);

            AppSettings migrated = MigrateAndRepair(result.Value);
            _current = migrated;

            // A corrupt file is quarantined even when there was no readable backup.
            if (!result.FileExisted || result.CorruptFilePath is not null || result.Value.SchemaVersion != migrated.SchemaVersion)
            {
                await _store.WriteAsync(_paths.SettingsFilePath, migrated, cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(result.Warning))
            {
                _logging?.Warning("Settings", result.Warning);
            }

            return migrated.Clone();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SettingsValidationResult> SaveAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AppSettings normalized = Normalize(settings);
        SettingsValidationResult validation = Validate(normalized);
        if (!validation.IsValid)
        {
            return validation;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            normalized.SchemaVersion = AppSettings.CurrentSchemaVersion;
            await _store.WriteAsync(_paths.SettingsFilePath, normalized, cancellationToken).ConfigureAwait(false);
            _current = normalized.Clone();
        }
        finally
        {
            _gate.Release();
        }

        _logging?.Information("Settings", "Application settings were saved.");
        SettingsChanged?.Invoke(this, normalized.Clone());
        return validation;
    }

    public async Task<AppSettings> ResetAsync(CancellationToken cancellationToken = default)
    {
        AppSettings defaults = CreateDefaults();
        SettingsValidationResult result = await SaveAsync(defaults, cancellationToken).ConfigureAwait(false);
        if (!result.IsValid)
        {
            throw new InvalidOperationException(result.ToDisplayMessage());
        }

        return defaults.Clone();
    }

    public async Task<SettingsValidationResult> ImportAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        string fullPath = Path.GetFullPath(sourcePath);

        // The selected file may be the active settings file or its backup. Release it before saving.
        AppSettings? imported;
        await using (FileStream stream = new(
                         fullPath,
                         FileMode.Open,
                         FileAccess.Read,
                         FileShare.Read,
                         81920,
                         FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            imported = await JsonSerializer.DeserializeAsync<AppSettings>(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (imported is null)
        {
            return new SettingsValidationResult(
                new[] { new SettingsValidationError(nameof(sourcePath), UiText.Get("SettingsInvalid")) });
        }

        return await SaveAsync(MigrateAndRepair(imported), cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        await _store.WriteAsync(Path.GetFullPath(destinationPath), Current, cancellationToken).ConfigureAwait(false);
    }

    public SettingsValidationResult Validate(AppSettings settings, bool verifyFileSystem = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        List<SettingsValidationError> errors = new();

        if (string.IsNullOrWhiteSpace(settings.DownloadPath))
        {
            errors.Add(new SettingsValidationError(nameof(settings.DownloadPath), UiText.Get("FolderRequired")));
        }
        else if (!Path.IsPathFullyQualified(settings.DownloadPath))
        {
            errors.Add(new SettingsValidationError(nameof(settings.DownloadPath), UiText.Format("FullPathRequired", UiText.Get("DefaultFolder"))));
        }
        else if (verifyFileSystem && !CanWriteDirectory(settings.DownloadPath, out string? writeError))
        {
            errors.Add(new SettingsValidationError(nameof(settings.DownloadPath), UiText.Format("FolderWrite", writeError ?? "")));
        }

        AddRangeError(errors, nameof(settings.MaxConcurrentDownloads), settings.MaxConcurrentDownloads, 1, 16, UiText.Get("Concurrency"));
        AddRangeError(errors, nameof(settings.FragmentThreads), settings.FragmentThreads, 1, 32, UiText.Get("Fragments"));
        AddRangeError(errors, nameof(settings.Aria2Connections), settings.Aria2Connections, 1, 16, UiText.Get("AriaLinks"));
        AddRangeError(
            errors,
            nameof(settings.ClipboardDeduplicationSeconds),
            settings.ClipboardDeduplicationSeconds,
            30,
            3600,
            UiText.Get("Dedup"));

        if (!VideoContainers.Contains(settings.PreferredVideoContainer))
        {
            errors.Add(new SettingsValidationError(nameof(settings.PreferredVideoContainer), UiText.Get("InvalidContainer")));
        }

        if (!AudioFormats.Contains(settings.PreferredAudioFormat))
        {
            errors.Add(new SettingsValidationError(nameof(settings.PreferredAudioFormat), UiText.Format("InvalidField", UiText.Get("AudioFormat"))));
        }

        if (!IsValidResolution(settings.PreferredResolution))
        {
            errors.Add(new SettingsValidationError(nameof(settings.PreferredResolution), UiText.Get("InvalidResolution")));
        }

        if (!SupportedBrowsers.Contains(settings.BrowserCookieSource))
        {
            errors.Add(new SettingsValidationError(nameof(settings.BrowserCookieSource), UiText.Format("InvalidField", UiText.Get("Browser"))));
        }

        ValidateOptionalExecutablePath(errors, nameof(settings.YtDlpPath), settings.YtDlpPath, verifyFileSystem);
        ValidateOptionalExecutablePath(errors, nameof(settings.FFmpegPath), settings.FFmpegPath, verifyFileSystem);
        ValidateOptionalExecutablePath(errors, nameof(settings.FFprobePath), settings.FFprobePath, verifyFileSystem);
        ValidateOptionalExecutablePath(errors, nameof(settings.Aria2Path), settings.Aria2Path, verifyFileSystem);
        ValidateOptionalExecutablePath(
            errors,
            nameof(settings.JavaScriptRuntimePath),
            settings.JavaScriptRuntimePath,
            verifyFileSystem);

        if (!string.IsNullOrWhiteSpace(settings.CookieFile))
        {
            if (!Path.IsPathFullyQualified(settings.CookieFile))
            {
                errors.Add(new SettingsValidationError(nameof(settings.CookieFile), UiText.Format("FullPathRequired", UiText.Get("CookieFile"))));
            }
            else if (verifyFileSystem && !CanReadFile(settings.CookieFile, out _))
            {
                errors.Add(new SettingsValidationError(nameof(settings.CookieFile), UiText.Get("CookieRead")));
            }
        }

        return new SettingsValidationResult(errors);
    }

    private AppSettings CreateDefaults()
    {
        return new AppSettings
        {
            SchemaVersion = AppSettings.CurrentSchemaVersion,
            DownloadPath = _paths.DefaultDownloadDirectory
        };
    }

    private AppSettings MigrateAndRepair(AppSettings source)
    {
        AppSettings settings = source.Clone();
        bool legacy = settings.SchemaVersion < AppSettings.CurrentSchemaVersion;

        if (legacy)
        {
            settings.YtDlpPath = MigrateLegacyExecutablePath(settings.YtDlpPath, "yt-dlp.exe");
            settings.FFmpegPath = MigrateLegacyExecutablePath(settings.FFmpegPath, "ffmpeg.exe");
            settings.FFprobePath = MigrateLegacyExecutablePath(settings.FFprobePath, "ffprobe.exe");
            settings.Aria2Path = MigrateLegacyExecutablePath(settings.Aria2Path, "aria2c.exe");

            if (settings.SchemaVersion == 0)
            {
                settings.EnableCookie = false;
                settings.UseAria2 = false;
                settings.ClipboardMonitoringEnabled = false;
            }
        }

        settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        settings.DownloadPath = string.IsNullOrWhiteSpace(settings.DownloadPath)
            ? _paths.DefaultDownloadDirectory
            : NormalizeDirectoryPath(settings.DownloadPath, _paths.DefaultDownloadDirectory);
        settings.MaxConcurrentDownloads = Math.Clamp(settings.MaxConcurrentDownloads, 1, 16);
        settings.FragmentThreads = Math.Clamp(settings.FragmentThreads, 1, 32);
        settings.Aria2Connections = Math.Clamp(settings.Aria2Connections, 1, 16);
        settings.ClipboardDeduplicationSeconds = Math.Clamp(settings.ClipboardDeduplicationSeconds, 30, 3600);
        settings.PreferredVideoContainer = VideoContainers.Contains(settings.PreferredVideoContainer)
            ? settings.PreferredVideoContainer.ToLowerInvariant()
            : "mp4";
        settings.PreferredAudioFormat = AudioFormats.Contains(settings.PreferredAudioFormat)
            ? settings.PreferredAudioFormat.ToLowerInvariant()
            : "mp3";
        settings.PreferredResolution = IsValidResolution(settings.PreferredResolution)
            ? settings.PreferredResolution.ToLowerInvariant()
            : "best";
        settings.BrowserCookieSource = SupportedBrowsers.Contains(settings.BrowserCookieSource)
            ? settings.BrowserCookieSource.ToLowerInvariant()
            : "auto";

        return Normalize(settings);
    }

    private static AppSettings Normalize(AppSettings source)
    {
        AppSettings settings = source.Clone();
        settings.DownloadPath = NormalizeDirectoryPath(settings.DownloadPath, settings.DownloadPath);
        settings.CookieFile = NormalizeOptionalPath(settings.CookieFile);
        settings.YtDlpPath = NormalizeOptionalPath(settings.YtDlpPath);
        settings.FFmpegPath = NormalizeOptionalPath(settings.FFmpegPath);
        settings.FFprobePath = NormalizeOptionalPath(settings.FFprobePath);
        settings.Aria2Path = NormalizeOptionalPath(settings.Aria2Path);
        settings.JavaScriptRuntimePath = NormalizeOptionalPath(settings.JavaScriptRuntimePath);
        settings.PreferredResolution = settings.PreferredResolution.Trim().ToLowerInvariant();
        settings.PreferredVideoContainer = settings.PreferredVideoContainer.Trim().ToLowerInvariant();
        settings.PreferredAudioFormat = settings.PreferredAudioFormat.Trim().ToLowerInvariant();
        settings.SubtitleLanguages = settings.SubtitleLanguages?.Trim() ?? new AppSettings().SubtitleLanguages;
        settings.Appearance = settings.Appearance is "light" or "system" ? settings.Appearance : "dark";
        settings.UiLanguage = UiText.Normalize(settings.UiLanguage);
        settings.BrowserCookieSource = settings.BrowserCookieSource.Trim().ToLowerInvariant();
        return settings;
    }

    private static string NormalizeDirectoryPath(string value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        try
        {
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(value.Trim()));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return value.Trim();
        }
    }

    private static string NormalizeOptionalPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string expanded = Environment.ExpandEnvironmentVariables(value.Trim());
        if (!Path.IsPathFullyQualified(expanded))
        {
            return expanded;
        }

        try
        {
            return Path.GetFullPath(expanded);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return expanded;
        }
    }

    private static string MigrateLegacyExecutablePath(string value, string executableName)
    {
        if (string.IsNullOrWhiteSpace(value)
            || string.Equals(value, Path.GetFileNameWithoutExtension(executableName), StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, executableName, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(value.Trim());
            if (Path.IsPathFullyQualified(expanded) && Directory.Exists(expanded))
            {
                string candidate = Path.Combine(expanded, executableName);
                return File.Exists(candidate) ? Path.GetFullPath(candidate) : string.Empty;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Empty;
        }

        return value;
    }

    private static void AddRangeError(
        ICollection<SettingsValidationError> errors,
        string propertyName,
        int value,
        int minimum,
        int maximum,
        string displayName)
    {
        if (value < minimum || value > maximum)
        {
            errors.Add(new SettingsValidationError(propertyName, UiText.Format("Limits", displayName, minimum, maximum)));
        }
    }

    private static bool IsValidResolution(string value)
    {
        return string.Equals(value, "best", StringComparison.OrdinalIgnoreCase)
               || (int.TryParse(value, out int height) && height is >= 144 and <= 4320);
    }

    private static void ValidateOptionalExecutablePath(
        ICollection<SettingsValidationError> errors,
        string propertyName,
        string value,
        bool verifyFileSystem)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!Path.IsPathFullyQualified(value))
        {
            errors.Add(new SettingsValidationError(propertyName, UiText.Format("FullPathRequired", propertyName)));
            return;
        }

        if (verifyFileSystem && !File.Exists(value))
        {
            errors.Add(new SettingsValidationError(propertyName, UiText.Format("ToolFileMissing", propertyName)));
        }
    }

    private static bool CanWriteDirectory(string path, out string? error)
    {
        try
        {
            Directory.CreateDirectory(path);
            string probePath = Path.Combine(path, $".idm-write-test-{Guid.NewGuid():N}.tmp");
            using (new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error = exception.Message;
            return false;
        }
    }

    private static bool CanReadFile(string path, out string? error)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error = exception.Message;
            return false;
        }
    }
}
