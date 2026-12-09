using Clayzor.Lib.Entities.DynamicGrid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Services;
using Dapper;
using Microsoft.JSInterop;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Components.Grid;

/// <summary>
/// Загрузка строк для печати и выгрузки в Excel в динамическом режиме.
/// Аналог ClayGridPageBase.Export.* : та же логика, но источник строк — DynamicSql,
/// а обёртка — ClayDynamicRow вместо DetailRow&lt;T&gt;.
/// </summary>
public partial class ClayGrid<TEntity> where TEntity : class
{
    /// <summary>
    /// WHERE + параметры текущего запроса (поиск + фильтр). Собирается так же,
    /// как в LoadDynamicData — экспорт обязан выгружать ровно то, что видно в гриде.
    /// </summary>
    private (string? Where, DynamicParameters Params) BuildDynamicExportWhere() => BuildDynamicReadWhere(_lastQuery);

    /// <summary>SELECT всех строк источника без ROW_NUMBER() и пагинации.</summary>
    private string BuildDynamicSelectAllSql(string? where, string? orderBy)
    {
        var sql = $"SELECT * FROM ({_opt.SelectSql}) _src";
        if (!string.IsNullOrWhiteSpace(where))   sql += $" WHERE {where}";
        if (!string.IsNullOrWhiteSpace(orderBy)) sql += $" ORDER BY {orderBy}";
        return sql;
    }

    /// <summary>
    /// Строки для Excel «Текущая страница». Без группировки — то, что уже в Items.
    /// С группировкой — для каждого заголовка группы на странице догружаются ВСЕ строки её
    /// поддерева, независимо от пагинации и раскрытости: раскрытость — состояние экрана,
    /// а не признак «этих данных не надо». Свёрнутость доезжает до Excel через expandedGroups
    /// и Excel Outline. Печать текущей страницы использует Items напрямую (без догрузки).
    /// Заголовок, поддерево которого уже выгружено вместе с его предком, пропускается —
    /// иначе строки задвоятся.
    /// </summary>
    public async Task<List<IClayGridRow>> BuildDynamicExportRowsForCurrentPage()
    {
        var query = _lastQuery;
        if (!query.GroupEnabled || query.GroupColumns.Count == 0)
            return (Items ?? []).OfType<IClayGridRow>().ToList();

        var (where, dp) = BuildDynamicExportWhere();
        var exprs       = query.GroupColumns.ToList();
        // ORDER BY с группировкой начинается с группировочных колонок (ClayDataQuery.BuildOrderBy),
        // а BuildInterleavedHeaders требует строки, отсортированные по уровням. Поэтому здесь
        // полный orderBy, а НЕ BuildDetailOrder (тот выбрасывает группировочные колонки).
        var orderBy = query.BuildOrderBy(_opt.DefaultOrder, AllowedOrderExpressions());

        // Счётчики групп — из дерева последней загрузки (ComputeParentCounts уже вызван
        // в LoadDynamicGroupedData). Второй агрегатный запрос не нужен.
        var countLookup = new Dictionary<string, int>();
        if (_dynamicGroupRoots is not null)
            CollectDynamicGroupCounts(_dynamicGroupRoots, countLookup);

        var result  = new List<IClayGridRow>();
        var covered = new List<string>();   // FullKey заголовков, поддеревья которых уже выгружены

        foreach (var row in Items ?? [])
        {
            if (row is not GroupHeaderRow gh) continue;
            if (IsCoveredByExportedSubtree(gh.FullKey, covered)) continue;

            result.Add(gh);
            covered.Add(gh.FullKey);

            var detailParams = new DynamicParameters();
            detailParams.AddDynamicParams(dp);

            // GroupKeys — строки; после GN2 "" означает NULL-ключ → null для IS NULL (GN3).
            // Ключей может быть меньше, чем уровней: у промежуточного заголовка это даёт
            // WHERE по поддереву, а не по листовой группе.
            var rawKeys  = gh.GroupKeys.Select(k => k.Length == 0 ? null : (object?)k).ToList();
            var keyWhere = ClayGroupingEngine.BuildGroupKeyWhere(exprs, rawKeys, "dk", out var keyParams);
            foreach (var (name, value) in keyParams)
                detailParams.Add(name, value);

            var detailWhere = keyWhere.Length > 0
                ? ClayDataQuery.CombineWhere(where, keyWhere)
                : where;

            var sql  = BuildDynamicSelectAllSql(detailWhere, orderBy);
            var rows = await DynamicSql.QueryRowsAsync(Db, sql, detailParams);

            // previousKeys стартует с ключей самого заголовка: BuildInterleavedHeaders сравнивает
            // поуровнево, поэтому уровни 0..gh.Depth совпадут и заголовок не продублируется —
            // вставятся только заголовки уровней ниже.
            IReadOnlyList<string?>? previousKeys = gh.GroupKeys;

            foreach (var raw in rows)
            {
                var currentKeys = exprs
                    .Select(c => raw.TryGetValue(c, out var v) && v is not DBNull ? v?.ToString() : null)
                    .ToArray();

                foreach (var header in ClayGroupingEngine.BuildInterleavedHeaders(currentKeys, previousKeys, countLookup))
                {
                    // Тип 5/9: в ключе код, показать надо наименование (GG6)
                    header.DisplayValue = ResolveGroupDisplayValue(exprs[header.Depth], header.DisplayValue);
                    result.Add(header);
                }

                result.Add(new ClayDynamicRow(raw));
                previousKeys = currentKeys;
            }
        }

        return result;
    }

    /// <summary>
    /// true — поддерево этого заголовка уже выгружено вместе с одним из его предков.
    /// Сегменты FullKey разделены  (см. ClayGroupingEngine).
    /// </summary>
    private static bool IsCoveredByExportedSubtree(string fullKey, List<string> covered)
        => covered.Any(k => fullKey == k || fullKey.StartsWith(k + ''));

    /// <summary>Все строки по текущему запросу, без пагинации.</summary>
    public Task<List<IClayGridRow>> BuildDynamicExportRowsForAll() => BuildDynamicExportRowsForAll(requireRowsRead: false);

    private async Task<List<IClayGridRow>> BuildDynamicExportRowsForAll(bool requireRowsRead)
    {
        var query = _lastQuery;
        var (where, dp) = BuildDynamicExportWhere();
        var orderBy     = query.BuildOrderBy(_opt.DefaultOrder, AllowedOrderExpressions());

        if (!query.GroupEnabled || query.GroupColumns.Count == 0)
        {
            var rows = await DynamicSql.QueryRowsAsync(Db, BuildDynamicSelectAllSql(where, orderBy), dp, required: requireRowsRead);
            return rows.Select(r => (IClayGridRow)new ClayDynamicRow(r)).ToList();
        }

        return await BuildDynamicGroupedExportRows(where, dp, orderBy, idFilter: null, requireRowsRead);
    }

    /// <summary>
    /// Строки выбранных записей. В группированном режиме групповые заголовки сохраняются
    /// для групп, где есть хотя бы одна выбранная запись (счётчик в заголовке — ПОЛНЫЙ
    /// размер группы, как в статике).
    /// </summary>
    public Task<List<IClayGridRow>> BuildDynamicExportRowsForSelected(IReadOnlyCollection<int> selectedIds) =>
        BuildDynamicExportRowsForSelected(selectedIds, requireRowsRead: false);

    private async Task<List<IClayGridRow>> BuildDynamicExportRowsForSelected(IReadOnlyCollection<int> selectedIds, bool requireRowsRead)
    {
        if (selectedIds.Count == 0) return [];

        var idColumn = _dynamicDef?.IdColumn;
        if (string.IsNullOrWhiteSpace(idColumn) || !_dynamicKnownColumns.Contains(idColumn))
        {
            if (requireRowsRead)
                throw new InvalidOperationException("Не удалось определить колонку идентификатора выбранных записей.");
            return [];
        }

        var query = _lastQuery;
        var (where, dp) = BuildDynamicExportWhere();
        var orderBy     = query.BuildOrderBy(_opt.DefaultOrder, AllowedOrderExpressions());

        var idParams = new List<string>();
        int idx = 0;
        foreach (var id in selectedIds)
        {
            var pName = $"sid{idx++}";
            dp.Add(pName, id);
            idParams.Add($"@{pName}");
        }
        var idFilter = $"{idColumn} IN ({string.Join(",", idParams)})";

        if (!query.GroupEnabled || query.GroupColumns.Count == 0)
        {
            var fullWhere = ClayDataQuery.CombineWhere(where, idFilter);
            var rows = await DynamicSql.QueryRowsAsync(Db, BuildDynamicSelectAllSql(fullWhere, orderBy), dp, required: requireRowsRead);
            return rows.Select(r => (IClayGridRow)new ClayDynamicRow(r)).ToList();
        }

        return await BuildDynamicGroupedExportRows(where, dp, orderBy, idFilter, requireRowsRead);
    }

    /// <summary>
    /// Группированные строки экспорта: агрегат (структура и счётчики групп) + один плоский
    /// запрос строк, отсортированных по группировочным колонкам. Заголовки групп строятся
    /// в C# однопроходным детектированием смены ключа — так же, как BuildAllGroupedRowsForExcel.
    /// Счётчики берутся из агрегата (ПОЛНЫЙ размер группы), даже когда выгружаются только
    /// выбранные записи.
    /// </summary>
    private async Task<List<IClayGridRow>> BuildDynamicGroupedExportRows(
        string? where, DynamicParameters dp, string orderBy, string? idFilter, bool requireRowsRead)
    {
        var exprs = _lastQuery.GroupColumns.ToList();

        // Запрос 1: агрегат — БЕЗ idFilter, счётчики должны быть по всей группе
        var groupSql   = ClayGroupingEngine.BuildGroupAggregateSql(_opt.SelectSql, exprs, where, _lastQuery.SortColumns);
        var rawGroups  = await DynamicSql.QueryRowsAsync(Db, groupSql, dp, required: requireRowsRead);
        var groupRows  = ClayGroupRowMapper.MapRows(rawGroups, exprs.Count);
        var aggregates = ClayGroupingEngine.BuildAggregates(groupRows);
        var roots      = ClayGroupingEngine.BuildTree(aggregates);
        ClayGroupingEngine.ComputeParentCounts(roots);

        var countLookup = new Dictionary<string, int>();
        CollectDynamicGroupCounts(roots, countLookup);

        // Запрос 2: строки — С idFilter, если он есть
        var rowsWhere = idFilter is null ? where : ClayDataQuery.CombineWhere(where, idFilter);
        var rawRows   = await DynamicSql.QueryRowsAsync(Db, BuildDynamicSelectAllSql(rowsWhere, orderBy), dp, required: requireRowsRead);

        // C# interleaving (GN4 — ClayGroupingEngine.BuildInterleavedHeaders)
        var result = new List<IClayGridRow>();
        string?[]? previousKeys = null;

        foreach (var raw in rawRows)
        {
            var currentKeys = exprs
                .Select(c => raw.TryGetValue(c, out var v) && v is not DBNull ? v?.ToString() : null)
                .ToArray();

            foreach (var header in ClayGroupingEngine.BuildInterleavedHeaders(currentKeys, previousKeys, countLookup))
            {
                // Тип 5/9: в ключе код, показать надо наименование (GG6)
                header.DisplayValue = ResolveGroupDisplayValue(exprs[header.Depth], header.DisplayValue);
                result.Add(header);
            }

            result.Add(new ClayDynamicRow(raw));
            previousKeys = currentKeys;
        }

        return result;
    }

    // ── Печать ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Читатель ячеек динамического грида. Создаётся на каждый экспорт: _clientOffset
    /// может измениться (GF11), справочники — нет, но они передаются по ссылке.
    /// </summary>
    private ClayDynamicCellReader CreateDynamicCellReader()
        => new(_dynamicCols, _dynamicLookups, _dynamicIconLookups, _clientOffset);

    /// <summary>Раскрытые группы для Excel Outline. Печать их не использует.</summary>
    private HashSet<string> DynamicExpandedGroups => _dynamicExpandedGroups;

    /// <summary>
    /// Печатная форма текущей страницы. Строки — ровно те, что на экране (Items):
    /// свёрнутая группа печатается одной строкой-заголовком, раскрытая — тем куском,
    /// который виден на странице. Догрузки нет: печать обязана совпадать с экраном
    /// (для Excel действует другое правило — см. BuildDynamicExportRowsForCurrentPage).
    /// </summary>
    private Task<string> BuildDynamicPrintHtmlForCurrentPage(
        IReadOnlyList<ClayColumnMeta> columns, string? filterDescription, string? groupDescription)
        => Task.FromResult(ClayGridPrintHtmlGenerator.Build(
            _opt.Title, columns, (Items ?? []).OfType<IClayGridRow>().ToList(), CreateDynamicCellReader(),
            filterDescription, groupDescription));

    private async Task<string> BuildDynamicPrintHtmlForAll(
        IReadOnlyList<ClayColumnMeta> columns, string? filterDescription, string? groupDescription)
    {
        var rows = await BuildDynamicExportRowsForAll(requireRowsRead: true);
        return ClayGridPrintHtmlGenerator.Build(
            _opt.Title, columns, rows, CreateDynamicCellReader(),
            filterDescription, groupDescription);
    }

    private async Task<string> BuildDynamicPrintHtmlForSelected(
        IReadOnlyList<ClayColumnMeta> columns, IReadOnlyCollection<int> selectedIds,
        string? filterDescription, string? groupDescription)
    {
        var rows = await BuildDynamicExportRowsForSelected(selectedIds, requireRowsRead: true);
        return ClayGridPrintHtmlGenerator.Build(
            _opt.Title, columns, rows, CreateDynamicCellReader(),
            filterDescription, groupDescription);
    }

    // ── Excel ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Выгрузка в Excel в динамическом режиме. Аналог ClayGridPageBase.ExcelExportAsync:
    /// тот же генератор, те же снекбары и имя файла, но строки грузятся через
    /// ClayGrid.Dynamic.Export, а ячейки читаются ClayDynamicCellReader.
    /// </summary>
    private async Task DynamicExcelExportAsync(ExcelExportRequest request)
    {
        try
        {
            var columns = request.VisibleColumns;
            if (columns.Count == 0) return;

            var rowsToExport = request.Mode switch
            {
                ExcelExportMode.CurrentPage => await BuildDynamicExportRowsForCurrentPage(),
                ExcelExportMode.Selected    => await BuildDynamicExportRowsForSelected(request.SelectedIds),
                ExcelExportMode.All         => await BuildDynamicExportRowsForAll(),
                _                           => await BuildDynamicExportRowsForCurrentPage(),
            };

            // При connectivity-ошибке оверлей уже виден — выгрузку не производим
            if (ErrorService.IsCurrentErrorConnectivity)
                return;

            if (rowsToExport.Count == 0)
            {
                Snackbar.Add("Нет данных для выгрузки", Severity.Warning);
                return;
            }

            var bytes = ClayGridExcelGenerator.ExportToExcel(
                request.Title, columns, rowsToExport, CreateDynamicCellReader(),
                DynamicExpandedGroups, request.FilterDescription, request.GroupDescription, request.Theme);

            var base64   = Convert.ToBase64String(bytes);
            var fileName = $"{ClayGridExportFileName.Sanitize(request.Title)}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";

            await JS.InvokeVoidAsync("clayGridExcel.downloadFile", fileName, base64);
            Snackbar.Add($"Файл «{fileName}» выгружен", Severity.Success);
        }
        catch (Exception ex)
        {
            // При connectivity-ошибке оверлей уже виден — снекбар не показываем
            if (!ErrorService.IsCurrentErrorConnectivity && !ClayErrorService.IsSqlFailure(ex))
                Snackbar.Add($"Ошибка выгрузки: {ex.Message}", Severity.Error);
        }
    }

    /// <summary>Рекурсивно собирает FullKey → ItemCount из дерева групп.</summary>
    private static void CollectDynamicGroupCounts(List<GridGroupNode> nodes, Dictionary<string, int> lookup)
    {
        foreach (var node in nodes)
        {
            lookup[node.Aggregate.FullKey] = node.Aggregate.ItemCount;
            CollectDynamicGroupCounts(node.Children, lookup);
        }
    }
}
