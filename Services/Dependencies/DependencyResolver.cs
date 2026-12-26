using System.Collections.Concurrent;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Paths;
using IDM_UltraV3Pro.Services.Settings;

namespace IDM_UltraV3Pro.Services.Dependencies;

public sealed class DependencyResolver : IDependencyResolver, IDisposable
{
    private readonly IDependencyManifestService _manifestService;
    private readonly ISettingsService _settingsService;
    private readonly IApplicationPathService _paths;
    private readonly ConcurrentDictionary<string, DependencyResolutionResult> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public DependencyResolver(
        IDependencyManifestService manifestService,
        ISettingsService settingsService,
        IApplicationPathService paths)
    {
        _manifestService = manifestService;
        _settingsService = settingsService;
        _paths = paths;
        _settingsService.SettingsChanged += OnSettingsChanged;
    }

    public async Task<DependencyResolutionResult> ResolveAsync(
        string executableId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableId);
        if (_cache.TryGetValue(executableId, out DependencyResolutionResult? cached) && cached.Found
            && File.Exists(cached.ExecutablePath))
        {
            return cached;
        }

        DependencyManifest manifest = await _manifestService.LoadAsync(cancellationToken).ConfigureAwait(false);
        (DependencyDescriptor Descriptor, string RelativePath) match = FindDescriptor(manifest, executableId);
        AppSettings settings = _settingsService.Current;

        string? configured = GetConfiguredPath(settings, executableId);
        if (string.Equals(executableId, "ffprobe", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(configured)
            && !string.IsNullOrWhiteSpace(settings.FFmpegPath))
        {
            configured = Path.Combine(Path.GetDirectoryName(settings.FFmpegPath) ?? string.Empty, "ffprobe.exe");
        }

        DependencyResolutionResult result;
        if (IsExistingAbsoluteFile(configured))
        {
            result = new DependencyResolutionResult(
                match.Descriptor.Id,
                executableId,
                Path.GetFullPath(configured!),
                DependencyResolutionSource.UserConfigured,
                null);
            return Cache(result);
        }

        string managed = Path.Combine(_paths.ToolsDirectory, match.Descriptor.Id, "current", match.RelativePath);
        if (File.Exists(managed))
        {
            result = new DependencyResolutionResult(
                match.Descriptor.Id,
                executableId,
                Path.GetFullPath(managed),
                DependencyResolutionSource.ManagedTools,
                null);
            return Cache(result);
        }

        string portableRoot = Path.Combine(_paths.ApplicationDirectory, "tools");
        string[] portableCandidates =
        {
            Path.Combine(portableRoot, match.Descriptor.Id, "current", match.RelativePath),
            Path.Combine(portableRoot, match.Descriptor.Id, match.RelativePath),
            Path.Combine(portableRoot, Path.GetFileName(match.RelativePath))
        };

        string? portable = portableCandidates.FirstOrDefault(File.Exists);
        if (portable is not null)
        {
            result = new DependencyResolutionResult(
                match.Descriptor.Id,
                executableId,
                Path.GetFullPath(portable),
                DependencyResolutionSource.PortableTools,
                null);
            return Cache(result);
        }

        string executableName = Path.GetFileName(match.RelativePath);
        string? pathExecutable = ExecutablePathFinder.Find(executableName);
        if (pathExecutable is not null)
        {
            result = new DependencyResolutionResult(
                match.Descriptor.Id,
                executableId,
                pathExecutable,
                DependencyResolutionSource.PathEnvironment,
                null);
            return Cache(result);
        }

        result = new DependencyResolutionResult(
            match.Descriptor.Id,
            executableId,
            null,
            DependencyResolutionSource.None,
            $"未找到 {executableId}。请安装应用管理版本或选择本地文件。");
        return Cache(result);
    }

    public void Invalidate() => _cache.Clear();

    internal void UseVerifiedFallback(DependencyResolutionResult configured, DependencyResolutionResult managed)
    {
        // Never repopulate the cache if settings changed while the tool was being checked.
        _cache.TryUpdate(configured.ExecutableId, managed, configured);
    }

    public void Dispose()
    {
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }

    private static (DependencyDescriptor Descriptor, string RelativePath) FindDescriptor(
        DependencyManifest manifest,
        string executableId)
    {
        foreach (DependencyDescriptor descriptor in manifest.Dependencies)
        {
            if (string.Equals(descriptor.Id, executableId, StringComparison.OrdinalIgnoreCase))
            {
                return (descriptor, descriptor.ExecutableRelativePath);
            }

            DependencyExecutableDescriptor? additional = descriptor.AdditionalExecutables.FirstOrDefault(
                executable => string.Equals(executable.Id, executableId, StringComparison.OrdinalIgnoreCase));
            if (additional is not null)
            {
                return (descriptor, additional.RelativePath);
            }
        }

        throw new KeyNotFoundException($"Executable '{executableId}' is not present in the bundled manifest.");
    }

    private static string? GetConfiguredPath(AppSettings settings, string executableId)
    {
        return executableId.ToLowerInvariant() switch
        {
            "yt-dlp" => settings.YtDlpPath,
            "ffmpeg" => settings.FFmpegPath,
            "ffprobe" => settings.FFprobePath,
            "aria2" => settings.Aria2Path,
            "deno" => settings.JavaScriptRuntimePath,
            _ => null
        };
    }

    private static bool IsExistingAbsoluteFile(string? path)
    {
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
    }

    private DependencyResolutionResult Cache(DependencyResolutionResult result)
    {
        _cache[result.ExecutableId] = result;
        return result;
    }

    private void OnSettingsChanged(object? sender, AppSettings e) => Invalidate();
}
