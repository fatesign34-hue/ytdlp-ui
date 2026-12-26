using System.Windows;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Views;

public partial class TaskLogWindow : Window
{
    private readonly DownloadTask _task;

    public TaskLogWindow(DownloadTask task)
    {
        InitializeComponent();
        _task = task;
        DataContext = task;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_task.Log))
        {
            Clipboard.SetText(_task.Log);
        }
    }
}
