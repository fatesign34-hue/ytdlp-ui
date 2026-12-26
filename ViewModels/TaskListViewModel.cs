using System.Collections.ObjectModel;
using System.Windows.Data;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.ViewModels;

public sealed class TaskFilter(string key, Func<DownloadTask, bool> matches) : ObservableObject
{
    private int _count;
    public string Key { get; } = key;
    public string Label => Infrastructure.UiText.Get(Key);
    public int Count { get => _count; internal set => SetProperty(ref _count, value); }
    internal bool Matches(DownloadTask task) => matches(task);
}

/// <summary>Filter the local view without removing, reordering or stopping queued tasks.</summary>
public sealed class TaskListViewModel : ObservableObject
{
    private readonly ReadOnlyObservableCollection<DownloadTask> _tasks;
    private string _search = "";
    private TaskFilter _filter;

    public TaskListViewModel(ReadOnlyObservableCollection<DownloadTask> tasks)
    {
        _tasks = tasks;
        _filter = Filters[0];
        VisibleTasks = new ListCollectionView(tasks) { Filter = Matches };
        RefreshCounts();
        ClearFiltersCommand = new RelayCommand(() =>
        {
            Search = "";
            Filter = Filters[0];
        });
    }

    public IReadOnlyList<TaskFilter> Filters { get; } =
    [
        new("All", _ => true),
        new("Active", t => t.IsRunning),
        new("Waiting", t => t.Status is DownloadStatus.Created or DownloadStatus.Queued or DownloadStatus.WaitingForDependency),
        new("Paused", t => t.Status == DownloadStatus.Paused),
        new("Completed", t => t.IsCompleted),
        new("Failed", t => t.IsFailed),
        new("Cancelled", t => t.IsCancelled)
    ];

    public ListCollectionView VisibleTasks { get; }
    public RelayCommand ClearFiltersCommand { get; }

    public TaskFilter Filter
    {
        get => _filter;
        set
        {
            if (value != null && SetProperty(ref _filter, value))
            {
                VisibleTasks.Refresh();
            }
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value ?? ""))
            {
                VisibleTasks.Refresh();
            }
        }
    }

    private bool Matches(object item)
    {
        string text = Search.Trim();
        return item is DownloadTask task && Filter.Matches(task)
            && (text.Length == 0 || task.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
                || task.Uploader.Contains(text, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(task.OutputFilePath).Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    internal void RefreshCounts()
    {
        foreach (TaskFilter filter in Filters)
        {
            filter.Count = _tasks.Count(filter.Matches);
        }
    }

    internal void TaskChanged(string? property)
    {
        bool statusChanged = property == nameof(DownloadTask.Status);
        if (statusChanged)
        {
            RefreshCounts();
        }

        if (statusChanged && Filter != Filters[0] || !string.IsNullOrWhiteSpace(Search)
            && property is nameof(DownloadTask.Title) or nameof(DownloadTask.Uploader) or nameof(DownloadTask.OutputFilePath))
        {
            VisibleTasks.Refresh();
        }
    }
}
