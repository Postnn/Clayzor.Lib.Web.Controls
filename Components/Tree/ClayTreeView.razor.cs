using Microsoft.Extensions.Configuration;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Tree.DataSources;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Clayzor.Lib.Web.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Clayzor.Lib.Web.Controls.Components.Tree;

/// <summary>
/// Дерево с серверной ленивой загрузкой уровней. Поддерживает две модели иерархии:
/// <see cref="ClayTreeHierarchyMode.NestedSet"/> (вложенные множества) и
/// <see cref="ClayTreeHierarchyMode.ParentKey"/> (ссылка на родителя).
/// </summary>
public partial class ClayTreeView : ComponentBase, IClayTreeView, IDisposable
{
    // ── Parameters ───────────────────────────────────────────────────────────────

    [CascadingParameter] private ClayFormBusyScope? FormBusyScope { get; set; }

    /// <summary>
    /// Настройки дерева. Обязателен — без <see cref="ClayTreeOptions.TreeId"/>
    /// и <see cref="ClayTreeOptions.SelectSql"/> компонент не имеет смысла.
    /// </summary>
    [Parameter, EditorRequired] public ClayTreeOptions Options { get; set; } = null!;

    /// <summary>Подменный источник данных (тесты, нестандартные источники).</summary>
    [Parameter] public IClayTreeDataSource? DataSource { get; set; }

    /// <summary>Своя разметка узла. Если не задан — стандартный текст.</summary>
    [Parameter] public RenderFragment<ClayTreeNode>? NodeTemplate { get; set; }

    /// <summary>Событие клика по тексту узла.</summary>
    [Parameter] public EventCallback<ClayTreeNode> OnNodeClick { get; set; }

    /// <summary>Событие раскрытия узла.</summary>
    [Parameter] public EventCallback<ClayTreeNode> OnNodeExpanded { get; set; }

    /// <summary>Событие сворачивания узла.</summary>
    [Parameter] public EventCallback<ClayTreeNode> OnNodeCollapsed { get; set; }

    /// <summary>Событие ошибки загрузки уровня.</summary>
    [Parameter] public EventCallback<string> OnLoadError { get; set; }

    // ── Injects ──────────────────────────────────────────────────────────────────

    [Inject] private DbManager Db { get; set; } = default!;
    /// <summary>Переопределяет хранилище состояния для владельца дерева.</summary>
    [Parameter] public IClayTreeStateStore? CustomStateStore { get; set; }
    [Inject] private IClayTreeStateStore StateStore { get; set; } = default!;
    [Inject] private NavigationManager NavigationManager { get; set; } = default!;

    // Опционально: нужен только когда включены функции изменения данных.
    [Inject] private IServiceProvider Services { get; set; } = default!;
    [Inject] private ISqlErrorHandler ErrorHandler { get; set; } = default!;

    // ── Fields ───────────────────────────────────────────────────────────────────

    private ClayTreeSource? _source;
    private IClayTreeDataSource _dataSource = null!;
    private readonly List<ClayTreeNode> _roots = [];
    private string? _error;
    private DbManager? _customDb;
    private string? _resolvedCsName;
    private IClayTreeMutations? _mutationsCached;
    private ClayTreeMutationsKey _mutationsKey;

    /// <summary>
    /// Сервис изменения данных. Если <see cref="ClayTreeOptions.TableName"/> задан —
    /// создаёт <see cref="ClaySqlTreeMutations"/> напрямую. Иначе резолвит из DI
    /// (для кастомных реализаций и обратной совместимости).
    /// Кэш самовалидируется: при изменении мутационных настроек пересоздаётся автоматически.
    /// </summary>
    private IClayTreeMutations Mutations
    {
        get
        {
            // Кэш валиден только при неизменных мутационных настройках: старый
            // ClaySqlTreeMutations держит прежние имена колонок и, возможно, Disposed-овый DbManager.
            var key = ClayTreeMutationsKey.From(Options);
            if (_mutationsCached is not null)
            {
                if (_mutationsKey == key) return _mutationsCached;
                _mutationsCached = null; // настройки изменились — пересоздаём
            }

            // Путь 1: TableName задан — создаём универсальную реализацию.
            if (!string.IsNullOrEmpty(Options.TableName))
            {
                _mutationsCached = new ClaySqlTreeMutations(
                    ResolveDb(), Options.TableName!, Options.Schema);
                _mutationsKey = key;
                return _mutationsCached;
            }

            // Путь 2: прямой резолв из DI (кастомные реализации, заглушки).
            _mutationsCached = Services.GetService(typeof(IClayTreeMutations)) as IClayTreeMutations;
            if (_mutationsCached is null)
                throw new InvalidOperationException(
                    "ClayTreeOptions.TableName не задан, и IClayTreeMutations не зарегистрирован в DI. " +
                    "Укажите TableName в настройках дерева (рекомендуется), " +
                    "либо зарегистрируйте свою реализацию через " +
                    "services.AddClayTreeMutations<ВашаРеализация>() в Program.cs, " +
                    "либо отключите EnableDragDrop/EnableEdit/EnableAddChild/EnableDelete.");
            _mutationsKey = key;
            return _mutationsCached;
        }
    }

    // ── Selection ────────────────────────────────────────────────────────────────

    private readonly HashSet<string> _selectedIds = [];

    /// <summary>Якорь последней раскрытой пользователем ноды.</summary>
    private string? _lastExpandedId;

    /// <inheritdoc/>
    IReadOnlySet<string> IClayTreeView.SelectedIds => _selectedIds;

    /// <summary>Выбирает узел из пользовательского NodeTemplate с сохранением штатного состояния и callback.</summary>
    public Task SelectNodeAsync(ClayTreeNode node) => HandleNodeClick(node);

    /// <summary>Обрабатывает клик по тексту узла: одиночное выделение + внешний callback.</summary>
    internal async Task HandleNodeClick(ClayTreeNode node)
    {
        if (Options.SelectionMode == ClayTreeSelectionMode.Single)
        {
            _selectedIds.Clear();
            _selectedIds.Add(node.Id);
            await SaveStateAsync();
            StateHasChanged();
        }

        await OnNodeClick.InvokeAsync(node);
    }

    // ── IClayTreeView ────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public string TreeId => Options.TreeId;

    /// <inheritdoc/>
    public ClayTreeHierarchyMode HierarchyMode => Options.HierarchyMode;

    /// <inheritdoc/>
    public IReadOnlyList<ClayTreeNode> RootNodes => _roots;

    /// <inheritdoc/>
    public int IndentPx => Options.IndentPx;

    /// <inheritdoc/>
    public int LevelPageSize => Options.LevelPageSize;

    /// <inheritdoc/>
    async Task IClayTreeView.ReloadAsync() => await LoadRootsAsync();

    /// <inheritdoc/>
    async Task IClayTreeView.ExpandAsync(string id) => await ExpandNodeAsync(id);

    /// <inheritdoc/>
    async Task IClayTreeView.CollapseAsync(string id) => await CollapseNodeAsync(id);

    // ── DbManager resolution ─────────────────────────────────────────────────────

    /// <summary>
    /// Если <see cref="ClayTreeOptions.ConnectionStringName"/> задан — читает строку
    /// из web.config и создаёт собственный <see cref="DbManager"/>. Иначе возвращает
    /// инжектированный.
    /// </summary>
    private DbManager ResolveDb()
    {
        if (string.IsNullOrEmpty(Options.ConnectionStringName))
        {
            _resolvedCsName = null;
            return Db;
        }

        var configuration = Services.GetService(typeof(IConfiguration)) as IConfiguration;
        var cs = configuration?.GetConnectionString(Options.ConnectionStringName)
                 ?? WebConfigExtensions.ReadConnectionStringFromWebConfig(Options.ConnectionStringName);
        if (cs is null)
        {
            _resolvedCsName = null;
            return Db;
        }

        if (_customDb is not null)
        {
            if (_customDb.ConnectionString == cs)
            {
                _resolvedCsName = Options.ConnectionStringName;
                return _customDb;
            }
            _customDb.Dispose();
        }

        _customDb = Db.CreateIndependent(cs, ErrorHandler);
        _resolvedCsName = Options.ConnectionStringName;
        return _customDb;
    }

    /// <summary>Освобождает собственный <see cref="DbManager"/>, если был создан.</summary>
    public void Dispose()
    {
        if (_conditionLifetime.IsCancellationRequested) return;
        _filterGeneration++;
        _conditionLifetime.Cancel();
        _conditionLifetime.Dispose();
        _ = ReleaseKeyboardAsync();
        _customDb?.Dispose();
    }

    // ── Lifecycle ────────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    protected override async Task OnInitializedAsync()
    {
        if (string.IsNullOrWhiteSpace(Options.TreeId))
            throw new InvalidOperationException("ClayTreeOptions.TreeId не задан — идентификатор дерева обязателен.");
        if (string.IsNullOrWhiteSpace(Options.SelectSql))
            throw new InvalidOperationException("ClayTreeOptions.SelectSql не задан — источник данных дерева обязателен.");

        Options.Schema.Validate(Options.HierarchyMode);

        _source = new ClayTreeSource(
            Options.SelectSql,
            Options.HierarchyMode,
            Options.Schema,
            Options.OrderBy,
            Options.RootId);

        _dataSource = DataSource ?? new ClaySqlTreeDataSource(ResolveDb(), _source);

        // TF_G: инициализировать дефолтный фильтр из FilterDefaults
        InitializeDefaultFilter();

        // TF_G: применить фильтр из query-параметров URL (перекрывает FilterDefaults)
        ApplyQueryFilter(new Uri(NavigationManager.Uri).Query);

        // Пересчитать после query — forced-параметры могли сбросить дефолтный режим
        _isDefaultOnly = ComputeIsDefaultOnly();

        // Начальная загрузка: ApplyFilterAsync сам выбирает режим
        // (нет фильтра / дефолтный ExtraWhere / полный фильтр из URL).
        await ApplyFilterAsync();
    }

    private string? _conditionType;
    private Filter.ClayNamedCondition[] _available = [];
    private Delegate? _resolver;

    /// <inheritdoc/>
    protected override async Task OnParametersSetAsync()
    {
        var catalog = AvailableConditions ?? [];
        var changed = ConditionType != _conditionType || !_available.SequenceEqual(catalog)
            || !Equals(_resolver, ResolveConditionsAsync);
        _conditionType = ConditionType;
        _available = [..catalog];
        _resolver = ResolveConditionsAsync;
        if (changed) _filterGeneration++;
        _filterColumnsCache = null; // Options могли смениться — колонки фильтра пересоберутся лениво

        // Мутационные настройки могли смениться (TableName, строка подключения, колонки схемы Id/Parent/L/R) —
        // сбросить кэш, иначе останется экземпляр со старым (возможно, Disposed-овым) DbManager.
        if (_mutationsCached is not null && _mutationsKey != ClayTreeMutationsKey.From(Options))
            _mutationsCached = null;
        _mutationsKey = ClayTreeMutationsKey.From(Options);

        // Сравнение значимых значений для детекта смены источника
        var selectSql = Options.SelectSql;
        var mode = Options.HierarchyMode;
        var rootId = Options.RootId;
        var orderBy = Options.OrderBy;
        var csName = Options.ConnectionStringName;

        if (_source is not null &&
            (_source.SelectSql != selectSql || _source.Mode != mode || !Equals(_source.RootId, rootId)
             || _source.OrderBy != orderBy || _resolvedCsName != csName))
        {
            _source = new ClayTreeSource(selectSql, mode, Options.Schema, orderBy, rootId,
                ExtraWhere: _source.ExtraWhere, ExtraWhereParams: _source.ExtraWhereParams);
            _dataSource = DataSource ?? new ClaySqlTreeDataSource(ResolveDb(), _source);
            await ApplyFilterAsync();
        }
        else if (changed && References(_filterRoot).Any())
        {
            _roots.Clear();
            _byId.Clear();
            await ApplyFilterAsync();
        }
    }
}
