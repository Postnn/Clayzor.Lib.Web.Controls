> Глобальные правила и обзор решения — в корневом /AGENTS.md. Здесь — только специфика проекта Clayzor.Lib.Web.Controls.

Общие контролы реализуют применимые [FORM-01–09 и DR-01](../../docs/agents/forms.md) для страниц, модальных и вложенных редакторов.

## Карта подсистем

| Подсистема | AGENTS.md |
|---|---|
| **ClayGrid** — грид, динрежим, группировка, фильтрация, codebehind | [`Components/Grid/AGENTS.md`](Components/Grid/AGENTS.md) |
| **ClaySelect** — одиночный выбор, источник данных, поиск, внешние формы, JS | [`Components/Select/AGENTS.md`](Components/Select/AGENTS.md) |
| **ClayTreeView** — дерево, фильтрация, состояние, выделение | [`Components/Tree/AGENTS.md`](Components/Tree/AGENTS.md) |
| **Документация ClayTreeView** | [`docs/clay-tree-view.md`](docs/clay-tree-view.md) |
| **ClayFilter** — общий настраиваемый фильтр (дерево И/ИЛИ), серия CF | [`Components/Filter/AGENTS.md`](Components/Filter/AGENTS.md) |

## Shared components

| Компонент | Документация |
|---|---|
| **ClayGrid\<T>** — единственный компонент таблиц: статический и динамический режимы, серверная пагинация/поиск/сортировка/группировка/фильтрация; для табличных секций — `ShowToolbar=false`, `AutoHeight=true`, `OnAdd` в шапке сервисной колонки и `RowActions` в строках | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayGridPageBase\<T>** — базовый класс страниц с гридом. Предоставляет `LoadData`, `ToggleGroup`, `OpenAddDialog` | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayColumn\<T>** — колонка грида с авто-заголовком | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayColumnDef** — невидимый регистратор метаданных колонки | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayGroupHeader** — заголовок строки группы | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayDragState** — состояние перетаскиваемой колонки конкретного экземпляра ClayGrid и его drag-session | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayGridPrintHtmlGenerator** — генератор HTML для печати | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayGridPrintStyles** — символы для печатных форм | — |
| **ClayColumnFilterDialog** — диалог настройки фильтра по колонке (гридовый, в `Components/Grid/`) | [docs/clay-column-filter-dialog.md](docs/clay-column-filter-dialog.md) |
| **ClayColumnValueFilterDialog** — диалог фильтра по уникальным значениям (гридовый) | [docs/clay-grid.md](docs/clay-grid.md) |
| **OpenConditionRequest** — record для маршрутизации из диалога значений в форму условия | — |
| **ClayFilterDialog** — диалог настраиваемого фильтра (общий, `Components/Filter/`) | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayFilterExpression** — редактор листового условия составного фильтра (`Components/Filter/`) | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayFilterGroup** — рекурсивный узел-группа составного фильтра (`Components/Filter/`) | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayFilterValueEditor** — единый редактор значения фильтра (`Components/Filter/`) | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayFilterColumnInfo** — описание фильтруемого поля (контракт диалога, `Components/Filter/`) | — |
| **ClayFilterDescriptionBuilder** — статический построитель сегментов/текста фильтра (`Components/Filter/`) | — |
| **ClayFilterJsonConverter** — `JsonConverter<IClayFilterNode>` (`Components/Filter/`) | — |
| **ClayFilterUrlHelper** — дерево → JSON → DeflateStream → Base64Url (`Components/Filter/`) | — |
| **ClayFilterStrings** — единый источник строковых констант UI фильтра (`Components/Filter/`) | — |
| **ClayFilterOperatorLabels** — читаемые русские метки операторов (`Components/Filter/`) | — |
| **ClayCompositeSqlBuilder** — статический SQL-билдер фильтра (`Components/Filter/`) | — |
| **ClayFilterOption** — вариант для выпадающего списка значения (`Components/Filter/`) | — |
| **FilterSegment** — кликабельный сегмент в панели фильтра (`Components/Filter/`) | — |
| **DistinctValuesResult** — результат `LoadDistinctValuesAsync` | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayColumnSettingsDialog** — диалог настройки порядка, видимости, сортировки колонок | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayColumnSettingsPromptDialog** — лёгкий диалог с тремя исходами перед печатью/экспортом | — |
| **ClayEditForm\<T>** — MudDialog с валидацией, сохранением, удалением | [docs/clay-edit-form.md](docs/clay-edit-form.md) |
| **ClayComboBox\<TItem>** — выпадающий список для `ILookupEntity` | [docs/clay-combo-box.md](docs/clay-combo-box.md) |
| **ClaySelect\<TItem, TValue>** — одиночный выбор с серверным поиском, просмотром, созданием и внешним расширенным поиском | [Руководство пользователя](docs/clay-select-user-guide.md) |
| **ClayErrorBar** — баннер ошибок БД с детализацией | [docs/clay-error-bar.md](docs/clay-error-bar.md) |
| **ClayDbReconnectOverlay** — оверлей при недоступности SQL Server | — |
| **ClayButton** — обёртка `MudTooltip` + `MudIconButton` с авто-сбросом тултипа | — |
| **ClayField** — общий каркас label/контрол/ошибка; `LabelPlacement=Above` по умолчанию, `Left` для компактных форм и `Above` на узком экране | — |
| **ClayFilterSection** — секция фильтров с общей полосой заголовка для поисковых форм | — |
| **ClayText / ClayTextBox / ClayTextArea / ClayNumber / ClayDatePicker / ClayTime** — общие поля форм по аналогии с legacy; используют `ClayField` с внешним label, центрируют placeholder и переиспользуют механику `ClayTextBox`. `ClayTextBoxOptions.Sensitive` исключает значение из черновиков независимо от `InputType`, поэтому авторизованные секреты могут отображаться обычным текстом без потери защиты черновика | — |
| **ClayDropDownList** — нередактируемый список фиксированных значений по аналогии с legacy; использует `ClayField`, штатную рамку фокуса без внутреннего outline и компактный popup | — |
| **ClayRadioGroup\<TValue\>** — типизированная radio-группа для enum и других фактических значений поля, без индексов вариантов | — |
| **ClayToolbar / ClayToolbarButton** — панель команд формы редактирования | — |
| **ClayEntityForm** — общий каркас отдельной формы: `Toolbar` и `Footer` неподвижны, прокручивается только `ChildContent`; стандартные отступы панели и выравнивание кнопок по золотой полосе; `Loading`/`LoadingText` и каскадный `ClayFormBusyScope` дают один прозрачный overlay после 120 мс для формы и дочерних операций; до первого завершения `Loading` централизованно скрываются toolbar, содержимое и footer, после готовности они не исчезают при последующих операциях; `ToolbarVisible` — дополнительное постоянное ограничение панели | — |
| **ClayChanged** — сотрудник и дата последнего изменения записи; выводится в `Footer` формы, UTC БД преобразуется во время клиента со смещением на дату записи | — |
| **ClayLocalTime** — UTC-дата в таблицах и формах; преобразуется через `clayGridTimeZone.getOffsetMinutes` со смещением браузера на дату события, включая DST | — |
| **ClayMenu** — обёртка `MudMenu`: иконка либо текстовый `ClayToolbarButton` через `ButtonOptions` | — |
| **ClayCheckbox** — контролируемый чекбокс с tri-state поддержкой | — |
| **ConfirmDialog** — диалог подтверждения | [docs/confirm-dialog.md](docs/confirm-dialog.md) |
| **ClayShareDialog** — диалог ввода названия общей настройки | — |
| **ILookupEntity** — интерфейс справочной сущности | [../Clayzor.Lib.Entities/docs/entity-crud.md](../Clayzor.Lib.Entities/docs/entity-crud.md) |
| **ClayTheme** — corporate theme (DarkNavy + Gold accent) | — |
| **ClayColors** — public C# константы для brand-цветов | — |

## Интерфейсы

| Интерфейс | Назначение |
|---|---|
| **IClayGrid** — контракт ClayGrid: `Options`, `ToggleSort`, `GetSortBadge`, `GetColumnMeta`, группировка, фильтрация, регистрация колонок | [docs/clay-grid.md](docs/clay-grid.md) |
| **IClayGridDataLoader** — контракт обратного вызова: `OnQueryChangedAsync`, `ExcelExportAsync`, `BuildPrintHtml*`, `LoadDistinctValuesAsync` | [docs/clay-grid.md](docs/clay-grid.md) |
| **ClayColumnMeta** — метаданные зарегистрированной колонки | [docs/clay-grid.md](docs/clay-grid.md) |
| **IClayGridCellReader** — абстракция чтения ячейки для генераторов печати и Excel | — |

## Настройки компонентов (Options)

**Правила** — обязательны для всех новых компонентов библиотеки:

1. Конфигурация компонента живёт в отдельном классе `Clay<Имя>Options`, рядом с компонентом. Класс `sealed`, POCO с `{ get; set; }`, дефолты в объявлении свойств, `/// <summary>` на каждом свойстве.
2. Параметрами тега (`[Parameter]`) остаются только: данные, `RenderFragment`, `EventCallback`, живые ссылки на потребителя, служебные параметры для `@ref`.
3. Объект настроек создаётся страницей **один раз** — поле + `OnInitialized`, не выражением в разметке.
4. Компонент внутри читает **единственное** поле действующих настроек (`_opt`).
5. Дефолты свойств — единственный источник значений по умолчанию.
6. Ничего, что компонент **записывает** сам в процессе работы, в options не кладётся.
7. Настройки уровня приложения (из `appsettings`/`web.config`, через DI) — **другой** класс (`*Settings`).

Правило именования: **`*Settings`** — настройки уровня приложения (через DI); **`*Options`** — настройки одного экземпляра компонента на странице.
Образец — [`docs/component-options-template.md`](docs/component-options-template.md).

## Services

| Сервис | Назначение |
|---|---|
| **ClayErrorService** (Scoped) — хранит состояние последней ошибки SQL, реализует `ISqlErrorHandler` |
| **ISqlErrorHandler** (DALC) — интерфейс, вызываемый `DbManager` при `SqlException` |
| **ClayDbReconnectService** (Scoped) — авто-переподключение к SQL Server (3×30s health-check); forceLoad разрешён только после подтверждения сохранности черновиков через `clayDraftStore.canReload` |
| **ClayDraftService** (Scoped) — общий API [DR-01](../../docs/agents/forms.md). Изоляция экземпляров, серверный AES-256 ключ в RAM документа, адресное удаление IndexedDB при штатном закрытии, scoped raw/typed и accepted revisions. Хранятся только поля черновика и их ревизии; журнал бизнес-операций и попыток не используется. Глобальный `ClayDraft:Enabled=false` создаёт здоровые пустые no-op регистрации без JS/IndexedDB/HTTP-ключа и не удаляет старые черновики; `ClayDraftRegistration.IsEnabled` позволяет не требовать положительную ревизию в no-op режиме |
| **ClayFormWindowService** (Scoped) — отдельные окна форм; `clayOpen` — единственный разрешённый API открытия карточек/форм с устойчивым ключом и сохранением размера/позиции в `localStorage`; прямой `window.open` вне этой реализации запрещён |
| **DraftKeyEndpoint** — общий endpoint выдачи AES-256 ключа DR-01 для Inventory/Locations и последующих приложений; подключается только при `ClayDraft:Enabled=true` |
| **ClayReflectionCellReader** — читает значение ячейки через рефлексию |
| **ClayGridExportFileName** — `Sanitize(title)` — убирает недопустимые символы из имени файла |

**Стили компонентов:** общий стиль грида/треев/чипов/диалогов живёт в `wwwroot/css/clay.css`. Публичный базовый URL статических ресурсов RCL — `_content/Clayzor` (`StaticWebAssetBasePath` в `Clayzor.Lib.Web.Controls.csproj`). Плотность независима от цветовой темы: `ClayDensityState`, `ClayDensitySelector`, `data-density` и CSS-токены; Compact — 11 px, строка 22 px, контрол 24 px, ExtraCompact (`extra-compact`, «Суперкомпактная») — строка 20 px, контрол 22 px, Comfortable сохраняет 14/32 px. Дата/время используют раздельные токены 176/164 px, в ExtraCompact — 160/152 px и уменьшенные внутренние отступы; значения `dd.MM.yyyy` и `HH:mm:ss` не должны обрезаться. Корневой класс `clay-grid` объединяет правила плотности: в Compact и ExtraCompact кнопки toolbar, заголовков и треев грида — 18×18 px с иконкой 16 px, пагинация — 24×24 px с иконкой 16 px; Comfortable сохраняет прежние размеры. Общий `clay-dialog--narrow` ограничивает простые диалоги `min(37.5rem, 100vw - 32px)`; явно широкие диалоги не меняются.
