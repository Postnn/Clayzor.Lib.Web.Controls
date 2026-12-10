using Clayzor.Lib.Web.Controls.Themes;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Clayzor.Lib.Web.Controls.Components.Grid;

public partial class ClayGrid<TEntity> where TEntity : class
{
    /// <summary>Флаг выполнения операции экспорта/печати (показывает оверлей).</summary>
    private bool _isExporting;

    [Inject] private IServiceProvider ExportServices { get; set; } = null!;

    private ClayThemePreference ExcelTheme =>
        (ExportServices.GetService(typeof(ClayThemeState)) as ClayThemeState)?.Preference ?? ClayThemePreference.ClassicLight;

    /// <summary>Подпись текущей долгой операции. null — операция не идёт.</summary>
    private string? _busyLabel;

    /// <summary>Состояние раскрытия подгрупп меню групповых операций: label → isOpen.</summary>
    private Dictionary<string, bool> _openSubGroups = [];

    /// <summary>
    /// Выполняет долгую операцию (печать/экспорт) с видимой блокирующей индикацией.
    /// StateHasChanged ставит рендер в очередь, но батч уедет клиенту только когда метод
    /// уступит поток — поэтому Task.Yield() перед работой обязателен: генерация книги
    /// синхронна и до первого await может пройти секунды.
    /// </summary>
    /// <param name="label">Подпись под индикатором, напр. «Выгрузка в Excel…».</param>
    /// <param name="work">Тело операции.</param>
    private async Task RunBusyAsync(string label, Func<Task> work)
    {
        using var formOperation = FormBusyScope?.BeginOperation(label);
        _busyLabel   = label;
        _isExporting = true;
        StateHasChanged();
        await Task.Yield();
        try
        {
            await work();
        }
        finally
        {
            _isExporting = false;
            _busyLabel   = null;
            await InvokeAsync(StateHasChanged);
        }
    }

    private void ToggleSubGroup(string label)
    {
        if (_openSubGroups.TryGetValue(label, out var isOpen))
            _openSubGroups[label] = !isOpen;
        else
            _openSubGroups[label] = true;
    }

    private bool IsSubGroupOpen(string label)
        => _openSubGroups.TryGetValue(label, out var isOpen) && isOpen;

    // ── Разрешение колонок для печати/экспорта ───────────────────────────────────

    /// <summary>
    /// Запрашивает у пользователя состав колонок для печати/экспорта.
    /// Три исхода: «настроить» → диалог колонок (без сортировки), «как на странице» →
    /// текущие видимые колонки, «отмена» → null.
    /// </summary>
    /// <param name="contextLabel">Контекст операции, напр. «печати (все данные)».</param>
    /// <returns>Список колонок или null, если операция отменена.</returns>
    private async Task<IReadOnlyList<ClayColumnMeta>?> ResolveExportColumnsAsync(string contextLabel)
    {
        var definition = _dynamicDef;
        // 1. Спросить пользователя
        var promptParams = new DialogParameters<ClayColumnSettingsPromptDialog>
        {
            { x => x.ContextLabel, contextLabel }
        };
        var promptOptions = new DialogOptionsEx
        {
            MaxWidth = MaxWidth.ExtraSmall,
            FullWidth = true,
            DragMode = MudDialogDragMode.Simple,
        };
        var promptDialog = await DialogService.ShowExAsync<ClayColumnSettingsPromptDialog>(
            "Выбор колонок", promptParams, promptOptions);
        var promptResult = await promptDialog.Result;

        if (promptResult is null || promptResult.Canceled || !ReferenceEquals(definition, _dynamicDef))
            return null;

        // 2. «Как на странице»
        if (promptResult.Data is false)
            return ((IClayGrid)this).GetVisibleColumns();

        // 3. «Настроить» — диалог колонок без сортировки
        var items = BuildColumnSettingsItems();
        // Сбрасываем SortPriority/IsSortDesc — в режиме печати/экспорта сортировка не нужна
        foreach (var item in items)
        {
            item.SortPriority = 0;
            item.IsSortDesc = false;
        }

        var settingsParams = new DialogParameters<ClayColumnSettingsDialog>
        {
            { x => x.Items, items },
            { x => x.ShowSorting, false },
        };
        var settingsOptions = new DialogOptionsEx
        {
            MaxWidth = MaxWidth.ExtraSmall,
            FullWidth = true,
            DragMode = MudDialogDragMode.Simple,
        };
        // Заголовок явно называет контекст
        var title = contextLabel.StartsWith("печати") ? "Колонки для печати" : "Колонки для выгрузки в Excel";
        var settingsDialog = await DialogService.ShowExAsync<ClayColumnSettingsDialog>(
            title, settingsParams, settingsOptions);
        var settingsResult = await settingsDialog.Result;

        if (settingsResult is null || settingsResult.Canceled || !ReferenceEquals(definition, _dynamicDef) ||
            settingsResult.Data is not List<ColumnSettingsItem> updatedItems)
            return null;

        // Построить результат в порядке, заданном пользователем
        var resolved = new List<ClayColumnMeta>();
        foreach (var item in updatedItems.Where(i => i.IsVisible))
        {
            var meta = ((IClayGrid)this).GetColumnMeta(item.SqlName);
            if (meta is not null)
                resolved.Add(meta);
        }

        return resolved;
    }

    // ── Печать ───────────────────────────────────────────────────────────────────

    private bool _printInProgress;

    private Task PrintCurrentPageInternal() => PrintInternalAsync("печати (текущая страница)", columns =>
        _opt.Dynamic
            ? BuildDynamicPrintHtmlForCurrentPage(columns, BuildFilterDescription(), BuildGroupDescription())
            : DataLoader!.BuildPrintHtmlForCurrentPageAsync(
                columns, _opt.Title, BuildFilterDescription(), BuildGroupDescription()));

    private Task PrintAllInternal() => PrintInternalAsync("печати (все данные)", columns =>
        _opt.Dynamic
            ? BuildDynamicPrintHtmlForAll(columns, BuildFilterDescription(), BuildGroupDescription())
            : DataLoader!.BuildPrintHtmlAsync(columns, _opt.Title, BuildFilterDescription(), BuildGroupDescription()));

    private Task PrintSelectedInternal()
    {
        var selectedIds = _selectedIds.ToList();
        if (selectedIds.Count == 0) return Task.CompletedTask;

        return PrintInternalAsync("печати (выбранные записи)", columns =>
            _opt.Dynamic
                ? BuildDynamicPrintHtmlForSelected(columns, selectedIds, BuildFilterDescription(), BuildGroupDescription())
                : DataLoader!.BuildPrintHtmlForSelectedAsync(columns, _opt.Title, selectedIds,
                    BuildFilterDescription(), BuildGroupDescription()));
    }

    private async Task PrintInternalAsync(string contextLabel,
        Func<IReadOnlyList<ClayColumnMeta>, Task<string>> buildHtml)
    {
        if (_printInProgress || (!_opt.Dynamic && DataLoader is null)) return;

        var definition = _dynamicDef;
        var loader = DataLoader;
        bool IsCurrentGrid() => ReferenceEquals(definition, _dynamicDef) && ReferenceEquals(loader, DataLoader);

        _printInProgress = true;
        try
        {
            var columns = await ResolveExportColumnsAsync(contextLabel);
            if (columns is null) return;
            if (columns.Count == 0)
            {
                Snackbar.Add("Не выбраны колонки для печати.", Severity.Warning);
                return;
            }
            if (!IsCurrentGrid())
            {
                Snackbar.Add("Список изменился. Печать отменена.", Severity.Warning);
                return;
            }

            string? html = null;
            await RunBusyAsync("Подготовка печатной формы…", async () => html = await buildHtml(columns));
            if (!IsCurrentGrid())
            {
                Snackbar.Add("Список изменился. Печать отменена.", Severity.Warning);
                return;
            }
            if (html is not null)
                await JS.InvokeVoidAsync("clayGridPrint.printHtml", html);
        }
        catch (OperationCanceledException) { }
        catch (JSDisconnectedException) { }
        catch (Microsoft.Data.SqlClient.SqlException) { } // Already reported by DbManager.
        catch (Exception exception)
        {
            ErrorService.ReportOperationFailure("Не удалось получить информацию для печати!", exception);
        }
        finally
        {
            _printInProgress = false;
        }
    }

    // ── Excel ────────────────────────────────────────────────────────────────────

    private async Task ExcelCurrentPageInternal()
    {
        if (!_opt.Dynamic && DataLoader is null) return;
        var columns = await ResolveExportColumnsAsync("выгрузки в Excel (текущая страница)");
        if (columns is null) return;
        if (columns.Count == 0)
        {
            Snackbar.Add("Не выбраны колонки для выгрузки.", Severity.Warning);
            return;
        }

        await RunBusyAsync("Выгрузка в Excel…", async () =>
        {
            var request = new ExcelExportRequest
            {
                Mode = ExcelExportMode.CurrentPage,
                Title = _opt.Title,
                Theme = ExcelTheme,
                VisibleColumns = columns,
                FilterDescription = BuildFilterDescription(),
                GroupDescription = BuildGroupDescription(),
            };

            if (_opt.Dynamic)
                await DynamicExcelExportAsync(request);
            else
                await DataLoader!.ExcelExportAsync(request);
        });
    }

    private async Task ExcelAllInternal()
    {
        if (!_opt.Dynamic && DataLoader is null) return;
        var columns = await ResolveExportColumnsAsync("выгрузки в Excel (все данные)");
        if (columns is null) return;
        if (columns.Count == 0)
        {
            Snackbar.Add("Не выбраны колонки для выгрузки.", Severity.Warning);
            return;
        }

        await RunBusyAsync("Выгрузка в Excel…", async () =>
        {
            var request = new ExcelExportRequest
            {
                Mode = ExcelExportMode.All,
                Title = _opt.Title,
                Theme = ExcelTheme,
                VisibleColumns = columns,
                FilterDescription = BuildFilterDescription(),
                GroupDescription = BuildGroupDescription(),
            };

            if (_opt.Dynamic)
                await DynamicExcelExportAsync(request);
            else
                await DataLoader!.ExcelExportAsync(request);
        });
    }

    private async Task ExcelSelectedInternal()
    {
        if (!_opt.Dynamic && DataLoader is null) return;
        if (_selectedIds.Count == 0) return;
        var columns = await ResolveExportColumnsAsync("выгрузки в Excel (выбранные записи)");
        if (columns is null) return;
        if (columns.Count == 0)
        {
            Snackbar.Add("Не выбраны колонки для выгрузки.", Severity.Warning);
            return;
        }

        await RunBusyAsync("Выгрузка в Excel…", async () =>
        {
            var request = new ExcelExportRequest
            {
                Mode = ExcelExportMode.Selected,
                Title = _opt.Title,
                Theme = ExcelTheme,
                VisibleColumns = columns,
                SelectedIds = _selectedIds.ToList(),
                FilterDescription = BuildFilterDescription(),
                GroupDescription = BuildGroupDescription(),
            };

            if (_opt.Dynamic)
                await DynamicExcelExportAsync(request);
            else
                await DataLoader!.ExcelExportAsync(request);
        });
    }
}
