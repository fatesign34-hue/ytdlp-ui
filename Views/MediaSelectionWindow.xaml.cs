using System.Windows;
using System.Windows.Media.Imaging;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.ViewModels;
using Microsoft.Win32;

namespace IDM_UltraV3Pro.Views;

public partial class MediaSelectionWindow : Window
{
    private readonly MediaSelectionViewModel _model;
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _nameCheck;

    internal MediaSelectionWindow(MediaSelectionViewModel model)
    {
        InitializeComponent();
        SetBinding(TitleProperty, new LocExtension("PickerTitle")
        {
            StringFormat = $"{{0}}  ·  {ApplicationVersion.Name}"
        });
        DataContext = _model = model;
        NameBox.Text = model.NameInput;
        NameBox.TextChanged += NameChanged;
        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _closing.Cancel();
            _closing.Dispose();
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        CancellationToken token = _closing.Token;
        Task<BitmapSource?> cover = PreviewCover.LoadAsync(_model.Info.ThumbnailUrl, token);
        await CheckFolderAsync(_model.SaveFolder);
        BitmapSource? source = await cover;
        if (!token.IsCancellationRequested && source != null)
        {
            Cover.Source = source;
            Placeholder.Visibility = Visibility.Collapsed;
        }
    }

    private async void NameChanged(object sender, RoutedEventArgs args) =>
        await CheckFolderAsync(_model.SaveFolder, true);

    private void ResetName(object sender, RoutedEventArgs args) => NameBox.Text = _model.OriginalStem;

    private async Task CheckFolderAsync(string folder, bool debounce = false)
    {
        _nameCheck?.Cancel();
        using var check = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _nameCheck = check;
        try
        {
            await _model.CheckNameAsync(folder, NameBox.Text, check.Token, debounce);
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested)
        {
            // Superseded by another edit or the dialog was closed.
        }
        finally
        {
            if (ReferenceEquals(_nameCheck, check))
            {
                _nameCheck = null;
            }
        }
    }

    private async void BrowseFolder(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFolderDialog { Title = UiText.Get("ChooseFolder"), InitialDirectory = _model.SaveFolder };
        if (picker.ShowDialog(this) == true)
        {
            await CheckFolderAsync(picker.FolderName);
        }
    }

    private void Confirm(object sender, RoutedEventArgs args)
    {
        if (_model.CanConfirm)
        {
            _model.Apply();
            DialogResult = true;
        }
    }
}
