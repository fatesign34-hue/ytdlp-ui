using System.Threading.Channels;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Services.History;
using IDM_UltraV3Pro.Services.Statistics;

namespace IDM_UltraV3Pro.Services;

public sealed class DownloadActivityRecorder : IAsyncDisposable
{
    private readonly IDownloadQueueService _queue;
    private readonly IHistoryService _history;
    private readonly IStatisticsService _statistics;
    private readonly ILoggingService _logging;
    private readonly Channel<DownloadTaskTerminalEventArgs> _channel =
        Channel.CreateUnbounded<DownloadTaskTerminalEventArgs>(new UnboundedChannelOptions
        {
            AllowSynchronousContinuations = false,
            SingleReader = true,
            SingleWriter = false
        });
    private readonly Task _writer;

    public DownloadActivityRecorder(
        IDownloadQueueService queue,
        IHistoryService history,
        IStatisticsService statistics,
        ILoggingService logging)
    {
        _queue = queue;
        _history = history;
        _statistics = statistics;
        _logging = logging;
        _queue.TaskTerminal += OnTaskTerminal;
        _writer = Task.Run(WriterAsync);
    }

    public async ValueTask DisposeAsync()
    {
        _queue.TaskTerminal -= OnTaskTerminal;
        _channel.Writer.TryComplete();
        await _writer.ConfigureAwait(false);
    }

    private void OnTaskTerminal(object? sender, DownloadTaskTerminalEventArgs e)
    {
        if (!_channel.Writer.TryWrite(e))
        {
            _logging.Warning("ActivityRecorder", $"Unable to queue terminal record for task {e.Task.Id}.");
        }
    }

    private async Task WriterAsync()
    {
        await foreach (DownloadTaskTerminalEventArgs item in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await _history.RecordAsync(item.Task, item.Result).ConfigureAwait(false);
                await _statistics.RecordAsync(item.Task, item.Result).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logging.Error("ActivityRecorder", $"Unable to persist terminal task {item.Task.Id}.", exception);
            }
        }
    }
}
