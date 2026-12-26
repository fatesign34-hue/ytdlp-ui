using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.ViewModels;

/// <summary>One dialog, one unqueued task. Only Apply writes the user's selections.</summary>
internal sealed class MediaSelectionViewModel : ObservableObject
{
    private readonly DownloadTask _task;
    private readonly IDownloadQueueService _queue;
    private readonly TrackRow[] _video;
    private readonly TrackRow[] _audio;
    private readonly TrackRow[] _audioSources;
    private IReadOnlyList<TrackRow> _tracks = [];
    private TrackRow? _recommendation;
    private bool _manualTrack;
    private bool _manualCompanion;
    private bool _resettingFilters;
    private string? _requestedStem;
    private int _nameRevision;
    private TrackRow? _selected;
    private TrackRow? _companion;
    private bool _audioOnly;
    private string _videoContainer;
    private string _audioFormat;
    private string _saveFolder;
    private string _stem = string.Empty;
    private string _error = string.Empty;
    private bool _checking;

    public MediaSelectionViewModel(MediaInfo info, DownloadTask task, IDownloadQueueService queue)
    {
        Info = info;
        _task = task;
        _queue = queue;
        _saveFolder = task.SaveFolder;
        _videoContainer = task.PreferredContainer;
        _audioFormat = task.PreferredAudioFormat;
        SaveThumbnail = task.DownloadThumbnail;
        var preferred = task.SubtitleLanguages.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(language => info.Subtitles.FirstOrDefault(track => !track.Automatic
                && string.Equals(track.Language, language, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(track => track != null);
        SelectedSubtitle = preferred ?? info.Subtitles.FirstOrDefault();
        SaveSubtitle = preferred != null && task.DownloadSubtitles;

        TrackRow[] tracks = info.Formats.Where(f => f.IsSelectable)
            .DistinctBy(f => f.FormatId).Select(f => new TrackRow(f)).ToArray();
        _video = tracks.Where(t => t.Format.HasVideo)
            .OrderByDescending(t => t.Format.Height).ThenByDescending(t => t.Format.FramesPerSecond)
            .ThenByDescending(t => t.Format.TotalBitrate).ToArray();
        _audio = tracks.Where(t => t.Format.HasAudio && !t.Format.HasVideo)
            .OrderByDescending(t => t.Format.TotalBitrate).ToArray();
        _audioSources = [.. _audio, .. _video.Where(t => t.Format.HasAudio)];
        if (_audioSources.Length == 0)
        {
            // A progressive file can contain audio even if the extractor couldn't inspect its codecs.
            _audioSources = _video.Where(t => t.Format.AudioUnknown).ToArray();
        }

        _audioOnly = task.DownloadMode == DownloadMode.AudioOnly || (_video.Length == 0 && _audio.Length > 0);
        OriginalStem = OutputStemReservation.SanitizeStem(Title);
        NameInput = OriginalStem;
        Filters =
        [
            new("Resolution", _video, t => t.Resolution, FilterChanged),
            new("FPS", _video, t => t.Fps == "—" ? "—" : t.Fps + " FPS", FilterChanged),
            new("Range", _video, t => t.Format.DynamicRange ?? "—", FilterChanged),
            new("VideoCodec", _video, t => t.Video, FilterChanged),
            new("Audio", _video, t => UiText.Get(t.Format.AudioUnknown ? "Unknown" :
                t.Format.HasAudio ? "WithAudio" : "VideoOnly"), FilterChanged)
        ];
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        UseRecommendationCommand = new RelayCommand(UseRecommendation);
        _companion = PreferredAudio();
        RefreshTracks(false);
    }

    public MediaInfo Info { get; }
    public string Title => _task.Title;
    public string Summary => string.Join("    ·    ",
        Info.Uploader ?? UiText.Get("UnknownAuthor"),
        Info.Duration is { } d ? $"{(int)d.TotalHours:00}:{d.Minutes:00}:{d.Seconds:00}" : UiText.Get("NoDuration"),
        _video.Length > 0 ? UiText.Format("Videos", _video.Length) : UiText.Get("NoVideo"),
        UiText.Format("AudioTracks", _audio.Length));

    public bool HasVideo => _video.Length > 0;
    public bool HasAudio => _audioSources.Length > 0;
    public bool ShowAudioSwitch => HasAudio || _task.DownloadMode == DownloadMode.AudioOnly;
    public bool HasSubtitles => Info.Subtitles.Count > 0;
    public bool SaveThumbnail { get; set; }
    public bool SaveSubtitle { get; set; }
    public SubtitleTrack? SelectedSubtitle { get; set; }
    public string OriginalStem { get; }
    public string NameInput { get; private set; }
    public IReadOnlyList<StreamFilter> Filters { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand UseRecommendationCommand { get; }
    public bool ShowFilters => !AudioOnly && HasVideo;
    public bool NoMatches => ShowFilters && Tracks.Count == 0;
    public IReadOnlyList<TrackRow> Tracks => _tracks;
    public IReadOnlyList<TrackRow> AudioTracks => _audio;
    public IReadOnlyList<string> Containers => AudioOnly ? MediaOptions.AudioFormats : MediaOptions.VideoContainers;
    public string SaveFolder => _saveFolder;
    public string Error { get => _error; private set => SetProperty(ref _error, value); }
    public bool Checking { get => _checking; private set => SetProperty(ref _checking, value); }

    public bool AudioOnly
    {
        get => _audioOnly;
        set
        {
            if (!SetProperty(ref _audioOnly, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ShowFilters));
            OnPropertyChanged(nameof(Containers));
            OnPropertyChanged(nameof(Container));
            RefreshTracks(false);
        }
    }

    public TrackRow? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                _manualTrack = value != null;
                RefreshSelection();
            }
        }
    }

    public TrackRow? Companion
    {
        get => _companion;
        set
        {
            if (SetProperty(ref _companion, value))
            {
                _manualCompanion = value != null;
                RefreshSelection();
            }
        }
    }

    public string Container
    {
        get => AudioOnly ? _audioFormat : _videoContainer;
        set
        {
            if (!Containers.Contains(value) || value == Container)
            {
                return;
            }

            if (AudioOnly)
            {
                _audioFormat = value;
            }
            else
            {
                _videoContainer = value;
                if (!_manualCompanion)
                {
                    Companion = PreferredAudio();
                    _manualCompanion = false;
                }
            }

            OnPropertyChanged();
            RefreshRecommendation();
            if (!_manualTrack)
            {
                Selected = _recommendation;
                _manualTrack = false;
            }
        }
    }

    public bool NeedsAudio => !AudioOnly && Selected?.Format.VideoOnly == true && _audio.Length > 0;
    public string FileName => _stem.Length == 0 ? "—" : _stem + (Container == "best" ? UiText.Get("Original") : "." + Container);
    public bool CanConfirm => !Checking && Error.Length == 0 && _stem.Length > 0
        && Selected is not null && Tracks.Contains(Selected)
        && (!NeedsAudio || Companion is not null && _audio.Contains(Companion));

    public string Guidance
    {
        get
        {
            if (AudioOnly && !HasAudio && HasVideo)
            {
                return UiText.Get("NoAudioAvailable");
            }

            if (Selected is null)
            {
                return Tracks.Count > 0 ? UiText.Get("PickTrack") : UiText.Get("NoTracks");
            }

            if (AudioOnly)
            {
                if (Selected.Format.AudioUnknown)
                {
                    return $"{UiText.Get("Audio")}: {UiText.Get("Unknown")} · {UiText.Get("Extracting")}";
                }

                return (Selected.Format.HasVideo ? UiText.Get("Extracting") : UiText.Get("JustAudio"))
                    + " " + (Container == "best" ? UiText.Get("KeepCodec") : UiText.Get("AudioSize"));
            }

            if (Selected.Format.VideoOnly && !NeedsAudio)
            {
                return UiText.Get("Silent");
            }

            if (Container == "webm" && !StreamRecommendation.FitsWebm(Selected, NeedsAudio ? Companion : Selected))
            {
                return UiText.Get("WebmWarning");
            }

            if (Selected.Format.AudioUnknown)
            {
                return $"{UiText.Get("Audio")}: {UiText.Get("Unknown")}";
            }

            return NeedsAudio ? UiText.Get("Merge") : UiText.Get("Merged");
        }
    }

    public string TransferSize
    {
        get
        {
            if (Selected?.Format.FileSize is not long size)
            {
                return UiText.Get("Unknown");
            }

            if (!NeedsAudio)
            {
                return Selected.Size;
            }

            return Companion?.Format.FileSize is long other && size <= long.MaxValue - other
                ? TrackRow.Bytes(size + other, Selected.Format.IsEstimated || Companion.Format.IsEstimated)
                : UiText.Get("Unknown");
        }
    }

    public Task CheckFolderAsync(string folder, CancellationToken cancellationToken) =>
        CheckNameAsync(folder, NameInput, cancellationToken);

    public async Task CheckNameAsync(string folder, string input, CancellationToken cancellationToken, bool debounce = false)
    {
        int revision = ++_nameRevision;
        Checking = true;
        NameInput = input;
        _saveFolder = folder;
        _stem = string.Empty;
        Error = string.Empty;
        OnPropertyChanged(nameof(SaveFolder));
        RefreshSelection();
        try
        {
            if (debounce)
            {
                await Task.Delay(200, cancellationToken);
            }

            string name = input.Trim();
            if (name != OriginalStem)
            {
                string ext = Path.GetExtension(name).TrimStart('.');
                if (MediaOptions.VideoContainers.Contains(ext, StringComparer.OrdinalIgnoreCase)
                    || MediaOptions.AudioFormats.Skip(1).Contains(ext, StringComparer.OrdinalIgnoreCase))
                {
                    name = Path.GetFileNameWithoutExtension(name);
                }
            }

            if (string.IsNullOrWhiteSpace(name.Trim('.', ' ')) || input.IndexOfAny(['/', '\\']) >= 0)
            {
                if (revision == _nameRevision)
                {
                    Error = UiText.Get("InvalidName");
                }

                return;
            }

            string safe = OutputStemReservation.SanitizeStem(name);
            string candidate = await _queue.PreviewOutputStemAsync(folder, safe, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (revision == _nameRevision)
            {
                _requestedStem = input == OriginalStem ? null : safe;
                _stem = candidate;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (revision == _nameRevision)
            {
                Error = UiText.Get("FolderFail");
            }
        }
        finally
        {
            if (revision == _nameRevision)
            {
                Checking = false;
                RefreshSelection();
            }
        }
    }

    public void Apply()
    {
        if (!CanConfirm || _task.Status != DownloadStatus.Created)
        {
            throw new InvalidOperationException(UiText.Get("CheckSelection"));
        }

        _task.SelectedFormat = Selected!.Format.FormatId + (NeedsAudio ? "+" + Companion!.Format.FormatId : "");
        _task.DownloadMode = AudioOnly ? DownloadMode.AudioOnly : DownloadMode.Video;
        _task.PreferredContainer = _videoContainer;
        _task.PreferredAudioFormat = _audioFormat;
        _task.SaveFolder = SaveFolder;
        _task.RequestedOutputStem = _requestedStem;
        _task.UsePreviewOptions = true;
        _task.DownloadThumbnail = SaveThumbnail;
        _task.DownloadSubtitles = SaveSubtitle && SelectedSubtitle != null && Info.Subtitles.Contains(SelectedSubtitle);
        _task.AutomaticSubtitles = _task.DownloadSubtitles && SelectedSubtitle!.Automatic;
        _task.SubtitleLanguages = _task.DownloadSubtitles ? SelectedSubtitle!.Language : string.Empty;
    }

    private void RefreshSelection()
    {
        OnPropertyChanged(nameof(NeedsAudio));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(Guidance));
        OnPropertyChanged(nameof(TransferSize));
    }

    private TrackRow? PreferredAudio() => StreamRecommendation.Audio(_audio, _videoContainer);

    public bool HasRecommendation => _recommendation != null;
    public string Recommendation
    {
        get
        {
            if (_recommendation is not { } row)
            {
                return Tracks.Count == 0 ? UiText.Get(NoMatches ? "NoMatchFormats" : "NoTracks") : UiText.Get("ManualPick");
            }

            TrackRow? audio = row.Format.VideoOnly ? PreferredAudio() : row;
            string ids = row.Format.FormatId + (row.Format.VideoOnly && audio != null ? "+" + audio.Format.FormatId : "");
            string video = AudioOnly ? "" : $"{row.Resolution} · {row.Video} · ";
            return $"{video}{audio?.Audio ?? UiText.Get("Silent")}   /   {ids}";
        }
    }

    private void FilterChanged()
    {
        if (!_resettingFilters)
        {
            RefreshTracks(true);
        }
    }

    private void ClearFilters()
    {
        _resettingFilters = true;
        foreach (var filter in Filters)
        {
            filter.Reset();
        }

        _resettingFilters = false;
        RefreshTracks(true);
    }

    private void RefreshTracks(bool preserve)
    {
        var previous = Selected;
        bool manual = _manualTrack;
        _tracks = AudioOnly ? _audioSources : _video.Where(t => Filters.All(f => f.Matches(t))).ToArray();
        OnPropertyChanged(nameof(Tracks));
        OnPropertyChanged(nameof(NoMatches));
        RefreshRecommendation();
        if (preserve && previous != null && Tracks.Contains(previous))
        {
            Selected = previous;
            _manualTrack = manual;
        }
        else
        {
            UseRecommendation();
        }
    }

    private void RefreshRecommendation()
    {
        _recommendation = AudioOnly
            ? StreamRecommendation.Audio(Tracks, Container)
            : StreamRecommendation.Video(Tracks, PreferredAudio(), Container, _task);
        OnPropertyChanged(nameof(HasRecommendation));
        OnPropertyChanged(nameof(Recommendation));
        RefreshSelection();
    }

    private void UseRecommendation()
    {
        Selected = _recommendation;
        Companion = PreferredAudio();
        _manualTrack = _manualCompanion = false;
        RefreshSelection();
    }
}

internal sealed record TrackRow(MediaFormatInfo Format)
{
    public string Resolution => Format.HasVideo ? Format.Height is > 0 ? $"{Format.Height}p" : UiText.Get("Video") : UiText.Get("Audio");
    public string Fps => Format.FramesPerSecond is > 0 ? $"{Format.FramesPerSecond:0.##}" : "—";
    public string Video => Format.HasVideo ? StreamRecommendation.Codec(Format.VideoCodec) : "—";
    public string AudioName => StreamRecommendation.Codec(Format.AudioCodec);
    public string Audio => Format.HasAudio ? string.Join(" ", AudioName, Format.Language).Trim()
        : UiText.Get(Format.AudioUnknown ? "Unknown" : "None");
    public string Bitrate => Format.TotalBitrate is > 0 ? $"{Format.TotalBitrate:0.#} kb/s" : "—";
    public string Size => Format.FileSize is long size ? Bytes(size, Format.IsEstimated) : UiText.Get("Unknown");
    public string Label => $"{Audio}   ·   {Bitrate}   ·   {Size}   /   {Format.FormatId}";

    internal static string Bytes(long bytes, bool estimated)
    {
        string prefix = estimated ? UiText.Get("Approx") : "";
        return prefix + (bytes >= 1L << 30 ? $"{bytes / 1073741824d:0.##} GB"
            : bytes >= 1L << 20 ? $"{bytes / 1048576d:0.##} MB"
            : bytes >= 1024 ? $"{bytes / 1024d:0.##} KB" : $"{bytes} B");
    }
}
