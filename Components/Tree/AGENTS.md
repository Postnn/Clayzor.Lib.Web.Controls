# ClayTreeView — компонент дерева

> Глобальные правила — в `/AGENTS.md`. Контекст библиотеки — в [`../AGENTS.md`](../AGENTS.md).

Пакет `Components/Tree/` — дерево с серверной ленивой загрузкой уровней, две модели иерархии
(NestedSet / ParentKey).

**План серии CT:** [promts/_done/CT/CT1_tree_view_skeleton.md](promts/_done/CT/CT1_tree_view_skeleton.md).
**Заплатки CTF:** [promts/_done/CTF/CTF0_README_fixes.md](promts/_done/CTF/CTF0_README_fixes.md).
**Кейсет-пагинация CTP:** [promts/_done/CTP/CTP0_README_level_paging.md](promts/_done/CTP/CTP0_README_level_paging.md).
**Фильтр и выделение TF:** [promts/_done/TF/TF0_README_tree_filter.md](promts/_done/TF/TF0_README_tree_filter.md).
**Аудит TA:** [promts/_done/TA/TA0_README_audit_tree.md](promts/_done/TA/TA0_README_audit_tree.md).
- TA1 — SQL-инъекция в `BuildOrderBy`, `MAXRECURSION` в CTE, `_hasmatchchildren` для узлов-совпадений.
- TA2 — `ExtraWhereParams` в `ClayTreeSource`, проброс параметров дефолтного фильтра через `BuildParams`.
- TA3 — `OnInitializedAsync`: вызов `ApplyFilterAsync` (начальная загрузка); `OnParametersSetAsync`: `Equals` для `RootId`, отслеживание `OrderBy`, сохранение `ExtraWhere`/`ExtraWhereParams`.
- TA4 — `MapRow`: `Convert.ToInt64/Int32` вместо `as`-приведения; `ClaySqlTreeDataSource`: `catch (OperationCanceledException)`; `EnsureChildrenLoadedAsync`: guard `IsLoading`; `ResolveDataSourceForNode`: `DataSource` приоритетнее, `with` сохраняет `ExtraWhere`.
- TA5 — `StableHash` (FNV-1a, детерминирован между запусками) вместо `GetHashCode`; `BuildParamNames`: усечение префикса под varchar(20), суффиксы хеша и `_s` всегда сохраняются; миграция старых записей не нужна.
- TA7 — `Dispose`: try/catch на JS-исключения; `BuildFilterColumns`: кэш через `??=`; `ResolveDb`: синхронизация `_resolvedCsName`.

## Плотность и панель фильтра

- Compact-размеры задаются общими токенами: `--clay-tree-node-height=22px`, `--clay-tree-toggle-size=18px`, `--clay-tree-indent=7px`, `--clay-tree-row-padding=4px`, `--clay-tree-toolbar-gap=2px`. ExtraCompact использует те же размеры дерева. Comfortable использует 32/22/11/8/6 px. Иконка раскрытия и меню узла ограничиваются тем же размером слота, чтобы не растягивать строку.
- `ClayTreeOptions.ShowFilterToolbar` по умолчанию `true`. Если страница имеет общую панель действий, её можно отключить и разместить фильтр снаружи через `ClayTreeView.OpenFilterDialogAsync()` / `ClearFilterAsync()`; `HasActiveFilter` управляет кнопкой очистки, `ActiveFilterCount` — бейджем, `FilterTooltip` — текстовым описанием фильтра. В `TerritorialEntitySearch` фильтр стоит первым перед Add/Refresh, встроенная панель отключена, бейдж и tooltip сохранены. Внешняя панель использует `clay-tree-external-toolbar`; контейнер допускает flex-сжатие и `min-inline-size: 0`, поэтому поиск и действия не выходят за границы панели. В Compact её кнопки 18 px, глифы 16 px, бейдж активного фильтра 12 px со шрифтом 8 px и `pointer-events:none`, чтобы не перехватывать нажатие фильтра, tooltip использует общий `--clay-font-size`.
- Быстрый поиск — общий `ClayTreeQuickSearch` + `ClayTreeView.QuickSearchAsync`: серверный `Contains` по `Schema.TextColumn` поверх существующего фильтра через `AND`, без изменения его бейджа. Очистка восстанавливает прежний режим; ревизия отбрасывает устаревший ответ. `MarksVisible` включает `HasQuickSearch`, поэтому совпадения получают `(!)`, предки — `(отфильтровано)`, как при настраиваемом фильтре; дефолтный фильтр остаётся без пометок. На узкой панели поле и действия переносятся без обрезки заголовка. Меню выбранной строки ограничивается селектором `clay-tree-node--selected > .clay-tree-node-row .clay-tree-node-menu`, без потомков.

- Пользовательский `NodeTemplate` обязан вызывать публичный `ClayTreeView.SelectNodeAsync(node)` при активации текста, чтобы сохранить штатное выделение, state store и `OnNodeClick`. Этот API использует Locations для пиктограмм Office/WorkPlace/Employees.

## Аксиома имён колонок по умолчанию

`LeftColumn = "L"`, `RightColumn = "R"`, `ParentColumn = "Parent"`.
`LevelColumn` — может отсутствовать в источнике данных и является необязательной.

## Пагинация уровня (CTP)

- **Кейсет по `L`**, только в режиме **NestedSet** (ParentKey и корневой уровень не пагинируются).
- Опции: `LevelPageSize` (0 — пагинация выключена, уровень целиком), `LevelPagingMode` (`Button` / `Scroll`).
- Курсор — одно значение `L` последнего загруженного ребёнка (`LastChildCursor`). Составной курсор не нужен (L уникален по построению NestedSet).
- SQL: `SELECT TOP (@pageSize + 1) ... WHERE [L] BETWEEN @left AND @right AND [L] > @cursor ORDER BY [L]`. Первая порция — без `@cursor`. Запрещены `OFFSET/FETCH`, `ROW_NUMBER` (SQL Server 2008 R2).
- Догрузка **дописывает** в `Children` (`LoadMoreChildrenAsync`), не заменяет. Признак завершения: `LoadedAllChildren`.
- **Условие валидности курсора:** пока порядок отображения = порядку `L`. Будущая алфавитная сортировка перестраивает `L` физически → курсор остаётся `L`. Логическая сортировка без перестройки `L` потребует пересмотра курсора.
- Scroll использует `IntersectionObserver` (JS `clayTreePaging.js`), ссылки чистятся в `Dispose`.

> **Стык с фильтром (TF).** Пагинация уровня живёт в ленивой загрузке
> (`EnsureChildrenLoadedAsync` / `LoadMoreChildrenAsync`). Фильтр-режим строит набор целиком в
> пределах `MaxFilterRecords` и пагинацию уровня не использует. Единственный стык — ленивый
> разворот отфильтрованной ноды (TF_F): он идёт обычным ленивым путём и потому автоматически
> пагинируется. Специального кода не требует; при реализации TF_F — сослаться на это.

## Карта

| Что | Где |
|---|---|
| План серии CT (CT1) | [promts/_done/CT/CT1_tree_view_skeleton.md](promts/_done/CT/CT1_tree_view_skeleton.md) |
| Заплатки CTF (CTF0–CTF6) | [promts/_done/CTF/CTF0_README_fixes.md](promts/_done/CTF/CTF0_README_fixes.md) |
| Кейсет-пагинация CTP (CTP0–CTP2) | [promts/_done/CTP/CTP0_README_level_paging.md](promts/_done/CTP/CTP0_README_level_paging.md) |
| Оркестратор TF | [promts/_done/TF/TF0_README_tree_filter.md](promts/_done/TF/TF0_README_tree_filter.md) |
| TF_A — разведка | [promts/_done/TF/TF_A_discovery.md](promts/_done/TF/TF_A_discovery.md) |
| TF_B — настройки | [promts/_done/TF/TF_B_settings_and_options.md](promts/_done/TF/TF_B_settings_and_options.md) |
| TF_C — колонки фильтра | [promts/_done/TF/TF_C_filter_columns_from_sql.md](promts/_done/TF/TF_C_filter_columns_from_sql.md) |
| TF_D — панель и диалог | [promts/_done/TF/TF_D_panel_and_dialog.md](promts/_done/TF/TF_D_panel_and_dialog.md) |
| TF_E — SQL и загрузка | [promts/_done/TF/TF_E_filter_sql_and_load.md](promts/_done/TF/TF_E_filter_sql_and_load.md) |
| TF_F — пометки | [promts/_done/TF/TF_F_marks.md](promts/_done/TF/TF_F_marks.md) |
| TF_G — дефолты и query | [promts/_done/TF/TF_G_defaults_and_query.md](promts/_done/TF/TF_G_defaults_and_query.md) |
| TF_H — тесты и документация | [promts/_done/TF/TF_H_tests_docs.md](promts/_done/TF/TF_H_tests_docs.md) |
| TF_I — состояние и выделение | [promts/_done/TF/TF_I_state_and_selection.md](promts/_done/TF/TF_I_state_and_selection.md) |
| Оркестратор CTM | [promts/_done/CTM/CTM0_orchestrator.md](promts/_done/CTM/CTM0_orchestrator.md) |
| CTM1–CTM9 — все промты изменения данных | [promts/_done/CTM/](promts/_done/CTM/) |
| CTFR1–CTFR4 — рефайнмент мутаций | [promts/_done/CTFR/](promts/_done/CTFR/) |

## Выполненные заплатки (CTF1–CTF6)

- CTF1 — NestedSet без `LevelColumn`: `NOT EXISTS`-предикат для прямых детей (блокер, без него дерево не работает глубже первого уровня). `ClayTreeSqlBuilder.BuildNestedSetSql`.
- CTF2 — уровень узла от родителя: `Level = row.Level ?? ((parent?.Level + 1) ?? 0)` в `ClaySqlTreeDataSource.MapRow` (без колонки все узлы рисовались плоскими).
- CTF3 — сброс `_expanded` в `LoadRootsAsync`: `_expanded.Clear()` вместе с `_roots`/`_byId` (кнопка «Обновить» рассинхронизировала счётчик раскрытых).
- CTF4 — устойчивость ключей: `ToKey` нормализует `DBNull` → `""`, `ToggleAsync` берёт ключ из `node.Id` вместо пересчёта. 4 теста. Оркестратор: `promts/_done/CTF/CTF0_README_fixes.md`.
- CTF5 — per-node индикатор загрузки: установка `IsLoading` в `EnsureChildrenLoadedAsync`, трёхветочный рендер в `ClayTreeNodeView.razor` (спиннер на месте шеврона), опциональный `ShowBusyOverlay` (выключен на `/tree-test`). Внутри `ClayEntityForm` блокирующие операции используют общий `ClayFormBusyScope`; ленивое раскрытие и догрузка узла остаются локальными и не блокируют форму.
- CTF6 — направляющие линии иерархии: `ShowLines` в `ClayTreeOptions`, двухрежимный рендер (плоский/вложенный), CSS-псевдоэлементы для вертикалей/усов, маска обрыва у последнего ребёнка. Попутно: `ConnectionStringName` для подключения к другой БД. Оркестратор: `promts/_done/CTF/CTF0_README_fixes.md`.

## Выполненные шаги кейсет-пагинации (CTP1–CTP2)

- CTP1 — модель и SQL: `LoadedAllChildren`/`LastChildCursor` в `ClayTreeNode`, `HasMore`/`NextCursor` в `ClayTreeLoadResult`, `PageSize`/`Cursor` в `ClayTreeSource`, `TOP (@pageSize+1)` + `AND [L] > @cursor` в `BuildNestedSetSql`, `LoadMoreChildrenAsync`, `ResolveDataSourceForNode`.
- CTP2 — UI догрузки: кнопка «Загрузить ещё N» (Button) и автоподгрузка при скролле (Scroll, `IntersectionObserver`). JS `clayTreePaging.js`, `ClayTreeNodeView` — хвост уровня, `IDisposable` для снятия наблюдения. Оркестратор: `promts/_done/CTP/CTP0_README_level_paging.md`.

## Выполненные шаги фильтра (TF_B–TF_D)

- TF_B — `ClayTreeDynamicSettings` (уровень приложения, DI, секция `ClayTree:Dynamic`), `ClayTreeSelectionMode` (None|Single), расширение `ClayTreeOptions` (MaxFilterRecords, FilterExcludedColumns, FilterDefaults, FilterQueryParamMap, SelectionMode), регистрация в `AddClayTree(IConfiguration)`, `ValidateClayTreeDynamicSettings`, тесты.
- TF_C — `ClayTreeFilterColumn` (SqlName, DisplayName, ColumnType, Options, BoolLabels), `ClayTreeFilterColumnBuilder.Build()` (маппинг → `ClayFilterColumnInfo`, исключения, дедупликация), `ClayTreeOptions.FilterColumns`, тесты.
- TF_D — `ClayTreeView.Filter.cs` (partial: `_filterRoot`, `BuildFilterColumns`, `OpenTreeFilterDialogAsync`, `ClearTreeFilterAsync`, `ApplyFilterAsync`), панель `.clay-tree-toolbar` с кнопкой `FilterList` + бейдж + tooltip + кнопка удаления, заготовка счётчика. `ApplyFilterAsync` пока заглушка (TF_E).
- TF_E — SQL режима фильтра: `BuildFilterSql` (NestedSet — диапазон, ParentKey — рекурсивный CTE), `LoadFilteredAsync` в `ClayTreeData`/`ClaySqlTreeDataSource`, замена `ApplyFilterAsync` (сборка whereClause → запрос → построение дерева из плоского списка), счётчик совпадений на панели, ловушка пустого результата (→ корни), `ORDER BY` в Matches. Флаги `IsMatch`/`HasMatchChildren` в `ClayTreeRow` и `ClayTreeNode`. 4 теста `BuildFilterSql`.
- TF_F — пометки «(!)»/«(отфильтровано)» в `ClayTreeNodeView` (цвет `--lh-gold`), `ChildrenAreFiltered` на `ClayTreeNode`, ленивый разворот отфильтрованной ноды (сброс → полный уровень), `MarksVisible` в `IClayTreeView`, `ClayTreeStrings`. Исправления: догрузка всех корней после фильтра (правило 1), `HasChildren` сменён на `set`, шеврон при `ChildrenAreFiltered`, индикатор загрузки `_isFiltering` в панели.
- TF_G — дефолтный фильтр: `ExtraWhere` в `ClayTreeSource`, `AppendExtraWhere` в `BuildLevelSql`, `ComputeIsDefaultOnly`/`BuildDefaultWhere`/`InitializeDefaultFilter`, трёхрежимный `ApplyFilterAsync` (нет/дефолт/пользовательский), `MarksVisible` только в пользовательском, счётчик скрыт в дефолтном. Query-параметры: `ApplyQueryFilter` (forced/default через `_`, формат `op~value`), приоритет forced URL > сохранённое > default URL > FilterDefaults.
- TF_I — состояние: `ClayTreeState` (`LastExpandedId` + `SelectedIds`), `ClaySqlTreeStateStore` (персистенция в `vwНастройки` по CLID, два параметра), восстановление одного пути (`LoadAncestorChainAsync`). Одиночное выделение (`HandleNodeClick`, `clay-tree-node--selected`). `IClayTreeView.SelectedIds`.
- TF_H — тесты: `ClayTreeStateTests` (round-trip 0/1/2), `ClayTreeFilterModeTests` (счётчик/capped, исключения), `BuildLevelSql` + `ExtraWhere`. Документация: `docs/clay-tree-view.md`, обновлён `AGENTS.md`.

## Фильтрация дерева

Три режима загрузки: ленивый / восстановление пути / фильтр. Правила показа 1–7 (см. `docs/clay-tree-view.md`). Подсветка текста (правило 8) **отложена** — `TextColumn` может быть форматным SQL-выражением.

## Состояние дерева

Два ключа: `LastExpandedId` (якорь) и `SelectedIds` (выделение). Хранятся в `vwНастройки` по CLID.
Восстановление — **один путь** до выделенной ноды (или якоря). Причина отказа от набора раскрытых веток — производительность на большом дереве. Фильтр по умолчанию не препятствует восстановлению пути и выделения; пользовательский фильтр имеет приоритет над сохранённым состоянием.

## Выполненные шаги изменения данных (CTM1–CTM9)

- CTM1 — ✅ контракт `IClayTreeMutations` (ReorderAsync, ReparentAsync, AddChildAsync, UpdateNodeAsync, DeleteAsync, GetNodePathAsync, IsDescendantAsync) и enum `ClayTreePathDirection`
- CTM2 — ✅ опции `ClayTreeOptions`: `EnableDragDrop`, `EnableEdit`, `EnableAddChild`, `EnableDelete`, `EditColumn`, `NodePathFunction`, `NodePathDirection`, `CustomMenuItems`; модель `ClayTreeMenuItem`
- CTM3 — ✅ регистрация `AddClayTreeMutations<TImpl>()` в DI, ленивый резолв `Mutations` в `ClayTreeView` через `IServiceProvider`
- CTM4 — ✅ липкая панель фильтра: grid-раскладка (`auto 1fr`), `.clay-tree-scroll` с `overflow-y: auto`, тулбар вне скролла; попутный фикс `DBNull.Value` → `null` в `ClaySqlTreeStateStore.SaveAsync`
- CTM5 — ✅ tooltip обрезанного названия (`clayTree.isTextTruncated` + нативный `title`), выделение ноды (navy-фон, белый текст/шеврон/спиннер), `clayTree.js`
- CTM6 — ✅ ядро обновления: `ClayTreeView.Mutations.cs` — `FindNodeById`, `ReloadLevelAsync` (корень/родитель с восстановлением раскрытости), `RefreshNodeTextAsync` (через `ClayTreeData.LoadNodeAsync`)
- CTM7 — ✅ контекстное меню узла: `ClayTreeNodeEditDialog.razor` (диалог редактирования/добавления), `EditNodeAsync`/`AddChildAsync`/`DeleteNodeAsync`/`BuildPathAsync`/`ConfirmAsync` в `ClayTreeView.Mutations.cs`, `ClayMenu` в `ClayTreeNodeView.razor` (по hover), стили `.clay-tree-node-menu`. Рефайнмент: `RemoveFromIndex` в `ClayTreeView.Loading.cs` (рекурсивная очистка `_byId`), вызов перед зачисткой детей в `ReloadLevelAsync`, `HasChildren` после перезагрузки, `FindParentNode` (обёртка `node.Parent`)
- CTM8 — ✅ drag-and-drop: `ClayTreeDragDrop.cs` (DnD-состояние, `OnDragStart/Over/Drop`, `DoReparentAsync`/`DoReorderAsync`, `ComputeNewLeft`, `IsDropAllowedAsync`), `clayTreeDnd.js` (зона `before/on/after`), `ClayTreeNodeView.razor` (атрибуты `draggable`, обработчики `HandleDragStart/DragOver/Drop`), `_rowRef` в `ClayTreeNodeView.razor.cs`, стили `.clay-tree-drop-*`, регистрация JS в `App.razor`. Рефайнмент: обработчики — методы вместо лямбд, `try/catch` на JS-исключения в `OnDragOverAsync`/`DoReparentAsync`/`DoReorderAsync`
	- CTM9 — ✅ финальная приёмка: все 12 секций чек-листа пройдены, 60 тестов зелёные, сборка без ошибок

	### Багфиксы CTM (после приёмки)

	1. Значок меню на выделенной ноде не виден — `.clay-tree-node--selected .clay-tree-node-menu .mud-icon-button { color: #fff !important }` (`clay.css`)
	2. SQL-ошибки не показываются — `ISqlErrorHandler` в кастомный `DbManager`, `try/catch` вокруг мутаций
	3. Нет спиннера при мутациях — `RunBusyAsync` с лейблами «Сохранение…»/«Добавление…»/«Удаление…»/«Перемещение…»
	4. Нода не выделяется перед диалогом — `HandleNodeClick(node)` перед открытием диалога
	5. Кнопки диалога разной ширины — `min-width:120px`, `Variant.Outlined`, `flex-wrap:wrap`
	6. Меню не закрывается — `@ref="_menuRef"`, `_menuRef.CloseAsync()` в обработчиках
	7. Дерево схлопывается на узких экранах — `min-width:200px` на `.clay-tree`
	8. Диалог на узких экранах — обёртка `min-width:340px`, кнопки с `flex-wrap:wrap`

	### Багфиксы CTM (серия CTMF)

	- CTMF1 — ✅ исправлен no-op при DnD reorder: `IsReorderNoOp` (проверка по индексам), вызов до `ConfirmAsync`, удалена ветка `ReferenceEquals(afterSibling, dragged)` в `ComputeNewLeft`
	- CTMF2 — ✅ глубокая раскрытость при `ReloadLevelAsync`: `CollectExpandedIds` (рекурсивный сбор), `RestoreExpandedAsync` (рекурсивное восстановление); NRE fix: защита `Options is null` в `IsDescendantOfAsync`
	- CTMF3 — ✅ исключён stale `newParent` после reparent: стабильные Id до reload, `FindNodeById` для свежего экземпляра, сравнение родителей по Id вместо `ReferenceEquals`
	- CTMF4 — ✅ сужена область подавления исключений: `catch (Exception)` только вокруг SQL-мутации, reload/state вне catch; `BuildPathAsync` — catch упрощён (путь необязателен); убран `using Microsoft.JSInterop`
	- CTMF5.1 — ✅ `catch (Exception)` → `catch (SqlException)` в `EditNodeAsync`/`AddChildAsync`/`DeleteNodeAsync`/`BuildPathAsync`; добавлен `using Microsoft.Data.SqlClient`
	- CTMF5.2 — ✅ `catch (SqlException)` только вокруг SQL в `DoReparentAsync`/`DoReorderAsync`; удалены все blanket-catch вокруг DnD операций; `OnDragOverAsync` сохранён как JS boundary

### Универсальная реализация мутаций

`ClaySqlTreeMutations` — готовая реализация `IClayTreeMutations`, выполняет DML над таблицей из `ClayTreeOptions.TableName`. Подключается автоматически при задании `TableName` в настройках дерева — DI не требуется.

Если `TableName` не задан — `ClayTreeView` ищет `IClayTreeMutations` в DI (обратная совместимость). Прикладные `ReparentNodeAsync`/`ReorderNodeAsync` заменяют SQL мутации соответствующей операции и возвращают `true` только после подтверждённой записи. `FindById` возвращает уже загруженный узел; `SetRawValue` обновляет его дополнительную колонку без reload. `ClayTreeMenuItem.GetLabel`/`GetIcon` вычисляют подпись и иконку по текущему узлу.

**Инвалидация кэша (CTFR1):** `_mutationsCached` автоматически сбрасывается в `OnParametersSetAsync` и самовалидируется в getter-е `Mutations` при изменении любого из полей, влияющих на `ClaySqlTreeMutations`: `ConnectionStringName`, `TableName`, и столбцы схемы `IdColumn`/`ParentColumn`/`LeftColumn`/`RightColumn`. Снапшот — `ClayTreeMutationsKey` (readonly record struct, value-based сравнение).

**Сохранение раскрытости при reload (CTFR2–CTFR2.5):** `ReloadLevelAsync(null)` и `ReloadLevelAsync(parent)` симметричны: перед reload собираются childId→parentId раскрытых узлов (`CollectExpandedSnapshot`, parentId=null для корней) и paging-граница (`parent.Children.Count`), затем `RemoveFromIndex` очищает старый subtree из `_byId` и `_expanded`, после — восстановление сверху вниз через `RestoreExpandedAsync` с **bounded paging**: страницы догружаются до прежней границы. Moved/deleted child не вызывает полную загрузку и не оставляет stale Id в `_expanded`. Ветки вне reload scope не затрагиваются.
- **reparent:** unaffected ветки сохраняются; само перетаскиваемое поддерево начинает свёрнутым (pre-existing, оба направления).

**Контракт connectivity DML (CTFR3):** `DbManager.ExecuteAsync` (write) всегда бросает `SqlException` при connectivity — 0 affected rows больше не маскируется под успех. `catch (SqlException)` в `ClayTreeView.Mutations.cs` (EditNodeAsync, AddChildAsync, DeleteNodeAsync, BuildPathAsync) и `ClayTreeDragDrop.cs` (DoReparentAsync, DoReorderAsync) теперь корректно прерывает success-path (reload, RestoreFocus, RefreshNodeText) для connectivity. `SaveStateAsync` — опциональный catch (персистенция состояния best-effort).

## Выделение

- `SelectionMode.Single` — клик выделяет ноду (класс `clay-tree-node--selected`, фон `--mud-palette-action-selected`).
- `SelectionMode.Multiple` — задел (`SelectedIds` уже набор), не реализован.
