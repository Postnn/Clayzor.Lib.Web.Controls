const scopeSelector = "[data-clay-edit-scope]";
const fallbackScopeSelector = ".clay-entity-form-content, .mud-dialog-content";
const modalSelector = '.mud-dialog-container, [aria-modal="true"]';
const editorSelector = 'input, textarea, select, [contenteditable="true"], [data-clay-focus-editor]';
const unavailableSelector = '[hidden], [inert], [aria-hidden="true"], [aria-disabled="true"], .mud-disabled';
const nativePickerSelector = "[data-clay-fixed-picker]";
const textEntrySelector = "[data-clay-text-commit]";
const popupPickerSelector = "[data-clay-picker-key]";
const excludedInputTypes = new Set(["hidden", "button", "submit", "reset", "image"]);
const plainInputTypes = new Set(["text", "search", "email", "url", "tel", "password", "number"]);
const scopes = new WeakMap();
const selectionLeases = new WeakMap();
const nativeSelections = new WeakMap();
const textEntries = new WeakMap();
const popupSelections = new WeakMap();
let clockPointer = null;

let focusGeneration = 0;
let interactionGeneration = 0;
let selectionId = 0;
const incrementGeneration = () => focusGeneration++;
function recordInteraction(event) {
    incrementGeneration();
    if (event?.isTrusted !== false) interactionGeneration++;
}
document.addEventListener("focusin", incrementGeneration, true);
document.addEventListener("pointerdown", event => {
    recordInteraction(event);
    const clock = event?.target?.closest?.(".mud-picker-time-clock-mask");
    clockPointer = event?.isTrusted && event.button === 0 && clock ? { clock, id: event.pointerId } : null;
}, true);
document.addEventListener("pointerup", event => {
    const pointer = clockPointer;
    clockPointer = null;
    const clock = event.target?.closest?.(".mud-picker-time-clock-mask");
    if (!event.isTrusted || pointer?.id !== event.pointerId || pointer?.clock !== clock || !clock)
        return;
    const minutes = clock.querySelector(".mud-time-picker-minute");
    if (minutes && !minutes.matches(".mud-time-picker-dial-hidden"))
        capturePopupSelection(clock.closest(popupPickerSelector));
}, true);
document.addEventListener("keydown", event => {
    recordInteraction(event);
    if (event.target?.matches?.(".clay-date-keyboard-calendar .mud-picker-calendar-day") &&
        !event.altKey && !event.ctrlKey && !event.metaKey && !event.shiftKey &&
        ["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "PageUp", "PageDown"].includes(event.key))
        event.preventDefault();
    if (!isPlainEnter(event) || !event.isTrusted || event.repeat)
        return;
    const fallback = editorScope(event.target);
    if (fallback && !fallback.matches(scopeSelector))
        onKeyDown(fallback, scopeState(fallback), event);

    const input = event.target?.closest?.(popupPickerSelector);
    if (input?.tagName === "INPUT") {
        const popup = openPickerPaper(input.getAttribute("data-clay-picker-key"));
        if (popup && (input.getAttribute("data-clay-picker-kind") === "time" ||
            popup.querySelector(".mud-picker-calendar")))
            capturePopupSelection(popup);
    }
    const picker = event.target?.closest?.(nativePickerSelector);
    if (picker?.getAttribute("aria-expanded") === "true") {
        const itemId = picker.getAttribute("aria-activedescendant");
        const item = itemId && document.getElementById(itemId);
        if (item && !item.matches(":disabled") && !item.closest(unavailableSelector))
            captureNativeSelection(picker, item);
    }
}, true);
document.addEventListener("input", recordInteraction, true);

function inDocumentForm(element) {
    return element?.closest(".clay-document") && !element.closest('.clay-grid, .clay-tree, [role="grid"], [role="tree"]');
}
const dateInputSelector = "input[data-clay-picker-key][data-clay-picker-kind=date]";

// В Firefox при переходе на другую страницу blur поля приходит уже после pagehide
// и отключения Blazor. До pagehide (включая отмену перехода) ввод обрабатывается штатно.
globalThis.addEventListener?.("pagehide", () => {
    const input = document.activeElement;
    if (!input?.matches("input, textarea, select") || !inDocumentForm(input)) return;
    const stopLateBlur = event => {
        if (event.isTrusted && event.target === input) event.stopPropagation();
    };
    window.addEventListener("blur", stopLateBlur, true);
    window.addEventListener("pageshow", () => window.removeEventListener("blur", stopLateBlur, true), {once:true});
});

document.addEventListener("click", event => {
    // Календарь ЭФ становится виден до ответа сервера, переводящего фокус с иконки в поле.
    // Первый Escape должен сразу получить штатный обработчик поля.
    const icon = event.target?.closest?.(".clay-date .mud-input-adornment-icon-button");
    if (event.isTrusted && icon && document.activeElement === icon && inDocumentForm(icon)) {
        const input = icon.closest(".clay-date")?.querySelector(dateInputSelector);
        if (input && !input.matches(":disabled") && visible(input)) input.focus({preventScroll:true});
    }
    const day = event.target?.closest?.(".mud-picker-calendar-day");
    if (event.isTrusted && day?.tagName === "BUTTON" && !day.matches(":disabled") && !day.closest(unavailableSelector))
        capturePopupSelection(day.closest(popupPickerSelector));
    const option = event.target?.closest?.('[role="option"]');
    if (!event.isTrusted || !option || option.matches(":disabled") || option.closest(unavailableSelector))
        return;
    for (const picker of document.querySelectorAll(nativePickerSelector)) {
        const listId = picker.getAttribute("aria-controls");
        const list = listId && document.getElementById(listId);
        if (picker.getAttribute("aria-expanded") === "true" && list?.contains(option)) {
            captureNativeSelection(picker, option, list);
            return;
        }
    }
}, true);

function visible(element) {
    return element.isConnected &&
        !element.closest(unavailableSelector) &&
        element.getClientRects().length > 0 &&
        getComputedStyle(element).visibility === "visible";
}

function modalFor(element) {
    // MudDialog may mark its inner container aria-modal; use the enclosing Mud boundary.
    const boundary = element.closest(modalSelector);
    return boundary?.matches(".mud-dialog")
        ? boundary.closest(".mud-dialog-container") ?? boundary
        : boundary;
}

function isActiveScope(root) {
    const modals = Array.from(document.querySelectorAll(modalSelector))
        .filter(element => modalFor(element) === element && visible(element));
    return (modals.at(-1) ?? null) === modalFor(root);
}

function editorScope(element) {
    const explicit = element?.closest(scopeSelector);
    if (explicit && modalFor(explicit) === modalFor(element)) return explicit;
    const fallback = element?.closest(fallbackScopeSelector);
    if (fallback && modalFor(fallback) === modalFor(element)) return fallback;

    // На страницах поиска переход инициирует сам редактор после подтверждения выбора.
    // Дерево и таблица обрабатывают клавиатуру независимо от полей страницы.
    const page = element?.closest(".clay-search-page");
    return page && modalFor(page) === modalFor(element) &&
        !element.closest(".clay-tree, .clay-tree-panel-pane, [data-clay-editor-exclude]") ? page : null;
}

function scopeState(root) {
    if (!root) return null;
    let state = scopes.get(root);
    if (!state && !root.matches(scopeSelector)) {
        state = { ready: true, advanceOnEnter: !root.matches(".clay-search-page"), epoch: 0 };
        scopes.set(root, state);
    }
    return state;
}

function isEditor(root, element) {
    return root !== null && editorScope(element) === root &&
        !element.closest("[data-clay-editor-exclude]") &&
        modalFor(element) === modalFor(root) &&
        visible(element) &&
        element.tabIndex >= 0 &&
        !element.matches(":disabled") &&
        (element.hasAttribute("data-clay-focus-editor") || element.hasAttribute("data-clay-fixed-picker") ||
            !element.closest("[readonly], .mud-readonly")) &&
        !(element.tagName === "INPUT" && excludedInputTypes.has(element.type));
}

function editors(root) {
    const order = element => element.tabIndex || Number.MAX_SAFE_INTEGER;
    return Array.from(root.querySelectorAll(editorSelector))
        .filter(element => isEditor(root, element))
        .sort((left, right) => order(left) - order(right));
}

// При открытии нужен свободный ввод. Для Tab, Enter и явного возврата
// к инициатору сохраняем весь набор редакторов, включая списки и флажки.
function acceptsInitialText(element) {
    if (element.closest('[readonly], [aria-readonly="true"], .mud-readonly, [data-clay-fixed-picker], .clay-date, .clay-time, .mud-input-numeric'))
        return false;
    if (element.tagName === "TEXTAREA" || element.getAttribute("contenteditable") === "true")
        return true;
    return element.tagName === "INPUT" && plainInputTypes.has(element.type) && element.type !== "number" &&
        !["numeric", "decimal", "none"].includes(element.getAttribute("inputmode")) &&
        !element.getAttribute("id")?.startsWith("clay-number-");
}

function firstTextEditor(root) {
    return editors(root).find(acceptsInitialText);
}

// Первое поле может появиться только после загрузки справочников.
// Наблюдение ограничено экземпляром страницы и прекращается при первом взаимодействии.
export function focusSearchPage(root) {
    if (!root?.isConnected) return;
    const state = scopeState(root);
    if (state.initialHandled) return;
    state.initialHandled = true;
    const generation = focusGeneration;
    const observer = new MutationObserver(schedule);
    let frame;
    function stop() {
        observer.disconnect();
        if (frame) cancelAnimationFrame(frame);
    }
    function schedule() {
        if (frame) return;
        frame = requestAnimationFrame(() => {
            frame = null;
            if (!root.isConnected || focusGeneration !== generation || !isActiveScope(root) ||
                !isNeutralFocus(document.activeElement, root)) {
                stop();
                return;
            }
            const first = firstTextEditor(root) ?? Array.from(root.querySelectorAll(".clay-tree input"))
                .find(input => acceptsInitialText(input) && visible(input) && !input.matches(":disabled") && input.tabIndex >= 0);
            if (!first) return;
            stop();
            first.focus();
        });
    }
    observer.observe(root, { subtree: true, childList: true, attributes: true,
        attributeFilter: ["disabled", "readonly", "inert", "hidden", "aria-disabled", "aria-readonly", "aria-hidden", "type", "inputmode"] });
    schedule();
}

function ownsFocus(origin) {
    const active = document.activeElement;
    return document.hasFocus() && (active === origin || origin.closest(".clay-select")?.contains(active));
}

export function captureSelectionAdvance(origin) {
    return captureSelection(origin);
}

export function captureSelectionById(id) {
    return captureSelection(document.getElementById(id));
}

export function completeSelectionById(inputId, request) {
    const origin = document.getElementById(inputId);
    return origin ? completeSelectionAdvance(origin, request) : false;
}

function captureSelection(origin, nativeList = null) {
    const root = editorScope(origin);
    const state = scopeState(root);
    if (!state?.ready || !isEditor(root, origin) || !isActiveScope(root) ||
        !ownsSelectionFocus(origin, nativeList))
        return null;
    const lease = { id: ++selectionId, root, state, epoch: state.epoch, focusGeneration, nativeList };
    selectionLeases.set(origin, lease);
    return lease.id;
}

export function completeSelectionAdvance(origin, id) {
    const lease = selectionLeases.get(origin);
    if (!lease || lease.id !== id)
        return false;
    selectionLeases.delete(origin);
    const { root, state } = lease;
    if (scopes.get(root) !== state || state.epoch !== lease.epoch || focusGeneration !== lease.focusGeneration ||
        !isEditor(root, origin) || !isActiveScope(root) || !ownsSelectionFocus(origin, lease.nativeList))
        return false;
    const fields = editors(root);
    const next = fields[fields.indexOf(origin) + 1];
    if (!next)
        return false;
    next.focus();
    return document.activeElement === next;
}

function ownsSelectionFocus(origin, nativeList) {
    if (ownsFocus(origin)) return true;
    const active = document.activeElement;
    return nativeList && document.hasFocus() && (active === document.body || nativeList.contains(active));
}

function captureNativeSelection(origin, option, list) {
    const id = captureSelection(origin, list);
    if (id !== null) nativeSelections.set(origin, { id, alreadySelected: option.getAttribute("aria-selected") === "true" });
}

function findNativePicker(key) {
    return findEditor(nativePickerSelector, "data-clay-fixed-picker", key);
}

function findEditor(selector, attribute, key) {
    return Array.from(document.querySelectorAll(selector))
        .find(element => element.getAttribute(attribute) === key &&
            isEditor(editorScope(element), element));
}

export function claimNativeSelectionAdvance(key, alreadySelected = false) {
    const origin = findNativePicker(key);
    const gesture = nativeSelections.get(origin);
    if (!gesture || alreadySelected && !gesture.alreadySelected) return null;
    nativeSelections.delete(origin);
    return selectionLeases.get(origin)?.focusGeneration === focusGeneration ? gesture.id : null;
}

export function completeNativeSelectionAdvance(key, id) {
    const origin = findNativePicker(key);
    return origin ? completeSelectionAdvance(origin, id) : false;
}

export function claimTextEntry(key) {
    const origin = findEditor(textEntrySelector, "data-clay-text-commit", key);
    const entry = textEntries.get(origin);
    if (!entry) return null;
    textEntries.delete(origin);
    const lease = selectionLeases.get(origin);
    if (lease?.id !== entry.id || lease.focusGeneration !== focusGeneration || origin.value !== entry.value)
        return null;
    return entry;
}

export function completeTextEntry(key, id) {
    const origin = findEditor(textEntrySelector, "data-clay-text-commit", key);
    const lease = selectionLeases.get(origin);
    if (!lease || lease.id !== id) return false;
    if (origin.value !== lease.textValue) {
        selectionLeases.delete(origin);
        return false;
    }
    return completeSelectionAdvance(origin, id);
}

function popupField(key) {
    return Array.from(document.querySelectorAll(popupPickerSelector))
        .find(element => element.tagName === "INPUT" && element.getAttribute("data-clay-picker-key") === key &&
            isEditor(editorScope(element), element));
}

function openPickerPaper(key) {
    return Array.from(document.querySelectorAll(popupPickerSelector))
        .find(element => element.tagName !== "INPUT" && element.getAttribute("data-clay-picker-key") === key &&
            element.closest(".mud-popover-open") && visible(element));
}

function capturePopupSelection(paper) {
    const key = paper?.getAttribute("data-clay-picker-key");
    if (!key || openPickerPaper(key) !== paper) return;
    const origin = popupField(key);
    const root = editorScope(origin);
    const state = scopeState(root);
    if (!state?.ready || !isActiveScope(root) ||
        !ownsSelectionFocus(origin, paper))
        return;
    popupSelections.set(origin, { id: ++selectionId, root, state, epoch: state.epoch,
        interaction: interactionGeneration, paper, claimed: false });
}

function currentPopupSelection(origin, request) {
    return request && request.interaction === interactionGeneration && scopes.get(request.root) === request.state &&
        request.epoch === request.state.epoch && request.state.ready && isEditor(request.root, origin) &&
        isActiveScope(request.root) && ownsSelectionFocus(origin, request.paper);
}

export function claimPopupSelection(key) {
    const origin = popupField(key);
    const request = popupSelections.get(origin);
    if (!currentPopupSelection(origin, request) || request.claimed) return null;
    request.claimed = true;
    return request.id;
}

export function completePopupSelection(key, id) {
    const origin = popupField(key);
    const request = popupSelections.get(origin);
    if (!request?.claimed || request.id !== id) return;
    popupSelections.delete(origin);
    let attempts = 3;
    const advance = () => {
        if (!currentPopupSelection(origin, request)) return;
        if (openPickerPaper(key)) {
            if (--attempts > 0) requestAnimationFrame(advance);
            return;
        }
        const fields = editors(request.root);
        if (fields.includes(origin)) fields[fields.indexOf(origin) + 1]?.focus();
    };
    requestAnimationFrame(advance);
}

function isPlainEnter(event) {
    return event?.key === "Enter" && !event.defaultPrevented && !event.isComposing && event.keyCode !== 229 &&
        !event.altKey && !event.ctrlKey && !event.shiftKey && !event.metaKey;
}

function onKeyDown(root, state, event) {
    if (!state.ready || !state.advanceOnEnter || !isPlainEnter(event))
        return;

    const origin = event.target;
    if ((origin.getAttribute("role") === "checkbox" || origin.tagName === "INPUT" && origin.type === "checkbox") &&
        isEditor(root, origin) && isActiveScope(root)) {
        event.preventDefault();
        event.stopPropagation();
        if (!event.repeat) {
            const fields = editors(root);
            fields[fields.indexOf(origin) + 1]?.focus();
        }
        return;
    }

    if (origin.tagName !== "INPUT" || !plainInputTypes.has(origin.type) ||
        !isEditor(root, origin) || !isActiveScope(root) ||
        origin.closest('[data-clay-enter-native], [data-clay-focus-editor], [role="combobox"], .clay-select, .mud-picker'))
        return;

    event.preventDefault();
    if (origin.hasAttribute("data-clay-text-commit")) {
        if (!event.repeat && event.isTrusted && origin.validity?.valid !== false && origin.type !== "password") {
            const id = captureSelection(origin);
            if (id !== null) {
                selectionLeases.get(origin).textValue = origin.value;
                textEntries.set(origin, { id, value: origin.value });
                if (origin.hasAttribute("data-clay-text-deferred"))
                    origin.dispatchEvent(new Event("change", { bubbles: true }));
            }
            // The control commits and validates before the focus can advance.
            return;
        }
        event.stopPropagation();
        if (origin.validity?.valid === false) origin.reportValidity();
        return;
    }
    event.stopPropagation();
    if (event.repeat)
        return;

    if (origin.validity?.valid === false) {
        origin.reportValidity();
        return;
    }
    if (origin.getAttribute("aria-invalid") === "true")
        return;

    const fields = editors(root);
    fields[fields.indexOf(origin) + 1]?.focus();
}

function tryInitialFocus(root, state) {
    if (!state.ready || state.initialHandled || !visible(root) || !isActiveScope(root))
        return;

    const modal = modalFor(root);
    const active = document.activeElement;
    const modalPlaceholder = modal && isTrapPlaceholder(active, modal);
    const noInteraction = state.interaction === interactionGeneration;
    if (modal && active && !isNeutralFocus(active, root) && !modal.contains(active) && noInteraction && !state.initialRetried) {
        state.initialRetried = true;
        scheduleInitialFocus(root, state);
        return;
    }

    state.initialHandled = true;
    const first = firstTextEditor(root) ?? root;
    if ((isNeutralFocus(active, root) && state.generation === focusGeneration) || (modalPlaceholder && noInteraction))
        first.focus();
    if (modal && noInteraction && first !== root && document.activeElement === first)
        state.initialEditor = { element: first, interaction: interactionGeneration };
}

function recoverInitialModalFocus(root, state, event) {
    const initial = state.initialEditor;
    if (initial?.element !== event.target)
        return;

    // Only recover a spontaneous first blur. Tab, clicks and a real destination
    // belong to the user or another control and must not be overridden.
    state.initialEditor = null;
    const modal = modalFor(root);
    if (!modal || initial.interaction !== interactionGeneration ||
        (!isNeutralFocus(event.relatedTarget, root) && !isTrapPlaceholder(event.relatedTarget, modal)))
        return;

    state.recoveryFrame = requestAnimationFrame(() => {
        state.recoveryFrame = null;
        if (!state.ready || initial.interaction !== interactionGeneration || !document.hasFocus() ||
            modalFor(root) !== modal || !visible(root) || !isActiveScope(root))
            return;

        const active = document.activeElement;
        if (isNeutralFocus(active, root) || isTrapPlaceholder(active, modal))
            (isEditor(root, initial.element) && acceptsInitialText(initial.element) ? initial.element : firstTextEditor(root))?.focus();
    });
}

function isNeutralFocus(active, root) {
    return !active || active === document.body || active === document.documentElement || active === root ||
        active === modalFor(root);
}

function isTrapPlaceholder(active, modal) {
    const trap = active?.closest?.(".mud-focus-trap");
    return trap && modalFor(trap) === modal && (active === trap || active.parentElement === trap &&
        (active.matches(".mud-focus-trap-child-container") ||
            active.matches(".fixed") && active.matches(".pointer-events-none")));
}

function scheduleInitialFocus(root, state) {
    state.frame = requestAnimationFrame(() => {
        state.frame = null;
        tryInitialFocus(root, state);
    });
}

export function captureDialogReturn(root) {
    const state = scopes.get(root);
    if (!state || !root.isConnected || !isActiveScope(root)) return null;
    const id = ++selectionId;
    state.dialogReturn = { id, opener: document.activeElement };
    return id;
}

export function restoreDialogReturn(root, id) {
    const state = scopes.get(root);
    const request = state?.dialogReturn;
    if (request?.id !== id) return;
    state.dialogReturn = null;
    const interaction = interactionGeneration;
    let attempts = 3;
    const restore = () => {
        if (scopes.get(root) !== state || !root.isConnected || interaction !== interactionGeneration || !document.hasFocus())
            return;
        if (!state.ready || !isActiveScope(root)) {
            if (--attempts > 0) requestAnimationFrame(restore);
            return;
        }
        const active = document.activeElement;
        if (!isNeutralFocus(active, root)) return;
        const opener = request.opener;
        const owner = root.closest("[data-draft-owner]") ?? root;
        if (opener && owner.contains(opener) && modalFor(opener) === modalFor(root) &&
            visible(opener) && !opener.matches(":disabled"))
            opener.focus();
        else
            editors(root)[0]?.focus();
    };
    requestAnimationFrame(restore);
}

export function update(root, ready, advanceOnEnter, focusOnReady = true) {
    if (!root?.isConnected)
        return;

    let state = scopes.get(root);
    if (!state) {
        state = { generation: focusGeneration, interaction: interactionGeneration, epoch: 0 };
        state.keyDown = event => onKeyDown(root, state, event);
        state.focusOut = event => recoverInitialModalFocus(root, state, event);
        scopes.set(root, state);
        root.addEventListener("keydown", state.keyDown);
        root.addEventListener("focusout", state.focusOut);
    }

    if (state.ready !== ready || state.advanceOnEnter !== advanceOnEnter)
        state.epoch++;
    state.ready = ready;
    state.advanceOnEnter = advanceOnEnter;
    if (focusOnReady && ready && !state.initialHandled && !state.frame)
        scheduleInitialFocus(root, state);
}

export function detach(root) {
    const state = scopes.get(root);
    if (!state)
        return;

    if (state.frame)
        cancelAnimationFrame(state.frame);
    if (state.recoveryFrame)
        cancelAnimationFrame(state.recoveryFrame);
    root.removeEventListener("keydown", state.keyDown);
    root.removeEventListener("focusout", state.focusOut);
    scopes.delete(root);
}

export function readEditorText(inputId) {
    return document.getElementById(inputId)?.value ?? null;
}


export function readFocusedCalendarDay(calendarId) {
    const calendar = document.getElementById(calendarId);
    const day = document.activeElement?.closest?.(".mud-picker-calendar-day");
    if (!day || !calendar?.contains(day) || day.disabled)
        return null;
    const prefix = "clay-calendar-day-";
    const marker = Array.from(day.classList).find(name => name.startsWith(prefix));
    return marker?.slice(prefix.length) ?? null;
}

// При первом показе MudEx повторяет автофокус элементов страницы. Пока открыт
// диалог, фон не должен принимать ни этот фокус, ни пользовательский ввод.
if (typeof MutationObserver !== "undefined" && document.body?.querySelectorAll) {
    const selector = ".mud-dialog:is(.clay-editor-cancel-dialog,:has(.clay-column-settings-content),:has(.clay-filter-dialog-content))";
    const dialogActions = "button:not(:disabled),input:not(:disabled),textarea:not(:disabled),a[href],[tabindex='0']";
    let current, frame, lastEditor;
    const backgrounds = new Set();

    function controls(dialog) {
        return Array.from(dialog.querySelectorAll(dialogActions)).filter(el =>
            visible(el) && el.tabIndex >= 0 && !el.classList.contains("mud-focus-trap-child"));
    }

    function keepOnScreen(dialog) {
        const r = dialog.getBoundingClientRect();
        const dx = Math.max(0, -r.left) - Math.max(0, r.right - innerWidth);
        const dy = Math.max(0, -r.top) - Math.max(0, r.bottom - innerHeight);
        if (dx) dialog.style.left = (dialog.offsetLeft + dx) + "px";
        if (dy) dialog.style.top = (dialog.offsetTop + dy) + "px";
    }

    function syncDialog() {
        frame = null;
        const dialog = Array.from(document.querySelectorAll(selector)).filter(visible).at(-1);
        if (dialog === current?.dialog) return;
        const previous = current;
        current = null;
        if (!dialog) {
            for (const root of backgrounds) root.inert = false;
            backgrounds.clear();
            const origin = previous?.origin;
            // MudFocusTrap ещё может вернуть фокус на кнопку, которую ClayToolbarButton
            // заменит после завершения OnClick. Учитываем эту замену при следующей отрисовке.
            const interaction = interactionGeneration;
            const restore = () => {
                if (!origin || current || interactionGeneration !== interaction || !visible(origin) ||
                    origin.matches(":disabled") || !isActiveScope(origin)) return;
                const active = document.activeElement;
                if (isNeutralFocus(active, origin) || active?.matches(".clay-form-toolbar-button"))
                    origin.focus({preventScroll:true});
            };
            restore();
            if (origin) requestAnimationFrame(restore);
            return;
        }
        const origin = lastEditor?.isConnected ? lastEditor : document.activeElement;
        current = {dialog, origin};
        for (const root of document.querySelectorAll(".mud-layout")) {
            if (root.inert || root.contains(dialog) || dialog.contains(root)) continue;
            root.inert = true;
            backgrounds.add(root);
        }
        keepOnScreen(dialog);
        if (isActiveScope(dialog) && !dialog.contains(document.activeElement)) {
            const first = controls(dialog).find(acceptsInitialText) ?? dialog.querySelector(".mud-dialog-actions button:not(:disabled)") ?? controls(dialog)[0];
            first?.focus({preventScroll:true});
        }
    }

    function scheduleDialog() {
        if (!frame) frame = requestAnimationFrame(syncDialog);
    }
    document.addEventListener("focusin", event => {
        if (!current && event.target.closest(".mud-layout") && event.target.matches(editorSelector))
            lastEditor = event.target;
    }, true);
    document.addEventListener("keydown", event => {
        const dialog = current?.dialog;
        if (!dialog?.isConnected || event.key !== "Tab" || !dialog.contains(event.target) || !isActiveScope(dialog)) return;
        const items = controls(dialog);
        if (!items.length) return;
        const index = items.indexOf(document.activeElement);
        if (index < 0 || (event.shiftKey ? index === 0 : index === items.length - 1)) {
            event.preventDefault();
            items[event.shiftKey ? items.length - 1 : 0].focus();
        }
    }, true);
    window.addEventListener("resize", () => {
        if (current) requestAnimationFrame(() => { if (current?.dialog.isConnected) keepOnScreen(current.dialog); });
        // У перетаскиваемых окон ЭФ координаты MudEx абсолютные. При смене размера окна
        // браузера вернём заголовок и кнопки в видимую область без обратного вызова .NET.
        const dialogs = document.querySelectorAll(".mud-dialog.clay-document-dialog");
        if (dialogs.length) requestAnimationFrame(() => {
            for (const dialog of dialogs)
                if (dialog !== current?.dialog && dialog.isConnected && visible(dialog)) keepOnScreen(dialog);
        });
    });
    new MutationObserver(records => {
        if (current && !current.dialog.isConnected) return scheduleDialog();
        for (const record of records) {
            if (record.type === "attributes" && record.target.matches(".mud-dialog")) return scheduleDialog();
            for (const node of record.addedNodes)
                if (node.nodeType === 1 && (node.matches(".mud-dialog-container,.mud-dialog") ||
                    node.querySelector(".mud-dialog"))) return scheduleDialog();
        }
    }).observe(document.body, {childList:true, subtree:true, attributes:true, attributeFilter:["class"]});
    scheduleDialog();
}
