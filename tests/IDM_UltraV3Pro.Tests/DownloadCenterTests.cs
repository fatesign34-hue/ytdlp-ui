using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IDM_UltraV3Pro.AppServices;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.ViewModels;
using IDM_UltraV3Pro.Views;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class DownloadCenterTests
{
    [TestMethod]
    public void CoverRejectsUntrustedOrCredentialedUris()
    {
        Assert.IsTrue(PreviewCover.IsAllowed(new Uri("https://i.ytimg.com/vi/sample/cover.jpg")));
        foreach (string url in new[] { "http://i.ytimg.com/a", "https://127.0.0.1/test", "file:///C:/x",
                     "https://i.ytimg.com.example.invalid/a", "https://user@i.ytimg.com/a", "https://i.ytimg.com:9000/a" })
        {
            Assert.IsFalse(PreviewCover.IsAllowed(new Uri(url)));
        }
    }

    [STATestMethod]
    public void ReadOnlyFiltersTrackStatusAndSearchWithoutMatchingUrlQueries()
    {
        using DownloadTask first = new() { Title = "Sample", Url = "https://example.invalid/?query=hidden" };
        using DownloadTask second = new() { Title = "Other" };
        ObservableCollection<DownloadTask> tasks = [first, second];
        var list = new TaskListViewModel(new ReadOnlyObservableCollection<DownloadTask>(tasks));
        list.Search = "hidden";
        Assert.AreEqual(0, list.VisibleTasks.Count);
        list.Search = " sAMpLe ";
        Assert.AreSame(first, list.VisibleTasks.GetItemAt(0));
        list.Filter = list.Filters.Single(f => f.Label == "进行中");
        Assert.AreEqual(0, list.VisibleTasks.Count);
        first.PrepareForQueue(false);
        first.TransitionTo(DownloadStatus.Resolving);
        list.TaskChanged(nameof(DownloadTask.Status));
        Assert.AreEqual(1, list.Filter.Count);
        Assert.AreSame(first, list.VisibleTasks.GetItemAt(0));
        first.MarkCancelled();
        list.TaskChanged(nameof(DownloadTask.Status));
        Assert.AreEqual(0, list.VisibleTasks.Count);
        list.ClearFiltersCommand.Execute(null);
        Assert.AreEqual(2, list.VisibleTasks.Count);
        Assert.AreEqual(2, tasks.Count);
    }

    [STATestMethod]
    [DoNotParallelize]
    public void CompiledWindowsBindTasksAndPreviewOptionsWithoutRealDownloads()
    {
        using TestDirectory directory = new();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var name in new[] { "Dark", "Controls" })
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"/ytdlp-ui;component/Resources/{name}.xaml", UriKind.Relative)
            });
        }
        var trace = PresentationTraceSources.DataBindingSource;
        using var errors = new StringWriter();
        using var listener = new TextWriterTraceListener(errors);
        var level = trace.Switch.Level;
        trace.Listeners.Add(listener);
        trace.Switch.Level = SourceLevels.Error;
        var services = ApplicationServices.CreateAsync(new TestApplicationPathService(directory.Root)).GetAwaiter().GetResult();
        try
        {
            using var model = new MainWindowViewModel(services);
            model.UrlInput = "https://media.example.invalid/watch";
            model.DownloadFolder = @"C:\Media";
            model.SetDependencyStatus(true, "Demo");
            model.PauseQueueCommand.Execute(null);
            Assert.IsTrue(model.PreviewCommand.CanExecute(null));
            model.SelectedMode = DownloadMode.DirectFile;
            Assert.IsFalse(model.PreviewCommand.CanExecute(null));
            Assert.IsTrue(model.AddUrlCommand.CanExecute(null));
            model.SelectedMode = DownloadMode.Video;
            var main = new MainWindow(model);
            ShowOffscreen(main);
            var grid = (DataGrid)main.FindName("DownloadGrid");
            Assert.IsFalse(grid.HasItems);
            string preference = services.Settings.Current.PreferredAudioFormat;
            model.SelectedMode = DownloadMode.AudioOnly;
            Pump(main);
            var audio = Children<ComboBox>(main).Single(box => box.Items.Contains("flac"));
            Assert.IsTrue(audio.IsVisible);
            audio.SelectedItem = "flac";
            Assert.AreEqual("flac", model.SelectedAudioFormat);
            Assert.AreEqual(preference, services.Settings.Current.PreferredAudioFormat);
            model.SelectedMode = DownloadMode.Video;
            Pump(main);
            Assert.IsFalse(audio.IsVisible);

            using var first = new DownloadTask { Url = model.UrlInput, Title = "海岸线航拍 · 夏日清晨", SaveFolder = model.DownloadFolder };
            using var second = new DownloadTask { Url = model.UrlInput, Title = "Field recordings · Piano Session", SaveFolder = model.DownloadFolder };
            foreach (var task in new[] { first, second })
            {
                services.DownloadQueue.EnqueueAsync(task).GetAwaiter().GetResult();
                task.TransitionTo(DownloadStatus.Resolving);
                task.SetSupportsPause(true);
                task.TransitionTo(DownloadStatus.Downloading);
                task.ApplyProgress(new DownloadProgress(45, 47185920, 104857600, 1572864, TimeSpan.FromSeconds(37)));
            }

            second.MarkPaused();
            Pump(main);
            Assert.AreEqual(2, grid.Items.Count);
            Assert.AreEqual(1, model.TaskList.Filters.Single(f => f.Label == "已暂停").Count);
            Assert.IsTrue(Children<Button>(grid).Any(b => b.IsVisible && Equals(b.Content, "暂停")));
            Assert.IsTrue(Children<Button>(grid).Any(b => b.IsVisible && Equals(b.Content, "恢复")));
            Capture(main, "queue");
            grid.SelectedItem = first;
            Assert.AreEqual("#FF0B111B", main.Background.ToString());
            ApplicationPalette.Apply(app, "light");
            Pump(main);
            Assert.AreEqual("#FFF1F5F8", app.FindResource("CanvasBrush").ToString());
            Assert.AreEqual("#FFF1F5F8", main.Background.ToString());
            Assert.AreSame(app.FindResource("PanelBrush"), grid.Background);
            Assert.AreEqual(2, grid.Items.Count);
            Assert.AreSame(first, grid.SelectedItem);
            Capture(main, "light");
            CheckLanguages(main, grid, first);
            CheckSmallDisplay(main, (TextBox)main.FindName("UrlBox"),
                Children<Button>(main).Single(b => Equals(b.Content, UiText.Get("ResumeQueue"))));
            ApplicationPalette.Apply(app, "dark");
            Pump(main);
            Assert.AreEqual("#FF0B111B", main.Background.ToString());
            ((CheckBox)main.FindName("Compact")).IsChecked = true;
            main.Width = main.MinWidth;
            Pump(main);
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(second);
            Assert.IsTrue(row.ActualHeight < 50, $"Compact row: {row.ActualHeight}");
            var more = Children<Button>(row).Single(b => b.ContextMenu != null);
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(main);
            var log = more.ContextMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "查看日志"));
            Assert.AreSame(second, log.CommandParameter);
            Assert.AreSame(model.ViewTaskLogCommand, log.Command);
            more.ContextMenu.IsOpen = false;
            var taskLog = new TaskLogWindow(second) { Height = 480 };
            ShowOffscreen(taskLog);
            var closeLog = Children<Button>(taskLog).Single(b => Equals(b.Content, UiText.Get("Close")));
            AssertInside(taskLog, closeLog);
            closeLog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(main);
            Assert.IsFalse(taskLog.IsVisible, "The modeless task log must close via its own button.");
            CheckHistory(services);
            CheckSelection(services.DownloadQueue, directory);
            CheckAppearance(services);
            Pump(main);
            Assert.AreEqual(@"C:\Media", model.DownloadFolder);
            Assert.AreEqual("flac", model.SelectedAudioFormat);
            CheckPresetsAndRecovery(main, model, services);
            CheckLargeQueue(main, grid);
            main.Close();
            listener.Flush();
            Assert.AreEqual("", errors.ToString());
        }
        finally
        {
            UiText.Current.Apply("zh-Hans");
            trace.Listeners.Remove(listener);
            trace.Switch.Level = level;
            services.DisposeAsync().AsTask().GetAwaiter().GetResult();
            app.Shutdown();
        }
    }

    private static void CheckLargeQueue(MainWindow main, DataGrid grid)
    {
        // Bind the real row template to a large offline list without starting workers or writing history.
        var tasks = new ObservableCollection<DownloadTask>();
        try
        {
            for (int i = 0; i < 2000; i++)
            {
                tasks.Add(new DownloadTask { Title = $"Clip {i:D4}", SaveFolder = @"C:\Media" });
            }

            var list = new TaskListViewModel(new ReadOnlyObservableCollection<DownloadTask>(tasks));
            var timer = Stopwatch.StartNew();
            grid.ItemsSource = list.VisibleTasks;
            Pump(main);
            Assert.AreEqual(tasks.Count, grid.Items.Count);
            int realized = Children<DataGridRow>(grid).Count();
            Assert.IsTrue(realized is > 0 and < 100, $"Unexpected row count: {realized}");
            long initial = timer.ElapsedMilliseconds;
            long before = GC.GetTotalMemory(true);
            for (int step = 0; step < 10; step++)
            {
                list.Search = $"Clip {1999 - step}";
                Pump(main);
                Assert.AreSame(tasks[1999 - step], grid.Items[0]);
                Assert.AreEqual(1, grid.Items.Count);
                list.ClearFiltersCommand.Execute(null);
                grid.ScrollIntoView(tasks[step % 2 == 0 ? 1999 : 0]);
                Pump(main);
                Assert.AreEqual(2000, grid.Items.Count);
            }

            long after = GC.GetTotalMemory(true);
            Console.WriteLine($"Queue: 2000 items, {realized} rows, first layout {initial} ms, " +
                $"10 searches + resets + scrolls {timer.ElapsedMilliseconds - initial} ms, managed {before} -> {after} bytes.");
        }
        finally
        {
            grid.ItemsSource = null;
            foreach (var task in tasks)
            {
                task.Dispose();
            }
        }
    }

    private static void CheckPresetsAndRecovery(MainWindow main, MainWindowViewModel model, ApplicationServices services)
    {
        var presets = (ComboBox)main.FindName("PresetBox");
        Assert.AreEqual(7, presets.Items.Count);
        AppSettings defaults = services.Settings.Current;
        foreach (var (preset, mode, output, resolution) in new[]
                 {
                     (MediaPreset.BestQuality, DownloadMode.Video, "mkv", "best"),
                     (MediaPreset.Mp4FullHd, DownloadMode.Video, "mp4", "1080"),
                     (MediaPreset.SaveSpace, DownloadMode.Video, "mp4", "720"),
                     (MediaPreset.OriginalAudio, DownloadMode.AudioOnly, "best", ""),
                     (MediaPreset.Mp3Audio, DownloadMode.AudioOnly, "mp3", ""),
                     (MediaPreset.Compatibility, DownloadMode.BestCompatible, "mp4", "best")
                 })
        {
            presets.SelectedItem = preset;
            Pump(main);
            Assert.AreEqual(preset, model.Preset);
            Assert.AreEqual(mode, model.SelectedMode);
            Assert.AreEqual(output, model.IsAudio ? model.SelectedAudioFormat : model.SelectedContainer);
            if (!model.IsAudio)
            {
                Assert.AreEqual(resolution, model.SelectedResolution);
            }
        }

        Assert.AreEqual(defaults.DefaultDownloadMode, services.Settings.Current.DefaultDownloadMode);
        Assert.AreEqual(defaults.PreferredResolution, services.Settings.Current.PreferredResolution);
        Assert.AreEqual(defaults.PreferredAudioFormat, services.Settings.Current.PreferredAudioFormat);
        model.SelectedMode = DownloadMode.DirectFile;
        Assert.AreEqual(MediaPreset.Custom, presets.SelectedItem);
        presets.SelectedItem = MediaPreset.Mp4FullHd;
        model.SelectedResolution = "480";
        Assert.AreEqual(MediaPreset.Custom, presets.SelectedItem);
        presets.SelectedItem = MediaPreset.SaveSpace;
        model.UrlInput = "https://media.example.invalid/clip";
        Assert.IsTrue(model.IsQueuePaused);
        ExecuteOnDispatcher(main, model.AddUrlCommand);
        PumpUntil(main, () => model.Tasks.Count == 3 && model.UrlInput.Length == 0);
        var added = model.Tasks.Last();
        Assert.AreEqual(MediaPreset.SaveSpace, added.Preset);
        Assert.AreEqual("720", added.PreferredResolution);

        // A successful task must replace its stale "queued" notice, even after resume.
        added.TransitionTo(DownloadStatus.Resolving);
        added.SetSupportsPause(true);
        added.TransitionTo(DownloadStatus.Downloading);
        added.MarkPaused();
        main.Dispatcher.Invoke(() => model.ResumeTaskCommand.Execute(added), DispatcherPriority.Normal);
        PumpUntil(main, () => added.Status == DownloadStatus.Queued);
        added.TransitionTo(DownloadStatus.Resolving);
        added.TransitionTo(DownloadStatus.Downloading);
        added.MarkCompleted(new DownloadEngineResult(DownloadEngineOutcome.Success, ["sample.mp4"], 4, 4, 1));
        Pump(main);
        StringAssert.Contains(model.StatusMessage, UiText.Get("Completed"));
        StringAssert.Contains(model.StatusMessage, "sample.mp4");

        // There is no manifest under the isolated test application directory. No network or cookies.
        model.UrlInput = "https://media.example.invalid/second";
        var recovery = (Border)main.FindName("RecoveryBar");
        Assert.IsFalse(recovery.IsVisible);
        ExecuteOnDispatcher(main, model.PreviewCommand);
        PumpUntil(main, () => recovery.IsVisible && !model.IsPreviewing);
        Assert.AreEqual(3, model.Tasks.Count);
        Assert.IsTrue(Children<Button>(recovery).Any(b => b.IsEnabled && b.Command == model.CookieSettingsCommand));
        Assert.IsTrue(Children<Button>(recovery).Any(b => b.IsEnabled && b.Command == model.OpenDependenciesCommand));
        var retry = Children<Button>(recovery).Single(b => b.Command == model.PreviewCommand);
        Assert.IsTrue(retry.IsEnabled);
        Capture(main, "recovery");
        ExecuteOnDispatcher(main, retry.Command);
        PumpUntil(main, () => recovery.IsVisible && !model.IsPreviewing);
        Assert.AreEqual(3, model.Tasks.Count);
        Assert.AreEqual("https://media.example.invalid/second", model.UrlInput);
        Assert.IsFalse(services.Settings.Current.EnableCookie);
        model.UrlInput = "https://media.example.invalid/another";
        Pump(main);
        Assert.IsFalse(recovery.IsVisible);
    }

    private static void ExecuteOnDispatcher(Window window, System.Windows.Input.ICommand command)
    {
        // An STA test is not itself a WPF event. Run the interaction with the window's UI context.
        window.Dispatcher.Invoke(() =>
        {
            Assert.IsInstanceOfType<DispatcherSynchronizationContext>(SynchronizationContext.Current);
            Assert.IsTrue(command.CanExecute(null));
            command.Execute(null);
        }, DispatcherPriority.Normal);
    }

    private static void PumpUntil(Window window, Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            Pump(window);
            Assert.IsLessThan(TimeSpan.FromSeconds(5), timer.Elapsed, "Timed out waiting for the WPF dispatcher.");
        }
        while (!ready());
    }

    private static void AssertInside(Window window, FrameworkElement element)
    {
        Assert.IsTrue(WindowWorkArea.GetEnabled(window));
        var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var rect = element.TransformToAncestor(client).TransformBounds(new Rect(element.RenderSize));
        Assert.IsTrue(element.IsVisible && rect.Width > 0 && rect.Height > 0 &&
            rect.Left >= -1 && rect.Top >= -1 && rect.Right <= client.ActualWidth + 1 && rect.Bottom <= client.ActualHeight + 1,
            $"{window.Title} / {element.Name}: {rect} outside {client.RenderSize}.");
    }

    private static void CheckHistory(ApplicationServices services)
    {
        var window = new DownloadHistoryWindow(services.History) { Width = 900, Height = 480 };
        ShowOffscreen(window);
        var grid = (DataGrid)window.FindName("HistoryGrid");
        var title = (TextBox)window.FindName("FullTitle");
        var path = (TextBox)window.FindName("FullPath");
        var sample = new DownloadHistoryItem
        {
            Title = string.Concat(Enumerable.Repeat("海岸线航拍 · Seaside recording — ", 6)),
            FilePath = @"C:\Media\" + new string('x', 165) + ".mp4",
            Status = "Completed",
            Engine = "YtDlp",
            CreatedAt = DateTimeOffset.UnixEpoch,
            DownloadMode = "Video"
        };
        grid.ItemsSource = new[] { sample };
        string[] actions = ["OpenFileButton", "OpenFolderButton", "RedownloadButton", "CopyUrlButton", "DeleteButton"];
        void AssertSelectionActions(bool enabled)
        {
            foreach (var name in actions)
            {
                Assert.AreEqual(enabled, ((Button)window.FindName(name)).IsEnabled, name);
            }

            Assert.IsTrue(((Button)window.FindName("ClearButton")).IsEnabled);
        }

        Assert.IsFalse(path.IsVisible);
        AssertSelectionActions(false);
        grid.SelectedItem = sample;
        Pump(window);
        AssertSelectionActions(true);
        Assert.IsTrue(title.IsReadOnly && path.IsReadOnly);
        Assert.AreEqual(sample.Title, title.Text);
        Assert.AreEqual(sample.FilePath, path.Text);
        Assert.IsTrue(grid.ActualHeight >= 100);
        Assert.IsTrue(grid.Columns[2].ActualWidth >= 100);
        Assert.IsTrue(grid.Columns[7].ActualWidth >= 150);
        AssertInside(window, title);
        AssertInside(window, path);
        AssertInside(window, (Button)window.FindName("OpenFolderButton"));
        Capture(window, "history-long");
        grid.SelectedItem = null;
        Pump(window);
        Assert.IsFalse(path.IsVisible);
        AssertSelectionActions(false);
        window.Close();
    }

    private static void CheckLanguages(MainWindow main, DataGrid grid, DownloadTask first)
    {
        foreach (UiText.Choice language in UiText.Languages)
        {
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            UiText.Current.Apply(language.Code);
            Pump(main);
            var strings = UiText.Load(language.Code);
            Assert.AreEqual(strings["Status"], grid.Columns[1].Header);
            Assert.AreEqual(strings["QueuePaused"], ((MainWindowViewModel)main.DataContext).StatusMessage);
            Assert.IsTrue(main.Title.EndsWith(strings["Downloads"], StringComparison.Ordinal));
            StringAssert.StartsWith(main.Title, "ytdlp-ui 3.1.0");
            Assert.IsTrue(Children<Button>(main).Any(b => Equals(b.Content, strings["Quick"])));
            Assert.IsTrue(Children<TextBlock>(grid).Any(t => t.Text == strings["Downloading"]));
            Assert.AreSame(first, grid.SelectedItem);
            Assert.AreEqual(2, grid.Items.Count);
            var quick = Children<Button>(main).Single(b => Equals(b.Content, strings["Quick"]));
            var link = (TextBox)main.FindName("UrlBox");
            Assert.IsTrue(quick.IsVisible && quick.ActualWidth >= 80 && link.ActualWidth >= 160);
            Assert.IsTrue(grid.ActualHeight > 100);
            Assert.IsTrue(main.ActualHeight <= 480, $"Small work area: {main.ActualHeight}");
            AssertInside(main, Children<Button>(main).Single(b => Equals(b.Content, strings["ResumeQueue"])));
            var status = Children<TextBlock>(grid).First(t => t.Text == strings["Downloading"]);
            var measure = new TextBlock
            {
                Text = status.Text,
                FontFamily = status.FontFamily,
                FontSize = status.FontSize,
                FontWeight = status.FontWeight
            };
            measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.IsTrue(grid.Columns[1].ActualWidth >= measure.DesiredSize.Width + 10,
                $"{language.Code} column: {grid.Columns[1].ActualWidth} for {measure.DesiredSize.Width} of text plus padding");
            Assert.IsTrue(grid.Columns[5].ActualWidth >= 78, $"{language.Code} ETA: {grid.Columns[5].ActualWidth}");
            Assert.IsTrue(status.ActualWidth + 1 >= measure.DesiredSize.Width,
                $"{language.Code} status: {status.ActualWidth} < {measure.DesiredSize.Width}");
            foreach (int dpi in new[] { 96, 120, 144, 192 })
            {
                Capture(main, $"queue-{language.Code}-{dpi}", dpi);
            }

            main.Width = 1220;
            main.Height = 760;
            Pump(main);
            Assert.AreSame(first, grid.SelectedItem);
            Capture(main, "queue-" + language.Code);
        }

        UiText.Current.Apply("zh-Hans");
        Pump(main);
    }

    private static void CheckSmallDisplay(Window window, FrameworkElement primary, FrameworkElement action)
    {
        var original = new Size(window.Width, window.Height);
        var minimum = new Size(window.MinWidth, window.MinHeight);
        window.MinWidth = window.MinHeight = 0;
        window.Width = 683;
        window.Height = 340;
        Pump(window);
        foreach (var control in new[] { primary, action })
        {
            control.BringIntoView();
            Pump(window);
            Assert.IsTrue(control.ActualWidth > 30 && control.ActualHeight >= 20, control.Name);
            AssertInside(window, control);
        }

        window.MinWidth = minimum.Width;
        window.MinHeight = minimum.Height;
        window.Width = original.Width;
        window.Height = original.Height;
        Pump(window);
        AssertInside(window, action);
    }

    private static void CheckAppearance(ApplicationServices services)
    {
        var settings = new SettingsWindow(services.Settings);
        ShowOffscreen(settings);
        var tabs = Children<TabControl>(settings).Single();
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "高级"));
        Pump(settings);
        var appearance = (ComboBox)settings.FindName("AppearanceBox");
        Assert.IsTrue(appearance.IsVisible);
        Assert.AreEqual("深色", appearance.SelectedItem);
        appearance.SelectedItem = "跟随系统";
        var language = (ComboBox)settings.FindName("LanguageBox");
        Assert.AreEqual(UiText.Languages.Count + 1, language.Items.Count);
        language.SelectedValue = "ja";
        var candidate = settings.ReadSettingsFromControls();
        Assert.AreEqual("ja", candidate.UiLanguage);
        Assert.AreEqual("system", candidate.Appearance);
        settings.Close();
        var result = Task.Run(() => services.Settings.SaveAsync(candidate)).GetAwaiter().GetResult();
        Assert.IsTrue(result.IsValid);
        var persisted = Task.Run(() => services.Settings.LoadAsync()).GetAwaiter().GetResult();
        Assert.AreEqual("system", persisted.Appearance);
        Assert.AreEqual("ja", persisted.UiLanguage);
        var restored = new SettingsWindow(services.Settings);
        Assert.AreEqual("ja", ((ComboBox)restored.FindName("LanguageBox")).SelectedValue);
        Assert.AreEqual("跟随系统", ((ComboBox)restored.FindName("AppearanceBox")).SelectedItem);
        restored.Close();
        UiText.Current.Apply(persisted.UiLanguage);
        var localized = new SettingsWindow(services.Settings);
        ShowOffscreen(localized);
        Assert.AreEqual("設定", localized.Title);
        Assert.AreEqual("日本語", ((ComboBox)localized.FindName("LanguageBox")).SelectedItem.ToString());
        ((TextBox)localized.FindName("DownloadPathBox")).Text = @"C:\Media";
        Pump(localized);
        Capture(localized, "settings-ja");
        localized.Height = 480;
        localized.Width = localized.MinWidth;
        Pump(localized);
        Assert.IsTrue(localized.ActualHeight <= 480);
        AssertInside(localized, (Button)localized.FindName("SaveButton"));
        CheckSmallDisplay(localized, (ComboBox)localized.FindName("LanguageBox"), (Button)localized.FindName("SaveButton"));
        Capture(localized, "settings-small-ja");
        localized.Close();
        UiText.Current.Apply("zh-Hans");
    }

    private static void CheckSelection(IDownloadQueueService queue, TestDirectory directory)
    {
        using var task = new DownloadTask { Title = "海岸线航拍 · 夏日清晨", SaveFolder = directory.Root };
        MediaInfo info = new(task.Title, "Studio", TimeSpan.FromMinutes(4), null, false, null,
        [
            new("137", "", "mp4", 1920, 1080, 60, "avc1", "none", 104857600, 4200, true, "SDR"),
            new("140", "", "m4a", null, null, null, "none", "aac", 4194304, 128, Language: "zh"),
            new("18", "", "mp4", 640, 360, 30, "avc1", "aac", null, 850)
        ])
        { Subtitles = [new("zh-Hans", false)] };
        var model = new MediaSelectionViewModel(info, task, queue);
        Task.Run(() => model.CheckFolderAsync(task.SaveFolder, default)).GetAwaiter().GetResult();
        var picker = new MediaSelectionWindow(model);
        ShowOffscreen(picker);
        Assert.AreEqual($"{UiText.Get("PickerTitle")}  ·  ytdlp-ui", picker.Title);
        var grid = (DataGrid)picker.FindName("FormatGrid");
        PumpUntil(picker, () => !model.Checking);
        Assert.AreEqual(2, grid.Items.Count);
        Assert.IsTrue(model.NeedsAudio);
        Assert.AreEqual("137", model.Selected!.Format.FormatId);
        var folder = (TextBlock)picker.FindName("FolderLabel");
        Assert.AreEqual(directory.Root, folder.Text);
        folder.Text = @"C:\Media";
        Pump(picker);
        Capture(picker, "picker");
        var filters = Children<ComboBox>((ItemsControl)picker.FindName("TrackFilters")).ToArray();
        Assert.AreEqual(5, filters.Length);
        filters[0].SelectedItem = "360p";
        Pump(picker);
        Assert.AreEqual(1, grid.Items.Count);
        Assert.AreEqual("18", model.Selected!.Format.FormatId);
        filters[1].SelectedItem = "60 FPS";
        Pump(picker);
        Assert.AreEqual(0, grid.Items.Count);
        Assert.IsFalse(model.CanConfirm);
        model.ClearFiltersCommand.Execute(null);
        Pump(picker);
        var recommendation = (Button)picker.FindName("RecommendationButton");
        recommendation.Command.Execute(null);
        Pump(picker);
        Assert.AreEqual(2, grid.Items.Count);
        Assert.AreSame(model.Selected, grid.SelectedItem);
        Assert.AreEqual("137", model.Selected!.Format.FormatId);
        var nameBox = (TextBox)picker.FindName("NameBox");
        picker.Dispatcher.Invoke(() =>
        {
            nameBox.Text = "Old name";
            nameBox.Text = "Seaside?.mkv";
        }, DispatcherPriority.Normal);
        Assert.IsFalse(model.CanConfirm);
        PumpUntil(picker, () => model.CanConfirm);
        Assert.AreEqual("Seaside_.mp4", model.FileName);
        var outputBox = Children<ComboBox>(picker).Single(box => box.Items.OfType<string>().Contains("mp4"));
        var audioToggle = Children<CheckBox>(picker).Single(box => Equals(box.Content, UiText.Get("Extract")));
        Assert.AreEqual("mp4", outputBox.SelectedItem);
        picker.Dispatcher.Invoke(() => audioToggle.IsChecked = true, DispatcherPriority.Normal);
        Pump(picker);
        Assert.AreEqual("140", model.Selected!.Format.FormatId);
        Assert.IsFalse(model.NeedsAudio);
        Assert.AreEqual("mp3", model.Container);
        Assert.AreEqual("mp3", outputBox.SelectedItem);
        Capture(picker, "mp3");
        Assert.IsTrue(Children<TextBlock>(outputBox).Any(t => t.IsVisible && t.Text == "mp3"));
        model.Container = "opus";
        Pump(picker);
        Assert.AreEqual("opus", outputBox.SelectedItem);
        Assert.IsTrue(Children<TextBlock>(outputBox).Any(t => t.IsVisible && t.Text == "opus"));
        picker.Dispatcher.Invoke(() => audioToggle.IsChecked = false, DispatcherPriority.Normal);
        Pump(picker);
        Assert.AreEqual("mp4", outputBox.SelectedItem);
        Assert.IsTrue(Children<TextBlock>(outputBox).Any(t => t.IsVisible && t.Text == "mp4"));
        Assert.AreEqual("mp4", model.Container);
        Assert.AreEqual("137", model.Selected!.Format.FormatId);
        Assert.AreEqual("140", model.Companion!.Format.FormatId);
        picker.Close();

        var progressive = new MediaSelectionWindow(new MediaSelectionViewModel(
            info with { Formats = [new("240p", "", "mp4", 426, 240, 24, null, null, 1125344, null)] }, task, queue));
        ShowOffscreen(progressive);
        PumpUntil(progressive, () => !((MediaSelectionViewModel)progressive.DataContext).Checking);
        var toggle = Children<CheckBox>(progressive).Single(box => Equals(box.Content, UiText.Get("Extract")));
        var formats = Children<ComboBox>(progressive).Single(box => box.Items.OfType<string>().Contains("mp4"));
        progressive.Dispatcher.Invoke(() => toggle.IsChecked = true, DispatcherPriority.Input);
        Pump(progressive);
        Capture(progressive, "mp3-progressive");
        Assert.AreEqual("mp3", formats.SelectedItem);
        Assert.IsTrue(Children<TextBlock>(formats).Any(t => t.IsVisible && t.Text == "mp3"));
        progressive.Close();

        UiText.Current.Apply("de");
        var localized = new MediaSelectionWindow(new MediaSelectionViewModel(info, task, queue));
        localized.Width = localized.MinWidth;
        localized.Height = localized.MinHeight;
        ShowOffscreen(localized);
        PumpUntil(localized, () => !((MediaSelectionViewModel)localized.DataContext).Checking);
        ((TextBlock)localized.FindName("FolderLabel")).Text = @"C:\Media";
        Pump(localized);
        Capture(localized, "picker-de");
        Assert.IsTrue(localized.ActualHeight <= 480);
        Assert.IsTrue(((DataGrid)localized.FindName("FormatGrid")).ActualHeight >= 100);
        var options = (ScrollViewer)localized.FindName("SelectionOptions");
        Assert.IsTrue(options.ScrollableHeight > 0 && options.ViewportHeight >= 40);
        AssertInside(localized, (Button)localized.FindName("EnqueueButton"));
        options.ScrollToBottom();
        Pump(localized);
        Assert.IsTrue(options.VerticalOffset > 0);
        AssertInside(localized, (Button)localized.FindName("BrowseButton"));
        AssertInside(localized, (Button)localized.FindName("EnqueueButton"));
        Capture(localized, "picker-de-scrolled");
        CheckSmallDisplay(localized, (Button)localized.FindName("BrowseButton"), (Button)localized.FindName("EnqueueButton"));
        localized.Close();
        UiText.Current.Apply("zh-Hans");
    }

    private static void ShowOffscreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowInTaskbar = window.ShowActivated = false;
        window.Left = window.Top = -10000;
        window.Show();
        Pump(window);
    }

    private static void Pump(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static IEnumerable<T> Children<T>(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Children<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static void Capture(Window window, string name, int dpi = 96)
    {
        if (Environment.GetEnvironmentVariable("IDM_CAPTURE_TEST_VIEWS") != "1")
        {
            return;
        }

        var visual = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * dpi / 96),
            (int)Math.Ceiling(visual.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string prefix = Environment.GetEnvironmentVariable("IDM_VIEW_SET") ?? "";
        if (prefix.Length > 0 && prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            name = prefix + "-" + name;
        }
        using var output = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        encoder.Save(output);
    }
}
