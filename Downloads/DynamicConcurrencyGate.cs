namespace IDM_UltraV3Pro.Downloads;

internal sealed class DynamicConcurrencyGate
{
    private readonly object _sync = new();
    private TaskCompletionSource<bool> _changed = CreateSignal();
    private int _active;
    private int _limit;
    private bool _paused;

    public DynamicConcurrencyGate(int initialLimit)
    {
        _limit = Math.Clamp(initialLimit, 1, 16);
    }

    public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task waitTask;
            lock (_sync)
            {
                if (!_paused && _active < _limit)
                {
                    _active++;
                    return new Releaser(this);
                }

                waitTask = _changed.Task;
            }

            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public void SetLimit(int limit)
    {
        lock (_sync)
        {
            _limit = Math.Clamp(limit, 1, 16);
            PulseLocked();
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_sync)
        {
            _paused = paused;
            PulseLocked();
        }
    }

    private void Release()
    {
        lock (_sync)
        {
            if (_active > 0)
            {
                _active--;
            }

            PulseLocked();
        }
    }

    private void PulseLocked()
    {
        TaskCompletionSource<bool> previous = _changed;
        _changed = CreateSignal();
        previous.TrySetResult(true);
    }

    private static TaskCompletionSource<bool> CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Releaser : IDisposable
    {
        private DynamicConcurrencyGate? _owner;

        public Releaser(DynamicConcurrencyGate owner)
        {
            _owner = owner;
        }

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
    }
}
