using System.Windows;
using System.Windows.Threading;
using IDM_UltraV3Pro.AppServices;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Views;
using Microsoft.Win32;

namespace IDM_UltraV3Pro;

public partial class App : Application
{
    private SingleInstanceGuard? _singleInstance;

    public static ApplicationServices? Services { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        bool isolated = e.Args.Contains("--isolated-acceptance", StringComparer.OrdinalIgnoreCase);

        try
        {
            UiText.Current.Apply("system");
            // A second process must not initialize storage or clean up another session's files.
            _singleInstance = SingleInstanceGuard.Acquire();
            if (!_singleInstance.IsPrimaryInstance)
            {
                UiText.Current.Apply(SingleInstanceGuard.ReadLanguage());
                MessageBox.Show(
                    UiText.Format("SwitchWindow", ApplicationVersion.Name),
                    UiText.Get("AlreadyRunning"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Shutdown(0);
                return;
            }

            Services = await ApplicationServices.CreateAsync(isolated).ConfigureAwait(true);
            UiText.Current.Apply(Services.Settings.Current.UiLanguage);
            _singleInstance.PublishLanguage(UiText.Current.Code);
            RegisterGlobalExceptionHandlers();
            Services.Logging.Information("Startup", "Application services initialized.");
            ApplicationPalette.Apply(this, Services.Settings.Current.Appearance);
            Services.Settings.SettingsChanged += OnSettingsChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            MainWindow window = new();
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
        }
        catch (Exception exception)
        {
            Services?.Logging.Critical("Startup", "Application startup failed.", exception);
            if (!isolated)
            {
                WriteStartupCrashLog(exception);
            }
            MessageBox.Show(
                UiText.Get("StartupFailed") + "\n\n" + SensitiveDataRedactor.Redact(exception.Message),
                ApplicationVersion.Name,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) =>
        Dispatcher.BeginInvoke(() =>
        {
            UiText.Current.Apply(settings.UiLanguage);
            _singleInstance?.PublishLanguage(UiText.Current.Code);
            ApplicationPalette.Apply(this, settings.Appearance);
        });

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (Services?.Settings.Current.Appearance == "system")
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (Services?.Settings.Current.Appearance == "system")
                {
                    ApplicationPalette.Apply(this, "system");
                }
            });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Services?.Logging.Information("Shutdown", "Application shutdown started.");
            if (Services is not null)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                Services.Settings.SettingsChanged -= OnSettingsChanged;
                Services.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine($"Shutdown failed: {exception}");
        }
        finally
        {
            _singleInstance?.Dispose();
            UnregisterGlobalExceptionHandlers();
            Services = null;
        }

        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void UnregisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Services?.Logging.Error("UnhandledException", "An unhandled UI exception was intercepted.", e.Exception);
        e.Handled = true;

        MessageBox.Show(
            UiText.Get("OperationFailed") + "\n\n" + SensitiveDataRedactor.Redact(e.Exception.Message),
            ApplicationVersion.Name,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Exception? exception = e.ExceptionObject as Exception;
        Services?.Logging.Critical(
            "UnhandledException",
            $"An unhandled application-domain exception occurred. Terminating={e.IsTerminating}.",
            exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Services?.Logging.Error("UnhandledException", "An unobserved task exception was intercepted.", e.Exception);
        e.SetObserved();
    }

    private static void WriteStartupCrashLog(Exception exception)
    {
        try
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "IDM_UltraV3Pro",
                "Logs");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"startup-crash-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.log");
            string content = SensitiveDataRedactor.Redact(
                $"{DateTimeOffset.Now:O}{Environment.NewLine}{exception}");
            File.WriteAllText(path, content, System.Text.Encoding.UTF8);
        }
        catch (Exception fallbackException) when (fallbackException is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Unable to write startup crash log: {fallbackException.Message}");
        }
    }
}
