namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Объединяет блокирующие операции дочерних контролов одной формы в общий индикатор загрузки.</summary>
public sealed class ClayFormBusyScope : IDisposable
{
    internal static readonly TimeSpan VisibleDelay = TimeSpan.FromMilliseconds(120);
    private readonly object _sync = new();
    private CancellationTokenSource _delayCancellation = new();
    private int _activeCount;
    private bool _disposed;

    /// <summary>Возникает при изменении видимости или подписи общего индикатора.</summary>
    public event Action? Changed;

    /// <summary>Признак видимости индикатора после задержки подавления коротких операций.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>Число активных блокирующих операций формы.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>Подпись последней начатой активной операции.</summary>
    public string? Label { get; private set; }

    /// <summary>Регистрирует блокирующую операцию и возвращает аренду, завершаемую через <see cref="IDisposable.Dispose"/>.</summary>
    public IDisposable BeginOperation(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        var notify = false;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _activeCount++;
            Label = label;
            if (_activeCount == 1)
            {
                _delayCancellation.Dispose();
                _delayCancellation = new CancellationTokenSource();
                _ = ShowAfterDelayAsync(_delayCancellation.Token);
            }
            else if (IsVisible)
            {
                notify = true;
            }
        }

        if (notify)
            Changed?.Invoke();
        return new Lease(this);
    }

    /// <summary>Освобождает таймер отложенного показа индикатора.</summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            _delayCancellation.Cancel();
            _delayCancellation.Dispose();
        }
    }

    private async Task ShowAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(VisibleDelay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed || _activeCount == 0 || IsVisible)
                return;
            IsVisible = true;
        }
        Changed?.Invoke();
    }

    private void EndOperation()
    {
        var notify = false;
        lock (_sync)
        {
            if (_activeCount == 0)
                return;
            _activeCount--;
            if (_activeCount > 0)
                return;

            Label = null;
            _delayCancellation.Cancel();
            if (IsVisible)
            {
                IsVisible = false;
                notify = true;
            }
        }

        if (notify)
            Changed?.Invoke();
    }

    private sealed class Lease(ClayFormBusyScope owner) : IDisposable
    {
        private ClayFormBusyScope? _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.EndOperation();
    }
}
