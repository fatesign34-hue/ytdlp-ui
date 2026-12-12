using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Settings;
using Microsoft.Win32;

namespace IDM_UltraV3Pro.Views;

public partial class SettingsWindow : Window
{
    private readonly ISettingsService _settingsService;
    private AppSettings _settings;

    public SettingsWindow()
    {
        InitializeComponent();

        _settingsService = App.Services?.Settings
            ?? throw new InvalidOperationException("Settings service is unavailable.");

        _settings = _settingsService.Current;

        DefaultModeBox.ItemsSource = Enum.GetValues<DownloadMode>();
        ResolutionBox.ItemsSource = new[] { "best", "2160", "1440", "1080", "720", "480", "360" };
        VideoContainerBox.ItemsSource = new[] { "mp4", "mkv", "webm" };
        AudioFormatBox.ItemsSource = new[] { "mp3", "m4a", "opus", "flac", "wav" };
        ClipboardBehaviorBox.ItemsSource = Enum.GetValues<ClipboardBehavior>();
        BrowserComboBox.ItemsSource = new[]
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

        LoadSettings();
    }

    private void LoadSettings()
    {
        DownloadPathBox.Text = _settings.DownloadPath;
        DefaultModeBox.SelectedItem = _settings.DefaultDownloadMode;
        ResolutionBox.SelectedItem = _settings.PreferredResolution;
        VideoContainerBox.SelectedItem = _settings.PreferredVideoContainer;
        AudioFormatBox.SelectedItem = _settings.PreferredAudioFormat;

        ConcurrencyBox.Text = _settings.MaxConcurrentDownloads.ToString(CultureInfo.InvariantCulture);
        FragmentThreadBox.Text = _settings.FragmentThreads.ToString(CultureInfo.InvariantCulture);
        Aria2ConnectionBox.Text = _settings.Aria2Connections.ToString(CultureInfo.InvariantCulture);

        SubtitleLanguagesBox.Text = _settings.SubtitleLanguages;
        ForceMp4Box.IsChecked = _settings.ForceMp4;
        SubtitleBox.IsChecked = _settings.DownloadSubtitle;
        ThumbnailBox.IsChecked = _settings.DownloadThumbnail;
        PlaylistBox.IsChecked = _settings.DownloadPlaylist;
        ArchiveBox.IsChecked = _settings.UseDownloadArchive;
        UseAria2Box.IsChecked = _settings.UseAria2;

        ClipboardEnabledBox.IsChecked = _settings.ClipboardMonitoringEnabled;
        ClipboardBehaviorBox.SelectedItem = _settings.ClipboardBehavior;
        ClipboardDedupBox.Text = _settings.ClipboardDeduplicationSeconds.ToString(CultureInfo.InvariantCulture);
        EnableCookieBox.IsChecked = _settings.EnableCookie;
        CookieBox.Text = _settings.CookieFile;
        BrowserComboBox.SelectedItem = _settings.BrowserCookieSource;

        YtDlpBox.Text = _settings.YtDlpPath;
        FFmpegBox.Text = _settings.FFmpegPath;
        FFprobeBox.Text = _settings.FFprobePath;
        Aria2Box.Text = _settings.Aria2Path;
        DenoBox.Text = _settings.JavaScriptRuntimePath;
        DebugModeBox.IsChecked = _settings.DebugMode;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = false;

        try
        {
            AppSettings candidate = ReadSettingsFromControls();
            SettingsValidationResult validation = await _settingsService.SaveAsync(candidate);

            if (!validation.IsValid)
            {
                MessageBox.Show(
                    validation.ToDisplayMessage(),
                    "设置无效",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            _settings = _settingsService.Current;
            DialogResult = true;
        }
        catch (NumericSettingInputException exception)
        {
            MessageBox.Show(
                exception.Message,
                "数值设置无效",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            exception.Target.Focus();
            exception.Target.SelectAll();
        }
        catch (Exception exception)
        {
            App.Services?.Logging.Error(
                "SettingsWindow",
                "Unable to save settings.",
                exception);

            MessageBox.Show(
                exception.Message,
                "保存设置失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            if (IsVisible)
            {
                SaveButton.IsEnabled = true;
            }
        }
    }

    private AppSettings ReadSettingsFromControls()
    {
        AppSettings candidate = _settings.Clone();

        candidate.DownloadPath = DownloadPathBox.Text.Trim();
        candidate.DefaultDownloadMode = DefaultModeBox.SelectedItem is DownloadMode mode
            ? mode
            : DownloadMode.Video;
        candidate.PreferredResolution = ResolutionBox.SelectedItem as string ?? "best";
        candidate.PreferredVideoContainer = VideoContainerBox.SelectedItem as string ?? "mp4";
        candidate.PreferredAudioFormat = AudioFormatBox.SelectedItem as string ?? "mp3";

        candidate.MaxConcurrentDownloads = ParseNumber(
            ConcurrencyBox,
            "最大并发下载",
            minimum: 1,
            maximum: 16);

        candidate.FragmentThreads = ParseNumber(
            FragmentThreadBox,
            "视频分片并发",
            minimum: 1,
            maximum: 32);

        candidate.Aria2Connections = ParseNumber(
            Aria2ConnectionBox,
            "aria2 连接数",
            minimum: 1,
            maximum: 16);

        candidate.SubtitleLanguages = SubtitleLanguagesBox.Text.Trim();
        candidate.ForceMp4 = ForceMp4Box.IsChecked == true;
        candidate.DownloadSubtitle = SubtitleBox.IsChecked == true;
        candidate.DownloadThumbnail = ThumbnailBox.IsChecked == true;
        candidate.DownloadPlaylist = PlaylistBox.IsChecked == true;
        candidate.UseDownloadArchive = ArchiveBox.IsChecked == true;
        candidate.UseAria2 = UseAria2Box.IsChecked == true;

        candidate.ClipboardMonitoringEnabled = ClipboardEnabledBox.IsChecked == true;
        candidate.ClipboardBehavior = ClipboardBehaviorBox.SelectedItem is ClipboardBehavior behavior
            ? behavior
            : ClipboardBehavior.FillOnly;
        candidate.ClipboardDeduplicationSeconds = ParseNumber(
            ClipboardDedupBox,
            "剪贴板去重时间",
            minimum: 30,
            maximum: 3600);

        candidate.EnableCookie = EnableCookieBox.IsChecked == true;
        candidate.CookieFile = CookieBox.Text.Trim();
        candidate.BrowserCookieSource = BrowserComboBox.SelectedItem as string ?? "auto";

        candidate.YtDlpPath = YtDlpBox.Text.Trim();
        candidate.FFmpegPath = FFmpegBox.Text.Trim();
        candidate.FFprobePath = FFprobeBox.Text.Trim();
        candidate.Aria2Path = Aria2Box.Text.Trim();
        candidate.JavaScriptRuntimePath = DenoBox.Text.Trim();
        candidate.DebugMode = DebugModeBox.IsChecked == true;

        return candidate;
    }

    private static int ParseNumber(
        TextBox textBox,
        string displayName,
        int minimum,
        int maximum)
    {
        string rawValue = textBox.Text.Trim();

        if (!int.TryParse(
                rawValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int value))
        {
            throw new NumericSettingInputException(
                textBox,
                $"{displayName}必须是整数。");
        }

        if (value < minimum || value > maximum)
        {
            throw new NumericSettingInputException(
                textBox,
                $"{displayName}必须在 {minimum} 到 {maximum} 之间。");
        }

        return value;
    }

    private void NumericTextBox_PreviewTextInput(
        object sender,
        TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(character => character is < '0' or > '9');
    }

    private void NumericTextBox_Pasting(
        object sender,
        DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox textBox
            || !e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            e.CancelCommand();
            return;
        }

        string pastedText = e.DataObject.GetData(DataFormats.UnicodeText) as string
            ?? string.Empty;

        if (pastedText.Length == 0
            || pastedText.Any(character => character is < '0' or > '9')
            || !CanApplyTextReplacement(textBox, pastedText))
        {
            e.CancelCommand();
        }
    }

    private void NumericTextBox_PreviewKeyDown(
        object sender,
        KeyEventArgs e)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        int delta = e.Key switch
        {
            Key.Up => 1,
            Key.Down => -1,
            _ => 0
        };

        if (delta == 0)
        {
            return;
        }

        AdjustNumericValue(textBox, delta);
        e.Handled = true;
    }

    private void NumericTextBox_PreviewMouseWheel(
        object sender,
        MouseWheelEventArgs e)
    {
        if (sender is not TextBox textBox || !textBox.IsKeyboardFocusWithin)
        {
            return;
        }

        AdjustNumericValue(textBox, e.Delta > 0 ? 1 : -1);
        e.Handled = true;
    }

    private void NumericTextBox_GotKeyboardFocus(
        object sender,
        KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            textBox.SelectAll();
        }
    }

    private void NumericTextBox_LostKeyboardFocus(
        object sender,
        KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        NumericSettingDefinition definition = GetNumericSettingDefinition(textBox);

        if (!int.TryParse(
                textBox.Text.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int value))
        {
            value = definition.Fallback;
        }

        value = Math.Clamp(
            value,
            definition.Minimum,
            definition.Maximum);

        textBox.Text = value.ToString(CultureInfo.InvariantCulture);
    }

    private void AdjustNumericValue_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button
            || button.CommandParameter is not TextBox textBox
            || !int.TryParse(
                button.Tag?.ToString(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int delta))
        {
            return;
        }

        AdjustNumericValue(textBox, delta);
    }

    private void AdjustNumericValue(
        TextBox textBox,
        int delta)
    {
        NumericSettingDefinition definition = GetNumericSettingDefinition(textBox);

        if (!int.TryParse(
                textBox.Text.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int currentValue))
        {
            currentValue = definition.Fallback;
        }

        int adjustedValue = Math.Clamp(
            currentValue + delta,
            definition.Minimum,
            definition.Maximum);

        textBox.Text = adjustedValue.ToString(CultureInfo.InvariantCulture);
        textBox.Focus();
        textBox.SelectAll();
    }

    private NumericSettingDefinition GetNumericSettingDefinition(
        TextBox textBox)
    {
        if (ReferenceEquals(textBox, ConcurrencyBox))
        {
            return new NumericSettingDefinition(
                Minimum: 1,
                Maximum: 16,
                Fallback: Math.Clamp(_settings.MaxConcurrentDownloads, 1, 16));
        }

        if (ReferenceEquals(textBox, FragmentThreadBox))
        {
            return new NumericSettingDefinition(
                Minimum: 1,
                Maximum: 32,
                Fallback: Math.Clamp(_settings.FragmentThreads, 1, 32));
        }

        if (ReferenceEquals(textBox, Aria2ConnectionBox))
        {
            return new NumericSettingDefinition(
                Minimum: 1,
                Maximum: 16,
                Fallback: Math.Clamp(_settings.Aria2Connections, 1, 16));
        }

        throw new InvalidOperationException(
            "未知的数值设置控件。");
    }

    private static bool CanApplyTextReplacement(
        TextBox textBox,
        string insertedText)
    {
        string currentText = textBox.Text ?? string.Empty;
        int selectionStart = Math.Clamp(
            textBox.SelectionStart,
            0,
            currentText.Length);
        int selectionLength = Math.Clamp(
            textBox.SelectionLength,
            0,
            currentText.Length - selectionStart);

        string resultingText = currentText
            .Remove(selectionStart, selectionLength)
            .Insert(selectionStart, insertedText);

        return resultingText.Length <= textBox.MaxLength;
    }

    private void BrowseDownloadPath_Click(
        object sender,
        RoutedEventArgs e)
    {
        OpenFolderDialog dialog = new()
        {
            Title = "选择默认下载目录",
            InitialDirectory = Directory.Exists(DownloadPathBox.Text)
                ? DownloadPathBox.Text
                : null
        };

        if (dialog.ShowDialog(this) == true)
        {
            DownloadPathBox.Text = dialog.FolderName;
        }
    }

    private void BrowseCookie_Click(
        object sender,
        RoutedEventArgs e) =>
        BrowseExecutableOrFile(
            CookieBox,
            "Cookie 文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*");

    private void BrowseYtDlp_Click(
        object sender,
        RoutedEventArgs e) =>
        BrowseExecutableOrFile(YtDlpBox);

    private void BrowseFFmpeg_Click(
        object sender,
        RoutedEventArgs e) =>
        BrowseExecutableOrFile(FFmpegBox);

    private void BrowseFFprobe_Click(
        object sender,
        RoutedEventArgs e) =>
        BrowseExecutableOrFile(FFprobeBox);

    private void BrowseAria2_Click(
        object sender,
        RoutedEventArgs e) =>
        BrowseExecutableOrFile(Aria2Box);

    private void BrowseDeno_Click(
        object sender,
        RoutedEventArgs e) =>
        BrowseExecutableOrFile(DenoBox);

    private void BrowseExecutableOrFile(
        TextBox target,
        string filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*")
    {
        OpenFileDialog dialog = new()
        {
            Filter = filter,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            target.Text = dialog.FileName;
        }
    }

    private async void AutoDetect_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (App.Services is null)
        {
            return;
        }

        App.Services.DependencyResolver.Invalidate();

        YtDlpBox.Text = await ResolvePathAsync("yt-dlp");
        FFmpegBox.Text = await ResolvePathAsync("ffmpeg");
        FFprobeBox.Text = await ResolvePathAsync("ffprobe");
        Aria2Box.Text = await ResolvePathAsync("aria2");
        DenoBox.Text = await ResolvePathAsync("deno");
    }

    private async Task<string> ResolvePathAsync(
        string id)
    {
        DependencyResolutionResult result =
            await App.Services!.DependencyResolver.ResolveAsync(id);

        return result.ExecutablePath ?? string.Empty;
    }

    private void UseManaged_Click(
        object sender,
        RoutedEventArgs e)
    {
        YtDlpBox.Clear();
        FFmpegBox.Clear();
        FFprobeBox.Clear();
        Aria2Box.Clear();
        DenoBox.Clear();
    }

    private async void Import_Click(
        object sender,
        RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Filter = "JSON 设置文件 (*.json)|*.json",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            SettingsValidationResult result =
                await _settingsService.ImportAsync(dialog.FileName);

            if (!result.IsValid)
            {
                MessageBox.Show(
                    result.ToDisplayMessage(),
                    "导入失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            _settings = _settingsService.Current;
            LoadSettings();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                exception.Message,
                "导入失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async void Export_Click(
        object sender,
        RoutedEventArgs e)
    {
        SaveFileDialog dialog = new()
        {
            Filter = "JSON 设置文件 (*.json)|*.json",
            FileName = "IDM_UltraV3Pro-settings.json"
        };

        if (dialog.ShowDialog(this) == true)
        {
            await _settingsService.ExportAsync(dialog.FileName);
        }
    }

    private async void Reset_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (MessageBox.Show(
                "恢复安全默认设置？",
                "恢复默认",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question)
            != MessageBoxResult.Yes)
        {
            return;
        }

        _settings = await _settingsService.ResetAsync();
        LoadSettings();
    }

    private readonly record struct NumericSettingDefinition(
        int Minimum,
        int Maximum,
        int Fallback);

    private sealed class NumericSettingInputException : Exception
    {
        public NumericSettingInputException(
            TextBox target,
            string message)
            : base(message)
        {
            Target = target;
        }

        public TextBox Target { get; }
    }
}
