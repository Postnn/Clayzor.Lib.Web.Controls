using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Controls.Components.Tree.DataSources;
using Clayzor.Lib.Web.Controls.Components.Tree.Helpers;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Dapper;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Clayzor.Lib.Web.Controls.Components.Tree;

public partial class ClayTreeView
{
    // ── Injects ──────────────────────────────────────────────────────────────────

    [Inject] private IDialogService DialogService { get; set; } = default!;

    /// <summary>Тип записей НастройкиУсловия, как в ClayGrid. Без типа каталог скрыт.</summary>
    [Parameter] public string? ConditionType { get; set; }

    /// <summary>Доступные текущему пользователю коды и подписи без SQL.</summary>
    [Parameter] public IReadOnlyList<ClayNamedCondition> Conditions { get; set; } = [];

    /// <summary>Владелец данных повторно проверяет права и возвращает серверные предикаты по кодам.</summary>
    [Parameter] public Func<int[], CancellationToken, Task<IReadOnlyDictionary<int, string>>>? ResolveConditionsAsync { get; set; }

    private readonly CancellationTokenSource _conditionLifetime = new();
    private int _filterGeneration;
    private IReadOnlyList<ClayNamedCondition>? AvailableConditions => string.IsNullOrWhiteSpace(ConditionType)
        ? null : Conditions.Where(x => x.Kind == ConditionType && x.Id > 0).DistinctBy(x => x.Id).ToArray();

    private static IEnumerable<ClayNamedCondition> References(ClayFilterGroupNode group)
    {
        foreach (var node in group.Nodes)
        {
            if (node is ClayNamedCondition condition) yield return condition;
            if (node is ClayFilterGroupNode nested)
                foreach (var child in References(nested)) yield return child;
        }
    }

    private async Task<string?> BuildPredicateAsync(ClayFilterGroupNode root, DynamicParameters args, ISet<string> columns)
    {
        var selected = References(root).ToArray();
        if (selected.Length == 0) return ClayCompositeSqlBuilder.Build(root, args, columns);
        var ids = selected.Select(x => x.Id).Distinct().ToArray();
        var type = ConditionType;
        bool Allowed() => type == ConditionType && AvailableConditions is { } choices &&
            selected.All(x => x.Kind == type && choices.Any(y => y.Id == x.Id));
        if (!Allowed() || ResolveConditionsAsync is not { } resolve)
            throw new FormatException();
        var verified = await resolve(ids, _conditionLifetime.Token);
        if (resolve != ResolveConditionsAsync || !Allowed() || ids.Any(id => !verified.TryGetValue(id, out var sql) || string.IsNullOrWhiteSpace(sql)))
            throw new FormatException();
        return ClayCompositeSqlBuilder.Build(root, args, columns, null, x => verified[x.Id]);
    }

    // ── Fields ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Корень дерева фильтра — единственный источник истины.
    /// Пустая группа (Nodes.Count == 0) означает «фильтр не установлен».
    /// </summary>
    private ClayFilterGroupNode _filterRoot = new();

    /// <summary>SqlName колонок, для которых заданы FilterDefaults — для определения «только дефолтный».</summary>
    private HashSet<string> _defaultFilterColumns = [];

    /// <summary>Активен ли фильтр (есть хотя бы одно условие).</summary>
    private bool IsFilterActive => _filterRoot.Nodes.Count > 0;

    /// <summary>Только дефолтный фильтр: все активные условия — нетронутые значения из FilterDefaults.</summary>
    private bool _isDefaultOnly;

    /// <inheritdoc/>
    bool IClayTreeView.MarksVisible => (IsFilterActive || HasQuickSearch) && !_isDefaultOnly;

    /// <summary>Количество активных условий — для бейджа встроенной или внешней кнопки.</summary>
    public int ActiveFilterCount => ClayFilterDescriptionBuilder.CountActiveLeaves(_filterRoot);

    /// <summary>Число совпадений фильтра (нод с IsMatch=true).</summary>
    private int _filterMatchCount;

    /// <summary>Сработал ли лимит MaxFilterRecords.</summary>
    private bool _filterCapped;

    /// <summary>Идёт выполнение запроса фильтра — для индикатора загрузки в панели.</summary>
    private bool _isFiltering;

    // ── BuildFilterColumns ───────────────────────────────────────────────────────

    /// <summary>Кэш колонок фильтра — пересобирается при смене Options (см. OnParametersSetAsync).</summary>
    private IReadOnlyList<ClayFilterColumnInfo>? _filterColumnsCache;

    /// <summary>
    /// Строит список фильтруемых полей дерева для диалога настраиваемого фильтра.
    /// Колонки из <see cref="ClayTreeOptions.FilterExcludedColumns"/> исключаются.
    /// Возвращает пустой список, если <see cref="ClayTreeOptions.FilterColumns"/> не задан.
    /// Результат кешируется до смены Options.
    /// </summary>
    private IReadOnlyList<ClayFilterColumnInfo> BuildFilterColumns()
        => _filterColumnsCache ??= ClayTreeFilterColumnBuilder.Build(Options.FilterColumns, Options.FilterExcludedColumns);

    /// <summary>Ищет DisplayName колонки по SqlName в FilterColumns.</summary>
    private string GetFilterColumnDisplayName(string sqlName)
    {
        if (Options.FilterColumns is { Count: > 0 } cols)
        {
            foreach (var col in cols)
            {
                if (string.Equals(col.SqlName, sqlName, StringComparison.OrdinalIgnoreCase))
                    return col.DisplayName;
            }
        }
        return sqlName;
    }

    // ── Tooltip ──────────────────────────────────────────────────────────────────

    /// <summary>Текстовое представление фильтра для tooltip встроенной или внешней кнопки.</summary>
    public string? FilterTooltip => ClayFilterDescriptionBuilder.BuildText(
        _filterRoot, GetFilterColumnDisplayName);

    // ── Open dialog ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Открывает диалог настраиваемого фильтра дерева.
    /// Результат заменяет <see cref="_filterRoot"/> и (в TF_E) перезагружает данные по фильтру.
    /// На этом шаге — просто перезагружает дерево в обычном режиме.
    /// </summary>
    /// <summary>Признак активного фильтра для внешней кнопки очистки.</summary>
    public bool HasActiveFilter => IsFilterActive;

    /// <summary>Открывает диалог фильтра из панели страницы вместо встроенной панели дерева.</summary>
    public Task OpenFilterDialogAsync() => OpenTreeFilterDialogAsync();

    /// <summary>Очищает фильтр через панель страницы.</summary>
    public Task ClearFilterAsync() => ClearTreeFilterAsync();

    private async Task OpenTreeFilterDialogAsync()
    {
        var generation = _filterGeneration;
        var owner = ConditionType;
        var cols = BuildFilterColumns();
        if (cols.Count == 0 && AvailableConditions == null)
            return;

        var parameters = new DialogParameters<ClayFilterDialog>
        {
            { x => x.Root,    _filterRoot.Nodes.Count > 0 ? _filterRoot : new ClayFilterGroupNode() },
            { x => x.Conditions, AvailableConditions },
            { x => x.Columns, (IReadOnlyList<ClayFilterColumnInfo>)cols },
        };
        var options = new DialogOptionsEx
        {
            MaxWidth         = MaxWidth.Medium,
            FullWidth        = false,
            CloseOnEscapeKey = true,
            DragMode         = MudDialogDragMode.Simple,
        };
        var dialog = await DialogService.ShowExAsync<ClayFilterDialog>(
            "Настраиваемый фильтр", parameters, options);
        var result = await dialog.Result;

        if (owner != ConditionType || generation != _filterGeneration) return;
        if (result is not null && !result.Canceled && result.Data is ClayFilterGroupNode newRoot)
        {
            // Пустой результат (сброс) — трактовать как «фильтра нет»
            _filterRoot = newRoot.Nodes.Count == 0 ? new ClayFilterGroupNode() : newRoot;
            await ApplyFilterAsync();
        }
    }

    // ── Query parameters ─────────────────────────────────────────────────────────

    /// <summary>
    /// Применяет фильтр из query-параметров URL. Вызывается при инициализации.
    /// Формат — как у грида: UrlKey=op~value (forced) или _UrlKey=op~value (default).
    /// Переиспользует <see cref="ClayGridUrlFilterParser.Parse"/>.
    /// </summary>
    public void ApplyQueryFilter(string queryString)
    {
        if (string.IsNullOrWhiteSpace(queryString))
            return;

        if (Options.FilterColumns is not { Count: > 0 })
            return;

        // Строим urlKey → колонка (как в гриде)
        var urlKeyToCol = Options.FilterColumns
            .Where(c => !string.IsNullOrEmpty(c.UrlKey))
            .ToDictionary(c => c.UrlKey!, StringComparer.OrdinalIgnoreCase);

        if (urlKeyToCol.Count == 0)
            return;

        var qs = queryString.StartsWith('?') ? queryString[1..] : queryString;
        var pairs = qs.Split('&', StringSplitOptions.RemoveEmptyEntries);

        var filterCols = BuildFilterColumns();
        var colBySqlName = filterCols.ToDictionary(c => c.SqlName, StringComparer.OrdinalIgnoreCase);

        var hasForced = false;
        var forcedRoot = new ClayFilterGroupNode();
        var defaultRoot = new ClayFilterGroupNode();

        foreach (var pair in pairs)
        {
            var eqIdx = pair.IndexOf('=');
            if (eqIdx < 0) continue;

            var rawName  = Uri.UnescapeDataString(pair[..eqIdx]);
            var rawValue = Uri.UnescapeDataString(pair[(eqIdx + 1)..]);
            if (string.IsNullOrEmpty(rawValue)) continue;

            var cleanKey = rawName.StartsWith('_') ? rawName[1..] : rawName;
            if (!urlKeyToCol.TryGetValue(cleanKey, out var col))
                continue;

            if (!colBySqlName.TryGetValue(col.SqlName, out var colInfo))
                continue;

            var parsed = ClayGridUrlFilterParser.Parse(rawName, rawValue, colInfo.Type);

            var leaf = new ColumnFilter
            {
                Column   = col.SqlName,
                Operator = parsed.Operator,
                Value    = parsed.Value,
                Source   = ClayFilterSource.CompositeDialog,
            };

            if (parsed.IsDefault)
                defaultRoot.Nodes.Add(leaf);
            else
            {
                forcedRoot.Nodes.Add(leaf);
                hasForced = true;
            }
        }

        if (hasForced)
        {
            _filterRoot = forcedRoot;
            _defaultFilterColumns = [];
        }
        else if (_filterRoot.Nodes.Count == 0 && defaultRoot.Nodes.Count > 0)
        {
            _filterRoot = defaultRoot;
            _defaultFilterColumns = [];
        }
    }

    // ── Clear ────────────────────────────────────────────────────────────────────

    /// <summary>Убирает фильтр и перезагружает дерево в обычном режиме.</summary>
    private async Task ClearTreeFilterAsync()
    {
        _filterRoot = new ClayFilterGroupNode();
        await ApplyFilterAsync();
    }

    // ── Default filter detection ─────────────────────────────────────────────────

    /// <summary>
    /// Определяет, является ли текущий _filterRoot «только дефолтным»:
    /// все активные листья — из _defaultFilterColumns, и их значения не менялись.
    /// </summary>
    private bool ComputeIsDefaultOnly()
    {
        if (_filterRoot.Nodes.Count == 0 || References(_filterRoot).Any())
            return false;

        var filterCols = BuildFilterColumns();
        var colBySqlName = new Dictionary<string, ClayTreeFilterColumn>(StringComparer.OrdinalIgnoreCase);
        if (Options.FilterColumns is not null)
        {
            foreach (var c in Options.FilterColumns)
                colBySqlName[c.SqlName] = c;
        }

        foreach (var node in _filterRoot.Nodes)
        {
            if (node is not ColumnFilter leaf || !leaf.HasValue)
                continue;

            if (!_defaultFilterColumns.Contains(leaf.Column))
                return false;

            // Проверить, что значение не изменилось относительно FilterDefaults
            if (!Options.FilterDefaults.TryGetValue(leaf.Column, out var defVal))
                return false;

            if (!Equals(leaf.Value?.ToString(), defVal?.ToString()))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Строит WHERE из FilterDefaults для тихого ограничения ленивой загрузки.
    /// Возвращает (whereClause, parameters) или null если дефолтов нет.
    /// </summary>
    private (string? whereClause, IReadOnlyDictionary<string, object?>? prms) BuildDefaultWhere()
    {
        if (Options.FilterDefaults is not { Count: > 0 })
            return (null, null);

        var filterCols = BuildFilterColumns();
        var colBySqlName = filterCols.ToDictionary(c => c.SqlName, StringComparer.OrdinalIgnoreCase);

        var defRoot = new ClayFilterGroupNode();
        _defaultFilterColumns = [];

        foreach (var (sqlName, value) in Options.FilterDefaults)
        {
            if (value is null && colBySqlName.TryGetValue(sqlName, out var ci)
                && ci.Type.Kind != ColumnType.Text)
                continue;

            var op = colBySqlName.TryGetValue(sqlName, out var col) && col.Type.DefaultOperator != default
                ? col.Type.DefaultOperator
                : ColumnFilterOperator.Contains;

            defRoot.Nodes.Add(new ColumnFilter
            {
                Column   = sqlName,
                Operator = op,
                Value    = value,
                Source   = ClayFilterSource.CompositeDialog,
            });

            _defaultFilterColumns.Add(sqlName);
        }

        if (defRoot.Nodes.Count == 0)
            return (null, null);

        var knownColumns = new HashSet<string>(filterCols.Select(c => c.SqlName), StringComparer.OrdinalIgnoreCase);
        var dp = new DynamicParameters();
        var whereClause = ClayCompositeSqlBuilder.Build(defRoot, dp, knownColumns);
        if (whereClause is null)
            return (null, null);

        var prms = new Dictionary<string, object?>();
        foreach (var name in dp.ParameterNames)
            prms[name] = dp.Get<object?>(name);
        return (whereClause, prms);
    }

    /// <summary>
    /// Инициализирует дефолтный фильтр при старте (до первой загрузки данных).
    /// Строит _filterRoot из FilterDefaults и помечает их дефолтными.
    /// </summary>
    public void InitializeDefaultFilter()
    {
        if (Options.FilterDefaults is not { Count: > 0 })
            return;

        var filterCols = BuildFilterColumns();
        var colBySqlName = filterCols.ToDictionary(c => c.SqlName, StringComparer.OrdinalIgnoreCase);

        _defaultFilterColumns = [];
        _filterRoot = new ClayFilterGroupNode();

        foreach (var (sqlName, value) in Options.FilterDefaults)
        {
            var op = colBySqlName.TryGetValue(sqlName, out var col) && col.Type.DefaultOperator != default
                ? col.Type.DefaultOperator
                : ColumnFilterOperator.Contains;

            _filterRoot.Nodes.Add(new ColumnFilter
            {
                Column   = sqlName,
                Operator = op,
                Value    = value,
                Source   = ClayFilterSource.CompositeDialog,
            });

            _defaultFilterColumns.Add(sqlName);
        }

        _isDefaultOnly = _filterRoot.Nodes.Count > 0;
    }

    // ── Apply ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Применяет текущий фильтр. Три режима:
    /// нет условий → обычная ленивая загрузка;
    /// только дефолтные → тихий WHERE в ленивом режиме (без пометок/счётчика);
    /// пользовательские → полный режим фильтра с предками и пометками.
    /// </summary>
    private async Task ApplyFilterAsync()
    {
        var generation = ++_filterGeneration;
        if (_filterRoot.Nodes.Count == 0 && !HasQuickSearch)
        {
            _isDefaultOnly     = false;
            _filterMatchCount  = 0;
            _filterCapped      = false;
            UpdateSourceExtraWhere(null);
            await LoadRootsAsync();
            StateHasChanged();
            return;
        }

        _isDefaultOnly = !HasQuickSearch && ComputeIsDefaultOnly();

        if (_isDefaultOnly)
        {
            // Дефолтный режим: тихий WHERE, без пометок/счётчика/предков
            _filterMatchCount = 0;
            _filterCapped     = false;
            var (defWhere, defParams) = BuildDefaultWhere();
            UpdateSourceExtraWhere(defWhere, defParams);
            await LoadRootsAsync();
            StateHasChanged();
            return;
        }

        // Пользовательский режим: полный фильтр (TF_E)
        UpdateSourceExtraWhere(null);

        var filterCols = BuildFilterColumns();
        var knownColumns = new HashSet<string>(
            filterCols.Select(c => c.SqlName), StringComparer.OrdinalIgnoreCase);
        if (HasQuickSearch)
            knownColumns.Add(Options.Schema.TextColumn);

        var dp = new DynamicParameters();
        string? whereClause;
        try
        {
            whereClause = await BuildPredicateAsync(BuildEffectiveFilterRoot(), dp, knownColumns);
        }
        catch (OperationCanceledException) when (_conditionLifetime.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is FormatException or UnauthorizedAccessException or Microsoft.Data.SqlClient.SqlException)
        {
            if (generation != _filterGeneration) return;
            _roots.Clear();
            _byId.Clear();
            _filterMatchCount = 0;
            _filterCapped = false;
            _error = "Дополнительное условие недоступно. Проверьте фильтр.";
            await OnLoadError.InvokeAsync(_error);
            StateHasChanged();
            return;
        }
        if (generation != _filterGeneration) return;
        _error = null;

        if (whereClause is null)
        {
            _filterMatchCount = 0;
            _filterCapped     = false;
            await LoadRootsAsync();
            StateHasChanged();
            return;
        }

        var max = Options.MaxFilterRecords;
        if (max <= 0) max = 100;
        var quickSearchRevision = _quickSearchRevision;

        _isFiltering = true;
        StateHasChanged();

        try
        {
            await RunBusyAsync("Поиск…", async () =>
            {
                if (generation != _filterGeneration) return;
                var result = await _dataSource.LoadFilteredAsync(whereClause, dp, max);
                if (generation != _filterGeneration || quickSearchRevision != _quickSearchRevision)
                    return;
                if (result.Error is not null)
                {
                    _error = result.Error;
                    await OnLoadError.InvokeAsync(result.Error);
                    _roots.Clear();
                    _byId.Clear();
                    return;
                }

                var flatNodes = result.Nodes;

                if (flatNodes.Count == 0)
                {
                    _filterMatchCount = 0;
                    _filterCapped     = false;
                    await LoadRootsAsync();
                    return;
                }

                _filterMatchCount = flatNodes.Count(n => n.IsMatch);
                _filterCapped     = _filterMatchCount > max;

                if (_filterCapped)
                {
                    // SQL вернул max+1 совпадений для детекта переполнения — лишнее
                    // (последнее по порядку прихода) в дерево не пускаем, вместе с предками-сиротами.
                    flatNodes = TrimOverflowMatch(flatNodes);
                    _filterMatchCount = max;
                }

                BuildTreeFromFlatNodes(flatNodes);

                var rootResult = await _dataSource.LoadLevelAsync(new ClayTreeLoadRequest(null));
                if (generation != _filterGeneration) return;
                if (rootResult.Error is null)
                {
                    foreach (var root in rootResult.Nodes)
                    {
                        if (_byId.ContainsKey(root.Id))
                            continue;

                        root.Parent = null;
                        root.Level  = 0;
                        _roots.Add(root);
                        _byId[root.Id] = root;
                    }

                    // Восстановить сортировку корней по L (NestedSet) или Text (ParentKey)
                    SortRoots();
                }

                await SaveStateAsync();
            });
        }
        finally
        {
            _isFiltering = false;
            StateHasChanged();
        }
    }

    /// <summary>Обновляет ExtraWhere в _source и пересоздаёт _dataSource при изменении.</summary>
    private void UpdateSourceExtraWhere(string? extraWhere, IReadOnlyDictionary<string, object?>? extraWhereParams = null)
    {
        if (_source is null)
            return;

        if (_source.ExtraWhere == extraWhere)
            return;

        _source = new ClayTreeSource(
            Options.SelectSql,
            Options.HierarchyMode,
            Options.Schema,
            Options.OrderBy,
            Options.RootId,
            _source.PageSize,
            _source.Cursor,
            extraWhere,
            extraWhereParams);

        _dataSource = DataSource ?? new ClaySqlTreeDataSource(ResolveDb(), _source);
    }

    /// <summary>Сортирует _roots по Left (NestedSet) или Text (ParentKey).</summary>
    private void SortRoots()
    {
        if (_roots.Count <= 1) return;

        if (Options.HierarchyMode == ClayTreeHierarchyMode.NestedSet)
            _roots.Sort((a, b) => (a.Left ?? 0).CompareTo(b.Left ?? 0));
        else
            _roots.Sort((a, b) => string.CompareOrdinal(a.Text, b.Text));
    }

    /// <summary>
    /// Строит дерево из плоского списка узлов фильтра. Группирует по ParentId,
    /// проставляет Parent/Level/Children. Заменяет <see cref="_roots"/> и <see cref="_byId"/>.
    /// </summary>
    private void BuildTreeFromFlatNodes(IReadOnlyList<ClayTreeNode> flatNodes)
    {
        _roots.Clear();
        _byId.Clear();

        // Индекс всех узлов по Id
        foreach (var node in flatNodes)
            _byId[node.Id] = node;

        // Группировка по ParentId — дети к родителям
        var byParent = new Dictionary<string, List<ClayTreeNode>>();
        foreach (var node in flatNodes)
        {
            var parentKey = ClaySqlTreeDataSource.ToKey(node.ParentId);
            if (!byParent.TryGetValue(parentKey, out var children))
            {
                children = [];
                byParent[parentKey] = children;
            }
            children.Add(node);
        }

        // Корни: узлы, чей ParentId не в наборе (пустая строка или не найден среди flatNodes)
        foreach (var node in flatNodes)
        {
            var parentKey = ClaySqlTreeDataSource.ToKey(node.ParentId);
            if (parentKey.Length == 0 || !_byId.ContainsKey(parentKey))
            {
                node.Parent = null;
                node.Level  = 0;
                _roots.Add(node);
            }
        }

        // Привязка детей к родителям
        foreach (var (parentKey, children) in byParent)
        {
            if (parentKey.Length == 0 || !_byId.TryGetValue(parentKey, out var parentNode))
                continue;

            foreach (var child in children)
            {
                child.Parent = parentNode;
                parentNode.Children.Add(child);
            }

            // Нода с детьми из фильтр-набора — неполный уровень
            if (parentNode.Children.Count > 0)
            {
                parentNode.ChildrenAreFiltered = true;
                parentNode.HasChildren = true;
            }
        }

        // Уровни: цикл выше шёл в произвольном порядке словаря и мог посчитать Level
        // до того, как проставлен Level родителя. Пересчитываем детерминированно от корней.
        var queue = new Queue<ClayTreeNode>();
        foreach (var root in _roots)
        {
            root.Level = 0;
            queue.Enqueue(root);
        }
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var child in current.Children)
            {
                child.Level = current.Level + 1;
                queue.Enqueue(child);
            }
        }

        // Проекция раскрытых: узлы фильтр-набора приходят с IsExpanded = true.
        _expanded.Clear();
        foreach (var (id, node) in _byId)
        {
            if (node.IsExpanded)
                _expanded.Add(id);
        }
    }

    /// <summary>
    /// Убирает из плоского фильтр-набора последнее по порядку совпадение (переполнение TOP max+1)
    /// и предков, которые были в наборе только ради него (нет других совпадений в поддереве).
    /// </summary>
    private static IReadOnlyList<ClayTreeNode> TrimOverflowMatch(IReadOnlyList<ClayTreeNode> flatNodes)
    {
        // Последнее совпадение в порядке прихода
        ClayTreeNode? overflow = null;
        for (var i = flatNodes.Count - 1; i >= 0; i--)
        {
            if (flatNodes[i].IsMatch) { overflow = flatNodes[i]; break; }
        }
        if (overflow is null)
            return flatNodes;

        var byId = flatNodes.ToDictionary(n => n.Id);
        var removed = new HashSet<string> { overflow.Id };

        // Индекс детей по ParentId
        var childrenOf = new Dictionary<string, List<ClayTreeNode>>();
        foreach (var n in flatNodes)
        {
            var pk = ClaySqlTreeDataSource.ToKey(n.ParentId);
            if (pk.Length == 0) continue;
            if (!childrenOf.TryGetValue(pk, out var list)) { list = []; childrenOf[pk] = list; }
            list.Add(n);
        }

        var currentKey = ClaySqlTreeDataSource.ToKey(overflow.ParentId);
        while (currentKey.Length > 0 && byId.TryGetValue(currentKey, out var ancestor))
        {
            var hasLiveChild = childrenOf.TryGetValue(ancestor.Id, out var kids)
                && kids.Any(k => !removed.Contains(k.Id));
            if (ancestor.IsMatch || hasLiveChild)
                break; // предок нужен сам по себе или другим ветвям
            removed.Add(ancestor.Id);
            currentKey = ClaySqlTreeDataSource.ToKey(ancestor.ParentId);
        }

        return flatNodes.Where(n => !removed.Contains(n.Id)).ToList();
    }
}
