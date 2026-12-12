using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Services.Paths;

namespace IDM_UltraV3Pro.Downloads;

public sealed class CookieArgumentProvider : ICookieArgumentProvider
{
    private const string LogCategory = "Cookie";
    private static readonly TimeSpan StaleWorkingDirectoryAge = TimeSpan.FromDays(7);

    private static readonly IReadOnlyDictionary<string, Func<string>> BrowserRoots =
        new Dictionary<string, Func<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome"] = () => Local(@"Google\Chrome\User Data"),
            ["edge"] = () => Local(@"Microsoft\Edge\User Data"),
            ["firefox"] = () => Roaming(@"Mozilla\Firefox\Profiles"),
            ["brave"] = () => Local(@"BraveSoftware\Brave-Browser\User Data"),
            ["opera"] = () => Roaming(@"Opera Software\Opera Stable"),
            ["opera-gx"] = () => Roaming(@"Opera Software\Opera GX Stable"),
            ["vivaldi"] = () => Local(@"Vivaldi\User Data"),
            ["chromium"] = () => Local(@"Chromium\User Data"),
            ["whale"] = () => Local(@"Naver\Naver Whale\User Data")
        };

    private readonly IApplicationPathService _paths;
    private readonly ILoggingService _logging;
    private readonly IReadOnlyDictionary<string, Func<string>> _browserRoots;
    private readonly string _cookieWorkingRoot;

    public CookieArgumentProvider(IApplicationPathService paths, ILoggingService logging)
        : this(paths, logging, BrowserRoots)
    {
    }

    internal CookieArgumentProvider(
        IApplicationPathService paths,
        ILoggingService logging,
        IReadOnlyDictionary<string, Func<string>> browserRoots)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _logging = logging ?? throw new ArgumentNullException(nameof(logging));
        _browserRoots = browserRoots ?? throw new ArgumentNullException(nameof(browserRoots));
        _cookieWorkingRoot = Path.GetFullPath(Path.Combine(_paths.TempDirectory, "Cookies"));
        CleanupStaleWorkingDirectories();
    }

    public IReadOnlyList<string> GetAvailableBrowsers()
    {
        return _browserRoots.Where(item => Directory.Exists(item.Value()))
            .Select(item => item.Key)
            .ToArray();
    }

    public async ValueTask<ICookieArgumentLease> CreateArgumentsAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.EnableCookie)
        {
            return new CookieArgumentLease(Array.Empty<string>());
        }

        if (!string.IsNullOrWhiteSpace(settings.CookieFile))
        {
            return await CreateFileArgumentsAsync(settings.CookieFile, cancellationToken).ConfigureAwait(false);
        }

        string requested = (settings.BrowserCookieSource ?? string.Empty).Trim().ToLowerInvariant();
        string? browser = requested == "auto"
            ? GetAvailableBrowsers().FirstOrDefault()
            : _browserRoots.ContainsKey(requested) && Directory.Exists(_browserRoots[requested]())
                ? requested
                : null;

        if (browser is null)
        {
            throw new InvalidOperationException(
                requested == "auto" ? "未检测到受支持的浏览器配置。" : $"未找到浏览器配置：{requested}。");
        }

        return new CookieArgumentLease(new[] { "--cookies-from-browser", browser });
    }

    private async ValueTask<ICookieArgumentLease> CreateFileArgumentsAsync(
        string sourceCookieFile,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? workingDirectory = null;

        try
        {
            string sourcePath = Path.GetFullPath(sourceCookieFile);
            workingDirectory = CreateUniqueWorkingDirectory();
            string workingCookiePath = Path.Combine(workingDirectory, "cookies.txt");
            await using (FileStream source = new(
                             sourcePath,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             bufferSize: 64 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (FileStream destination = new(
                             workingCookiePath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 64 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            _logging.Information(LogCategory, "已创建 Cookie 工作副本。");
            string ownedWorkingDirectory = workingDirectory;
            return new CookieArgumentLease(
                new[] { "--cookies", workingCookiePath },
                () => DeleteOwnedWorkingDirectory(ownedWorkingDirectory));
        }
        catch (OperationCanceledException)
        {
            DeletePartiallyCreatedWorkingDirectory(workingDirectory);
            throw;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            DeletePartiallyCreatedWorkingDirectory(workingDirectory);
            throw new InvalidOperationException(
                "Cookie 源文件不存在、不可读，或无法创建私有工作副本。");
        }
        catch
        {
            DeletePartiallyCreatedWorkingDirectory(workingDirectory);
            throw;
        }
    }

    private void DeletePartiallyCreatedWorkingDirectory(string? workingDirectory)
    {
        if (workingDirectory is not null)
        {
            DeleteOwnedWorkingDirectory(workingDirectory, logSuccess: false);
        }
    }

    private string CreateUniqueWorkingDirectory()
    {
        Directory.CreateDirectory(_cookieWorkingRoot);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            string candidate = Path.Combine(_cookieWorkingRoot, Guid.NewGuid().ToString("N"));
            if (Directory.Exists(candidate))
            {
                continue;
            }

            Directory.CreateDirectory(candidate);
            return candidate;
        }

        throw new IOException("无法创建唯一的 Cookie 工作目录。");
    }

    private void CleanupStaleWorkingDirectories()
    {
        try
        {
            if (!Directory.Exists(_cookieWorkingRoot))
            {
                return;
            }

            DateTime cutoffUtc = DateTime.UtcNow - StaleWorkingDirectoryAge;
            foreach (string directory in Directory.EnumerateDirectories(_cookieWorkingRoot, "*", SearchOption.TopDirectoryOnly))
            {
                if (!IsOwnedWorkingDirectory(directory))
                {
                    continue;
                }

                DirectoryInfo info = new(directory);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LastWriteTimeUtc >= cutoffUtc)
                {
                    continue;
                }

                DeleteOwnedWorkingDirectory(directory, logSuccess: false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogCleanupWarning();
        }
    }

    private ValueTask DeleteOwnedWorkingDirectory(string workingDirectory)
    {
        DeleteOwnedWorkingDirectory(workingDirectory, logSuccess: true);
        return ValueTask.CompletedTask;
    }

    private void DeleteOwnedWorkingDirectory(string workingDirectory, bool logSuccess)
    {
        try
        {
            if (!IsOwnedWorkingDirectory(workingDirectory) || !Directory.Exists(workingDirectory))
            {
                return;
            }

            DirectoryInfo info = new(workingDirectory);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                LogCleanupWarning();
                return;
            }

            Directory.Delete(workingDirectory, recursive: true);
            if (logSuccess)
            {
                _logging.Information(LogCategory, "Cookie 工作副本清理完成。");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogCleanupWarning();
        }
    }

    private bool IsOwnedWorkingDirectory(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string? parent = Path.GetDirectoryName(fullPath);
        string name = Path.GetFileName(fullPath);
        return string.Equals(parent, _cookieWorkingRoot, StringComparison.OrdinalIgnoreCase)
               && Guid.TryParseExact(name, "N", out _);
    }

    private void LogCleanupWarning() =>
        _logging.Warning(LogCategory, "Cookie 工作副本清理失败；后续启动将重试清理陈旧副本。");

    private sealed class CookieArgumentLease(
        IReadOnlyList<string> arguments,
        Func<ValueTask>? cleanup = null) : ICookieArgumentLease
    {
        private int _disposed;

        public IReadOnlyList<string> Arguments { get; } = arguments;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0 || cleanup is null)
            {
                return ValueTask.CompletedTask;
            }

            return cleanup();
        }
    }

    private static string Local(string relative) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), relative);

    private static string Roaming(string relative) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), relative);
}
