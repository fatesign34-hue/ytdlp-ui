using System.Windows;
using IDM_UltraV3Pro.Core;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.Services.Diagnostics;
using IDM_UltraV3Pro.Services.History;
using IDM_UltraV3Pro.Services.Paths;
using IDM_UltraV3Pro.Services.Settings;
using IDM_UltraV3Pro.Services.Statistics;

namespace IDM_UltraV3Pro.AppServices;

public sealed class ApplicationServices : IAsyncDisposable
{
    private ApplicationServices(
        IApplicationPathService paths,
        ILoggingService logging,
        IAtomicJsonStore jsonStore,
        ISettingsService settings,
        IProcessRunner processRunner,
        IDependencyManifestService dependencyManifest,
        IDependencyResolver dependencyResolver,
        IDependencyVersionService dependencyVersions,
        IDependencyInstaller dependencyInstaller,
        IFileDownloadService fileDownloads,
        IArchiveExtractor archiveExtractor,
        IHashVerificationService hashVerification,
        ICookieArgumentProvider cookieArguments,
        IMediaProcessor mediaProcessor,
        IDownloadQueueService downloadQueue,
        IHistoryService history,
        IStatisticsService statistics,
        DownloadActivityRecorder activityRecorder,
        IApplicationDiagnosticService diagnostics)
    {
        Paths = paths;
        Logging = logging;
        JsonStore = jsonStore;
        Settings = settings;
        ProcessRunner = processRunner;
        DependencyManifest = dependencyManifest;
        DependencyResolver = dependencyResolver;
        DependencyVersions = dependencyVersions;
        DependencyInstaller = dependencyInstaller;
        FileDownloads = fileDownloads;
        ArchiveExtractor = archiveExtractor;
        HashVerification = hashVerification;
        CookieArguments = cookieArguments;
        MediaProcessor = mediaProcessor;
        DownloadQueue = downloadQueue;
        History = history;
        Statistics = statistics;
        ActivityRecorder = activityRecorder;
        Diagnostics = diagnostics;
    }

    public IApplicationPathService Paths { get; }

    public ILoggingService Logging { get; }

    public IAtomicJsonStore JsonStore { get; }

    public ISettingsService Settings { get; }

    public IProcessRunner ProcessRunner { get; }

    public IDependencyManifestService DependencyManifest { get; }

    public IDependencyResolver DependencyResolver { get; }

    public IDependencyVersionService DependencyVersions { get; }

    public IDependencyInstaller DependencyInstaller { get; }

    public IFileDownloadService FileDownloads { get; }

    public IArchiveExtractor ArchiveExtractor { get; }

    public IHashVerificationService HashVerification { get; }

    public ICookieArgumentProvider CookieArguments { get; }

    public IMediaProcessor MediaProcessor { get; }

    public IDownloadQueueService DownloadQueue { get; }

    public IHistoryService History { get; }

    public IStatisticsService Statistics { get; }

    public IApplicationDiagnosticService Diagnostics { get; }

    private DownloadActivityRecorder ActivityRecorder { get; }

    public static Task<ApplicationServices> CreateAsync(CancellationToken cancellationToken = default) =>
        CreateAsync(false, cancellationToken);

    internal static async Task<ApplicationServices> CreateAsync(bool isolated, CancellationToken cancellationToken = default)
    {
        var paths = isolated ? ApplicationPathService.CreateIsolated() : new ApplicationPathService();
        ApplicationServices services = await CreateAsync(paths, cancellationToken).ConfigureAwait(false);
        SettingsManager.Configure(services.Settings);
        return services;
    }

    internal static async Task<ApplicationServices> CreateAsync(
        IApplicationPathService paths, CancellationToken cancellationToken = default)
    {
        await paths.InitializeAsync(cancellationToken).ConfigureAwait(false);

        FileLoggingService logging = new(paths);
        AtomicJsonStore jsonStore = new();
        SettingsService settings = new(paths, jsonStore, logging);
        await settings.LoadAsync(cancellationToken).ConfigureAwait(false);
        ProcessRunner processRunner = new(logging);
        TrustedDownloadSourcePolicy sourcePolicy = new();
        DependencyManifestService dependencyManifest = new(paths, sourcePolicy);
        DependencyResolver dependencyResolver = new(dependencyManifest, settings, paths);
        AuthenticodeVerificationService authenticode = new();
        DependencyVersionService dependencyVersions = new(processRunner, authenticode);
        FileDownloadService fileDownloads = new(sourcePolicy, logging);
        SafeArchiveExtractor archiveExtractor = new();
        HashVerificationService hashVerification = new();
        DependencyInstallerService installerImplementation = new(
            dependencyManifest,
            dependencyResolver,
            dependencyVersions,
            fileDownloads,
            archiveExtractor,
            hashVerification,
            paths,
            logging);
        DependencyInstaller dependencyInstaller = new(installerImplementation);
        CookieArgumentProvider cookieArguments = new(paths, logging);
        DirectHttpDownloadEngine directEngine = new();
        YtDlpDownloadEngine ytDlpEngine = new(
            dependencyResolver,
            settings,
            paths,
            processRunner,
            cookieArguments,
            logging);
        Aria2DownloadEngine aria2Engine = new(dependencyResolver, settings, processRunner, directEngine);
        FfmpegMediaProcessor mediaProcessor = new(dependencyResolver, processRunner, logging);
        IUiDispatcher dispatcher = Application.Current is null
            ? new ImmediateDispatcher()
            : new WpfUiDispatcher(Application.Current.Dispatcher);
        DownloadQueueService downloadQueue = new(
            new IDownloadEngine[] { ytDlpEngine, directEngine, aria2Engine },
            settings,
            dispatcher,
            logging);
        HistoryService history = new(paths, jsonStore, logging);
        StatisticsService statistics = new(paths, jsonStore, logging);
        await history.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await statistics.InitializeAsync(cancellationToken).ConfigureAwait(false);
        DownloadActivityRecorder activityRecorder = new(downloadQueue, history, statistics, logging);
        ApplicationDiagnosticService diagnostics = new(paths, settings, dependencyInstaller, logging);

        return new ApplicationServices(
            paths,
            logging,
            jsonStore,
            settings,
            processRunner,
            dependencyManifest,
            dependencyResolver,
            dependencyVersions,
            dependencyInstaller,
            fileDownloads,
            archiveExtractor,
            hashVerification,
            cookieArguments,
            mediaProcessor,
            downloadQueue,
            history,
            statistics,
            activityRecorder,
            diagnostics);
    }

    public async ValueTask DisposeAsync()
    {
        await DownloadQueue.DisposeAsync().ConfigureAwait(false);
        await ActivityRecorder.DisposeAsync().ConfigureAwait(false);

        if (DependencyResolver is IDisposable disposableResolver)
        {
            disposableResolver.Dispose();
        }

        if (FileDownloads is IDisposable disposableDownloads)
        {
            disposableDownloads.Dispose();
        }

        await Logging.DisposeAsync().ConfigureAwait(false);
    }
}
