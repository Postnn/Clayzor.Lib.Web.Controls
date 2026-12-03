using Microsoft.Extensions.Logging;

namespace Clayzor.Lib.Web.Controls.Themes;

/// <summary>Постоянное хранилище пользовательского выбора плотности.</summary>
public interface IClayDensityPreferenceStore
{
    /// <summary>Загружает сериализованную плотность.</summary>
    Task<string?> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Сохраняет сериализованную плотность.</summary>
    Task SaveAsync(string value, CancellationToken cancellationToken);
}

/// <summary>Применяет выбор плотности сразу и упорядочивает сохранение внутри одного circuit.</summary>
public sealed class ClayDensityState(
    ILogger<ClayDensityState> logger,
    IClayDensityPreferenceStore? store = null,
    ClayDensityPreference defaultDensity = ClayDensityPreference.Comfortable) : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _saveGate = new(1);
    private Task? _initialization;
    private ClayDensityPreference? _saved;
    private long _revision;
    private bool _disposed;

    /// <summary>Текущая плотность в этом circuit.</summary>
    public ClayDensityPreference Preference { get; private set; } = defaultDensity;

    /// <summary>Признак ошибки загрузки сохранённой плотности.</summary>
    public bool LoadFailed { get; private set; }

    /// <summary>Признак ошибки сохранения выбранной плотности.</summary>
    public bool SaveFailed { get; private set; }

    /// <summary>Событие изменения плотности или состояния её загрузки и сохранения.</summary>
    public event Action? Changed;

    /// <summary>Однократно загружает сохранённую плотность для текущего circuit.</summary>
    public Task InitializeAsync() => _initialization ??= LoadAsync();

    /// <summary>Восстанавливает плотность из prerender без повторного чтения хранилища.</summary>
    /// <param name="value">Сериализованная плотность, сохранённая PersistentComponentState.</param>
    public void RestorePersisted(string? value)
    {
        if (_disposed || _revision != 0)
            return;
        Preference = value is null ? defaultDensity : ClayDensityCatalog.Parse(value);
        _saved = Preference;
        LoadFailed = false;
        _initialization = Task.CompletedTask;
        Changed?.Invoke();
    }

    /// <summary>Применяет выбранную плотность и сохраняет её без отката более позднего выбора.</summary>
    public async Task SelectAsync(ClayDensityPreference preference)
    {
        if (_disposed || preference == Preference && !SaveFailed && !LoadFailed &&
            (store is null || _revision != 0 || _initialization?.IsCompleted == true))
            return;

        Preference = preference;
        SaveFailed = false;
        var revision = ++_revision;
        Changed?.Invoke();

        if (store is null)
            return;

        var cancellationToken = _lifetime.Token;
        try
        {
            await _saveGate.WaitAsync(cancellationToken);
            try
            {
                if (revision != _revision || preference == _saved)
                    return;

                try
                {
                    await store.SaveAsync(preference.Serialize(), cancellationToken);
                    _saved = preference;
                    LoadFailed = false;
                    Changed?.Invoke();
                }
                catch
                {
                    _saved = null;
                    throw;
                }
            }
            finally
            {
                _saveGate.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not save the Clayzor density preference.");
            if (revision == _revision && !_disposed)
            {
                SaveFailed = true;
                Changed?.Invoke();
            }
        }
    }

    private async Task LoadAsync()
    {
        if (store is null || _disposed || _revision != 0)
            return;

        var cancellationToken = _lifetime.Token;
        try
        {
            var stored = await store.LoadAsync(cancellationToken);
            if (_revision != 0 || _disposed)
                return;

            Preference = stored is null ? defaultDensity : ClayDensityCatalog.Parse(stored);
            if (stored == Preference.Serialize())
                _saved = Preference;
            Changed?.Invoke();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not load the Clayzor density preference.");
            if (_revision == 0 && !_disposed)
            {
                LoadFailed = true;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Отменяет незавершённые операции и освобождает ресурсы состояния.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
